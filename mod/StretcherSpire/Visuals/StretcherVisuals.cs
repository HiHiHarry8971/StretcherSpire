using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace StretcherSpire.VisualArt;

/// <summary>
/// The stretcher art in combat. Two looks, each with its own switch in visuals.txt:
/// <list type="bullet">
/// <item>Formation: 老大 lies on a carried stretcher, 前担 (first teammate) in front toward the enemies, 后担 behind. Only the
/// creatures' node positions move (hitbox, health bar, intents and orbs follow them); 老大's body is turned on the Spine body
/// node only, so animations and targeting are the game's own.</item>
/// <item>Fallen: a dead player (teammate or 老大) lies on a stretcher on the ground at its spot until revived.</item>
/// </list>
/// Everything is computed by <see cref="Apply"/> from the saved originals plus the current state, so a dead 老大 in formation
/// or a dead bearer never stacks transforms. Any failure is logged and leaves (or puts back) the game's own look.
/// </summary>
internal static class StretcherVisuals
{
    private enum Role { Other, Boss, Front, Back }

    private sealed class Slot
    {
        public NCreature Node = null!;
        public Vector2 OrigPos;
        public Color OrigModulate = Colors.White;
        public Node2D? Body;
        public Vector2 BodyPos0;
        public float BodyRot0;
        public Role Role;
        public bool InFormation;
        public float PoleFront, PoleBack; // carried stretcher: distances (ally-container px) from 老大 to the bearers
        public Node2D? Back, Front;
    }

    private static readonly Dictionary<ulong, Slot> Slots = new();
    private static readonly Dictionary<ulong, (NCreature pet, Vector2 orig)> Pets = new();
    private static List<NCreature> _nodes = new();
    private static float _scaling = 1f;
    private static bool _center;

    /// <summary>Called once from the mod's Init: reads visuals.txt and hooks the combat events used for re-tuning and cleanup.</summary>
    internal static void Init()
    {
        try
        {
            VisualsConfig.Refresh();
            CombatManager.Instance.TurnStarted += _ => Safe("turn", () =>
            {
                if (VisualsConfig.Refresh() && _nodes.Count > 0)
                    Relayout();
            });
            CombatManager.Instance.CombatEnded += _ => Safe("combat end", Clear);
        }
        catch (Exception e)
        {
            StretcherSpireMod.Note("visuals: init failed, original look kept: " + e.Message);
        }
    }

    private static void Clear()
    {
        Slots.Clear();
        Pets.Clear();
        _nodes = new List<NCreature>();
    }

    /// <summary>After the game placed the players and pets at the start of a combat.</summary>
    internal static void OnLayout(List<NCreature> nodes, float scaling, bool fullyCenterPlayers)
    {
        VisualsConfig.Refresh();
        foreach (Slot old in Slots.Values)
            try { Reset(old); } catch { }
        Clear();
        if (!Team.Active)
            return;
        _nodes = nodes.Where(n => n != null).ToList();
        _scaling = scaling <= 0.01f ? 1f : scaling;
        _center = fullyCenterPlayers;
        foreach (NCreature n in _nodes)
        {
            if (n.Entity.IsPlayer)
            {
                Node2D? body = n.Body;
                try
                {
                    var (bp, bs) = BoundsRect(n.Visuals);
                    StretcherSpireMod.Note($"visuals: {n.Entity.Player?.Character.Id.Entry}#{n.Entity.Player?.NetId} pos {n.Position}, bounds {bp} size {bs}, "
                        + $"visuals scale {n.Visuals.Scale}, body pos {body?.Position} rot {body?.Rotation}, scaling {scaling}");
                }
                catch { }
                Slots[n.GetInstanceId()] = new Slot
                {
                    Node = n,
                    OrigPos = n.Position,
                    OrigModulate = n.Visuals.Modulate,
                    Body = body,
                    BodyPos0 = body?.Position ?? Vector2.Zero,
                    BodyRot0 = body?.Rotation ?? 0f,
                };
            }
            else
            {
                Pets[n.GetInstanceId()] = (n, n.Position);
            }
        }
        Relayout();
    }

    /// <summary>Puts every node back to the game's place, then applies the formation (if on) and the stretchers.</summary>
    private static void Relayout()
    {
        foreach (Slot s in Slots.Values.Where(Valid))
        {
            s.Node.Position = s.OrigPos;
            s.Node.Visuals.Modulate = s.OrigModulate;
            s.InFormation = false;
            s.Role = Role.Other;
        }
        foreach (var (pet, orig) in Pets.Values)
            if (GodotObject.IsInstanceValid(pet)) pet.Position = orig;

        try
        {
            if (VisualsConfig.Formation)
                PlaceFormation();
        }
        catch (Exception e)
        {
            StretcherSpireMod.Note("visuals: formation failed, original positions kept: " + e.Message);
            foreach (Slot s in Slots.Values.Where(Valid))
            {
                s.Node.Position = s.OrigPos;
                s.Node.Visuals.Modulate = s.OrigModulate;
                s.InFormation = false;
            }
            foreach (var (pet, orig) in Pets.Values)
                if (GodotObject.IsInstanceValid(pet)) pet.Position = orig;
        }

        foreach (Slot s in Slots.Values.Where(Valid))
            Apply(s);
        try { Callable.From(() => { try { NCombatRoom.Instance?.UpdateCreatureNavigation(); } catch { } }).CallDeferred(); }
        catch { /* navigation is rebuilt by the game anyway */ }
    }

    private static void PlaceFormation()
    {
        if (_center || !Team.Active)
            return;
        List<Slot> players = Slots.Values.Where(Valid).ToList();
        List<Player> mates = Team.Teammates().ToList();
        if (players.Count != 3 || mates.Count != 2)
            return;
        Slot? boss = players.FirstOrDefault(s => LocalContext.IsMe(s.Node.Entity));
        Slot? front = players.FirstOrDefault(s => s.Node.Entity.Player == mates[0]);
        Slot? back = players.FirstOrDefault(s => s.Node.Entity.Player == mates[1]);
        if (boss == null || front == null || back == null)
            return;

        Vector2 bSize = boss.Node.Visuals.Bounds.Size;
        float wB = bSize.X, wF = front.Node.Visuals.Bounds.Size.X, wK = back.Node.Visuals.Bounds.Size.X;
        float bossSpan = VisualsConfig.BossLie ? Math.Max(wB, bSize.Y * Math.Abs(Mathf.Sin(Mathf.DegToRad(VisualsConfig.BossRotation)))) : wB;
        float Dist(float w) => VisualsConfig.BearerDistance > 0
            ? VisualsConfig.BearerDistance
            : Math.Max(bossSpan * 0.5f + w * 0.25f, (wB + w) * 0.5f + 10f) + VisualsConfig.BearerGap;
        float dF = Dist(wF), dK = Dist(wK);

        float xFront = players.Max(s => s.OrigPos.X) + VisualsConfig.FormationOffsetX;
        float y = players.Max(s => s.OrigPos.Y) + VisualsConfig.FormationOffsetY;
        float leftEdge = -960f / _scaling + VisualsConfig.LeftMargin;
        float need = leftEdge - (xFront - dF - dK - wK * 0.5f);
        if (need > 0)
        {
            // Move the whole row toward the centre, but not past the game's own limit for the front-most player.
            float limit = -(150f + wF * 0.5f) + VisualsConfig.FormationOffsetX;
            xFront = Math.Min(xFront + need, Math.Max(xFront, limit));
        }
        float xBoss = xFront - dF, xBack = xBoss - dK;
        if (xBack - wK * 0.5f < leftEdge - 0.5f)
        {
            StretcherSpireMod.Note($"visuals: formation does not fit (后担 left edge {xBack - wK * 0.5f:0} < {leftEdge:0}; widths 老大 {wB:0} 前担 {wF:0} 后担 {wK:0}, "
                + $"distances {dF:0}/{dK:0}, scaling {_scaling:0.00}); original positions kept. Lower bearer_distance / bearer_gap or left_margin in visuals.txt");
            return;
        }

        Move(front, new Vector2(xFront, y), Role.Front);
        Move(boss, new Vector2(xBoss, y), Role.Boss);
        Move(back, new Vector2(xBack, y), Role.Back);
        boss.PoleFront = dF;
        boss.PoleBack = dK;
        // 老大 first in draw order, so the bearers stand over the pole ends.
        try { boss.Node.GetParent()?.MoveChild(boss.Node, 0); } catch { }
        StretcherSpireMod.Note($"visuals: formation on (后担 {xBack:0}, 老大 {xBoss:0}, 前担 {xFront:0}, y {y:0})");
    }

    private static void Move(Slot s, Vector2 pos, Role role)
    {
        Vector2 delta = pos - s.Node.Position;
        s.Node.Position = pos;
        s.Role = role;
        s.InFormation = true;
        if (role != Role.Boss && VisualsConfig.BearersFullColor)
            s.Node.Visuals.Modulate = new Color(1f, 1f, 1f, s.Node.Visuals.Modulate.A);
        foreach (var (pet, _) in Pets.Values)
        {
            if (GodotObject.IsInstanceValid(pet) && pet.Entity.PetOwner == s.Node.Entity.Player)
                pet.Position += delta;
        }
    }

    private static bool Valid(Slot s) => GodotObject.IsInstanceValid(s.Node) && s.Node.IsInsideTree();

    /// <summary>Sets the body transform and the stretcher of one player from its current state.</summary>
    private static void Apply(Slot s)
    {
        try
        {
            ApplyInner(s);
        }
        catch (Exception e)
        {
            StretcherSpireMod.Note("visuals: stretcher failed, original look kept: " + e.Message);
            try { Reset(s); } catch { }
        }
    }

    private static void Reset(Slot s)
    {
        if (s.Body != null && GodotObject.IsInstanceValid(s.Body))
        {
            s.Body.Position = s.BodyPos0;
            s.Body.Rotation = s.BodyRot0;
        }
        if (s.Back != null && GodotObject.IsInstanceValid(s.Back)) s.Back.QueueFree();
        if (s.Front != null && GodotObject.IsInstanceValid(s.Front)) s.Front.QueueFree();
        s.Back = s.Front = null;
    }

    private static void ApplyInner(Slot s)
    {
        Reset(s);
        if (!Valid(s))
            return;
        bool dead = s.Node.Entity.IsDead;
        bool carried = s.InFormation && s.Role == Role.Boss;
        if (!(dead && VisualsConfig.Fallen) && !carried)
            return;

        NCreatureVisuals visuals = s.Node.Visuals;
        var (bPos, bSize) = BoundsRect(visuals);
        if (bSize.X < 1f || bSize.Y < 1f) { bPos = new Vector2(-100f, -300f); bSize = new Vector2(200f, 300f); }
        float cx = bPos.X + bSize.X * 0.5f, cy = bPos.Y + bSize.Y * 0.5f, bottom = bPos.Y + bSize.Y;
        float scale = Math.Abs(visuals.Scale.X) > 0.01f ? Math.Abs(visuals.Scale.X) : 1f;

        float lift = carried ? VisualsConfig.CarryHeight : VisualsConfig.GroundHeight;
        float poleY = bottom - lift;

        // Body: turn around the bounds' centre, drop the turned body onto the stretcher, then the user's offsets.
        float deg = dead ? VisualsConfig.FallenRotation : (VisualsConfig.BossLie ? VisualsConfig.BossRotation : 0f);
        float bodyLift = dead ? VisualsConfig.FallenLift : (VisualsConfig.BossLie ? VisualsConfig.BossLift : 0f);
        float offX = dead ? VisualsConfig.FallenOffsetX : VisualsConfig.BossOffsetX;
        float offY = dead ? VisualsConfig.FallenOffsetY : VisualsConfig.BossOffsetY;
        float rad = Mathf.DegToRad(deg), sin = Math.Abs(Mathf.Sin(rad));
        if (s.Body != null && GodotObject.IsInstanceValid(s.Body))
        {
            Vector2 c = new(cx, cy);
            Vector2 turned = c + (s.BodyPos0 - c).Rotated(rad);
            float dy = (bottom - cy) * sin - lift - bodyLift;
            s.Body.Position = turned + new Vector2(offX, dy + offY);
            s.Body.Rotation = s.BodyRot0 + rad;
        }

        // Stretcher, built around (0,0) = (cx, poleY), so scale and offsets are plain node properties.
        float lying = Math.Max(bSize.X * (1f - sin) + bSize.Y * sin, bSize.X);
        float clothHalf = VisualsConfig.ClothLength > 0 ? VisualsConfig.ClothLength * 0.5f : lying * 0.5f;
        float x0, x1;
        if (carried)
        {
            x0 = -s.PoleBack / scale - VisualsConfig.PoleExtra;
            x1 = s.PoleFront / scale + VisualsConfig.PoleExtra;
        }
        else
        {
            x0 = -clothHalf - VisualsConfig.PoleExtra;
            x1 = clothHalf + VisualsConfig.PoleExtra;
        }
        var (back, front) = StretcherArt.Build(x0, x1, 0f, clothHalf, 0f, lift);
        Vector2 at = new(cx + VisualsConfig.StretcherOffsetX, poleY + VisualsConfig.StretcherOffsetY);
        Vector2 sc = Vector2.One * (VisualsConfig.StretcherScale > 0.01f ? VisualsConfig.StretcherScale : 1f);
        back.Position = front.Position = at;
        back.Scale = front.Scale = sc;
        visuals.AddChild(back);
        visuals.MoveChild(back, 0);
        visuals.AddChild(front);
        if (!VisualsConfig.FrontPoleOverBody)
            visuals.MoveChild(front, 1);
        s.Back = back;
        s.Front = front;
    }

    /// <summary>The hitbox bounds (the game's %Bounds control) as a rectangle in the visuals node's own space.</summary>
    internal static (Vector2 pos, Vector2 size) BoundsRect(NCreatureVisuals visuals)
    {
        Control? b = visuals.Bounds;
        if (b == null || !GodotObject.IsInstanceValid(b))
            return (new Vector2(-100f, -300f), new Vector2(200f, 300f));
        Transform2D g = b.GetGlobalTransform();
        Vector2 tl = visuals.ToLocal(g * Vector2.Zero), br = visuals.ToLocal(g * b.Size);
        Vector2 pos = new(Math.Min(tl.X, br.X), Math.Min(tl.Y, br.Y));
        return (pos, new Vector2(Math.Abs(br.X - tl.X), Math.Abs(br.Y - tl.Y)));
    }

    private static Slot? SlotOf(NCreature node)
    {
        if (Slots.TryGetValue(node.GetInstanceId(), out Slot? s))
            return s;
        if (!node.Entity.IsPlayer)
            return null;
        // A player we did not see laid out (should not happen): track it with its current look as the original.
        Node2D? body = node.Body;
        s = new Slot { Node = node, OrigPos = node.Position, OrigModulate = node.Visuals.Modulate, Body = body, BodyPos0 = body?.Position ?? Vector2.Zero, BodyRot0 = body?.Rotation ?? 0f };
        Slots[node.GetInstanceId()] = s;
        return s;
    }

    /// <summary>A player just started dying: lay it on a stretcher once the death animation has played.</summary>
    internal static async void OnDeath(NCreature node)
    {
        try
        {
            if (!node.Entity.IsPlayer || !Team.Active || !VisualsConfig.Fallen)
                return;
            for (int i = 0; i < 60 && node.DeathAnimationTask is { IsCompleted: false }; i++)
            {
                if (!GodotObject.IsInstanceValid(node) || !node.IsInsideTree()) return;
                await node.ToSignal(node.GetTree().CreateTimer(0.1), SceneTreeTimer.SignalName.Timeout);
            }
            if (!GodotObject.IsInstanceValid(node) || !node.IsInsideTree()) return;
            if (VisualsConfig.FallenDelay > 0)
                await node.ToSignal(node.GetTree().CreateTimer(VisualsConfig.FallenDelay), SceneTreeTimer.SignalName.Timeout);
            if (!GodotObject.IsInstanceValid(node) || !node.IsInsideTree() || !node.Entity.IsDead) return;
            Slot? s = SlotOf(node);
            if (s == null) return;
            Apply(s);
            StretcherSpireMod.Note($"visuals: {node.Entity.Player?.Character.Id.Entry} fallen, on a stretcher");
        }
        catch (Exception e)
        {
            StretcherSpireMod.Note("visuals: fallen stretcher failed: " + e.Message);
        }
    }

    /// <summary>A player is being revived: take the fallen stretcher away while the game fades the body out and in.</summary>
    internal static async void OnRevive(NCreature node)
    {
        try
        {
            if (!node.Entity.IsPlayer || !Slots.TryGetValue(node.GetInstanceId(), out Slot? s))
                return;
            if (s.Back == null && !s.InFormation)
                return;
            // The game's revive fades the body to transparent in 0.2 s; swap the look then.
            await node.ToSignal(node.GetTree().CreateTimer(0.2), SceneTreeTimer.SignalName.Timeout);
            if (Valid(s))
                Apply(s);
        }
        catch (Exception e)
        {
            StretcherSpireMod.Note("visuals: revive cleanup failed: " + e.Message);
        }
    }

    private static void Safe(string where, Action a)
    {
        try { a(); } catch (Exception e) { StretcherSpireMod.Note($"visuals: {where} failed: {e.Message}"); }
    }
}

[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom.PositionPlayersAndPets))]
internal static class StretcherLayoutPatch
{
    private static void Postfix(List<NCreature> creatureNodes, float scaling, bool fullyCenterPlayers)
    {
        try { StretcherVisuals.OnLayout(creatureNodes, scaling, fullyCenterPlayers); }
        catch (Exception e) { StretcherSpireMod.Note("visuals: layout hook failed, original look kept: " + e.Message); }
    }
}

[HarmonyPatch(typeof(NCreature), nameof(NCreature.StartDeathAnim))]
internal static class StretcherDeathPatch
{
    private static void Postfix(NCreature __instance)
    {
        try { StretcherVisuals.OnDeath(__instance); }
        catch (Exception e) { StretcherSpireMod.Note("visuals: death hook failed: " + e.Message); }
    }
}

[HarmonyPatch(typeof(NCreature), nameof(NCreature.StartReviveAnim))]
internal static class StretcherRevivePatch
{
    private static void Prefix(NCreature __instance)
    {
        try { StretcherVisuals.OnRevive(__instance); }
        catch (Exception e) { StretcherSpireMod.Note("visuals: revive hook failed: " + e.Message); }
    }
}
