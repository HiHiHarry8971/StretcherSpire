using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace StretcherSpire.VisualArt;

/// <summary>
/// The stretcher team's rest site: 老大's sitting rest-site animation is hidden and replaced by 老大 lying asleep on a
/// stretcher (his own combat body, idle animation, turned to lie down), drooling, with floating Zzz and a palm-leaf fan
/// waving at his head from the side of the nearest teammate. The teammates keep their own rest-site animations (they sit
/// up on watch). Only drawing nodes are added; the rest-site UI, 老大's hitbox and thought bubbles are untouched (only his
/// Node2D drawing children are hidden). Switch: <c>campfire</c> in visuals.txt. Any failure removes what was added and
/// shows the game's own scene again.
/// </summary>
internal static class CampfireScene
{
    private const string SceneName = "SS_Campfire";

    internal static void OnRoomReady(NRestSiteRoom room)
    {
        VisualsConfig.Refresh();
        if (!VisualsConfig.Campfire || !Team.Active)
            return;
        // One frame later, so every rest-site character has finished its own _Ready.
        Callable.From(() => Build(room)).CallDeferred();
    }

    private static void Build(NRestSiteRoom room)
    {
        NRestSiteCharacter? bossChar = null;
        var hidden = new List<CanvasItem>();
        Node2D? scene = null;
        try
        {
            if (!GodotObject.IsInstanceValid(room) || !room.IsInsideTree())
                return;
            Player? boss = room.Characters.Select(c => c.Player).FirstOrDefault(p => LocalContext.IsMe(p));
            bossChar = boss == null ? null : room.GetCharacterForPlayer(boss);
            if (boss == null || bossChar == null)
            {
                StretcherSpireMod.Note("campfire: no rest-site character for 老大, original scene kept");
                return;
            }

            scene = new Node2D { Name = SceneName, Modulate = VisualsConfig.CampfireTint };
            scene.Position = new Vector2(VisualsConfig.CampfireOffsetX, VisualsConfig.CampfireOffsetY);

            // Hide 老大's sitting animation (spine nodes, and the Necrobinder's fire sprites / Osty), keep ControlRoot.
            foreach (Node2D n in bossChar.GetChildren().OfType<Node2D>())
            {
                if (!n.Visible) continue;
                n.Visible = false;
                hidden.Add(n);
            }
            bossChar.AddChild(scene);
            // The rest-site slots (BgContainer/Character_N) are scaled to 0.5; the combat body is drawn for scale 1, so
            // undo the slot's scale (the game-over screen likewise shows combat bodies at the rest character's own scale).
            float slotScale = bossChar.GetParent() is Control slot && Math.Abs(slot.Scale.X) > 0.01f ? Math.Abs(slot.Scale.X) : 1f;
            float sceneScale = (VisualsConfig.CampfireScale > 0.01f ? VisualsConfig.CampfireScale : 1f) / slotScale;
            scene.Scale = Vector2.One * sceneScale;
            // Below ControlRoot, so 老大's thought bubble and selection reticle stay on top.
            Node? controlRoot = bossChar.GetNodeOrNull("ControlRoot");
            if (controlRoot != null) bossChar.MoveChild(scene, controlRoot.GetIndex());

            // 老大's body, created like the game-over screen does for rest-site deaths. It goes into the tree first, so its
            // own _Ready sets up the Spine body and %Bounds; then it is turned to lie down. Inside the rest-site character
            // node it already gets that node's scale.
            NCreatureVisuals body = boss.Creature.CreateVisuals() ?? throw new InvalidOperationException("no creature visuals");
            var pivot = new Node2D { Name = "SS_Sleeper" };
            scene.AddChild(pivot);
            pivot.AddChild(body);
            float bodyScale = VisualsConfig.CampfireBodyScale > 0.01f ? VisualsConfig.CampfireBodyScale : 1f;

            // Nothing of the combat body may take clicks away from the rest-site UI.
            foreach (Control c in Descendants(body).OfType<Control>())
                c.MouseFilter = Control.MouseFilterEnum.Ignore;
            var (bPos, bSize) = StretcherVisuals.BoundsRect(body);
            if (bSize.X < 1f || bSize.Y < 1f) { bPos = new Vector2(-100f, -300f); bSize = new Vector2(200f, 300f); }
            Vector2 centre = bPos + bSize * 0.5f;
            float rad = Mathf.DegToRad(VisualsConfig.CampfireBodyRotation);
            float sin = Math.Abs(Mathf.Sin(rad)), cos = Math.Abs(Mathf.Cos(rad));
            float lyingLen = (bSize.X * cos + bSize.Y * sin) * bodyScale;   // along the stretcher
            float lyingThick = (bSize.X * sin + bSize.Y * cos) * bodyScale; // its height when lying

            float poleY = -VisualsConfig.CampfireGroundHeight;
            float clothHalf = lyingLen * 0.5f;
            float poleHalf = clothHalf + VisualsConfig.PoleExtra;
            var (back, front) = StretcherArt.Build(-poleHalf, poleHalf, 0f, clothHalf, 0f, VisualsConfig.CampfireGroundHeight);
            back.Position = front.Position = new Vector2(0f, poleY);
            scene.AddChild(back);
            scene.MoveChild(back, 0);
            scene.AddChild(front);
            if (!VisualsConfig.FrontPoleOverBody) scene.MoveChild(front, 1);

            body.Position = -centre;
            pivot.Scale = Vector2.One * bodyScale;
            pivot.Rotation = rad;
            pivot.Position = new Vector2(0f, poleY - lyingThick * 0.5f + VisualsConfig.CampfireBodyLift);
            body.SpineAnimation.SetAnimation("idle_loop");

            // Where the head is: rotating "up" by rad points to the head end (-90 = head to the left).
            Vector2 headDir = Vector2.Up.Rotated(rad);
            Vector2 head = pivot.Position + headDir * (lyingLen * 0.5f - lyingThick * 0.35f);
            Vector2 mouth = head + new Vector2(VisualsConfig.DroolOffsetX, VisualsConfig.DroolOffsetY + lyingThick * 0.1f);

            if (VisualsConfig.CampfireDrool) Drool(scene, mouth);
            if (VisualsConfig.CampfireZzz) Zzz(scene, head + new Vector2(0f, -lyingThick * 0.6f));
            if (VisualsConfig.CampfireFan)
            {
                // The fan comes from the side of the nearest teammate, held over the head.
                Vector2 headGlobal = scene.ToGlobal(head);
                NRestSiteCharacter? mate = room.Characters.Where(c => c != bossChar && GodotObject.IsInstanceValid(c))
                    .OrderBy(c => c.GlobalPosition.DistanceTo(headGlobal)).FirstOrDefault();
                float side = mate != null && mate.GlobalPosition.X < headGlobal.X ? -1f : 1f;
                Fan(scene, head + new Vector2(side * 70f + VisualsConfig.FanOffsetX, -lyingThick * 0.9f + VisualsConfig.FanOffsetY), side);
            }
            StretcherSpireMod.Note($"campfire: scene built (body bounds {bSize}, body scale {bodyScale:0.##}, slot scale {slotScale:0.##}, scene scale {sceneScale:0.##}, hidden {hidden.Count}: {string.Join(",", hidden.Select(h => h.Name.ToString()))})");
            Describe("built", scene, body, bossChar, room);
            var check = scene;
            var bodyRef = body;
            var charRef = bossChar;
            var hiddenRef = hidden.ToList();
            room.GetTree().CreateTimer(2.0).Timeout += () =>
            {
                try
                {
                    Describe("after 2s", check, bodyRef, charRef, room);
                    StretcherSpireMod.Note("campfire: after 2s, hidden nodes still hidden: "
                        + string.Join(",", hiddenRef.Where(GodotObject.IsInstanceValid).Select(h => $"{h.Name}={!h.Visible}")));
                }
                catch (Exception e) { StretcherSpireMod.Note("campfire: check failed: " + e.Message); }
            };
        }
        catch (Exception e)
        {
            StretcherSpireMod.Note("campfire: building the scene failed, original scene shown: " + e.Message);
            try
            {
                if (scene != null && GodotObject.IsInstanceValid(scene)) scene.QueueFree();
                foreach (CanvasItem n in hidden)
                    if (GodotObject.IsInstanceValid(n)) n.Visible = true;
            }
            catch (Exception e2) { StretcherSpireMod.Note("campfire: restoring failed: " + e2.Message); }
        }
    }

    /// <summary>Logs where the scene ended up and anything that could keep it from being seen.</summary>
    private static void Describe(string when, Node2D scene, NCreatureVisuals body, NRestSiteCharacter bossChar, NRestSiteRoom room)
    {
        if (!GodotObject.IsInstanceValid(scene))
        {
            StretcherSpireMod.Note($"campfire [{when}]: scene node is gone (freed)");
            return;
        }
        static string Info(CanvasItem c)
        {
            // Effective z: add up relative z_index until a node with z_as_relative = false.
            int z = 0;
            float alpha = 1f;
            for (Node? n = c; n != null; n = n.GetParent())
            {
                if (n is CanvasItem ci)
                {
                    alpha *= ci.Modulate.A;
                    z += ci.ZIndex;
                    if (!ci.ZAsRelative) break;
                }
            }
            Transform2D g = c.GetGlobalTransform();
            return $"{c.GetPath()} visible_in_tree={c.IsVisibleInTree()} global_pos={g.Origin} global_scale={g.Scale} z={z} alpha={alpha:0.##} self_mod={c.SelfModulate}";
        }
        Rect2 view = scene.GetViewport()?.GetVisibleRect() ?? new Rect2();
        Vector2 canvasPos = scene.GetGlobalTransformWithCanvas().Origin;
        StretcherSpireMod.Note($"campfire [{when}]: scene {Info(scene)} on_screen_pos={canvasPos} view={view}");
        if (GodotObject.IsInstanceValid(body))
        {
            var (bp, bs) = StretcherVisuals.BoundsRect(body);
            StretcherSpireMod.Note($"campfire [{when}]: body {Info(body)} bounds={bp}/{bs} children={body.GetChildCount()}");
        }
        if (GodotObject.IsInstanceValid(bossChar))
        {
            StretcherSpireMod.Note($"campfire [{when}]: 老大 slot {Info(bossChar)} children=" + string.Join(",", bossChar.GetChildren().Select(n => n.Name.ToString())));
            if (bossChar.GetParent() is CanvasItem p) StretcherSpireMod.Note($"campfire [{when}]: slot parent {Info(p)}");
        }
        StretcherSpireMod.Note($"campfire [{when}]: room is current={GodotObject.IsInstanceValid(room) && NRestSiteRoom.Instance == room}, room visible_in_tree={GodotObject.IsInstanceValid(room) && room.IsVisibleInTree()}");
    }

    private static IEnumerable<Node> Descendants(Node n)
    {
        foreach (Node c in n.GetChildren())
        {
            yield return c;
            foreach (Node d in Descendants(c)) yield return d;
        }
    }

    /// <summary>A drop of drool that swells at the mouth, falls, and starts again.</summary>
    private static void Drool(Node parent, Vector2 at)
    {
        var root = new Node2D { Name = "SS_Drool", Position = at };
        var thread = new Line2D { Points = new[] { Vector2.Zero, new Vector2(0f, 10f) }, Width = 3f, DefaultColor = VisualsConfig.DroolColor };
        var drop = new Polygon2D { Polygon = DropShape(7f), Color = VisualsConfig.DroolColor, Position = new Vector2(0f, 10f) };
        root.AddChild(thread);
        root.AddChild(drop);
        parent.AddChild(root); // tweens start once the nodes are in the tree
        var tw = root.CreateTween().SetLoops();
        tw.TweenProperty(drop, "scale", Vector2.One, 1.4).From(Vector2.One * 0.3f);
        tw.Parallel().TweenProperty(thread, "scale", new Vector2(1f, 1.6f), 1.4).From(Vector2.One);
        tw.TweenProperty(drop, "position", new Vector2(0f, 40f), 0.35).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Quad);
        tw.Parallel().TweenProperty(drop, "modulate:a", 0f, 0.35);
        tw.TweenCallback(Callable.From(() => { drop.Position = new Vector2(0f, 10f); drop.Modulate = Colors.White; thread.Scale = Vector2.One; }));
        tw.TweenInterval(0.6);
    }

    private static Vector2[] DropShape(float r)
    {
        var pts = new List<Vector2> { new(0f, -r * 1.6f) };
        for (int i = 0; i <= 12; i++)
        {
            float a = Mathf.Pi * (-0.15f + 1.3f * i / 12f);
            pts.Add(new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r));
        }
        return pts.ToArray();
    }

    /// <summary>Three Zs floating up from the head, one after another, fading out.</summary>
    private static void Zzz(Node parent, Vector2 at)
    {
        var root = new Node2D { Name = "SS_Zzz", Position = at };
        parent.AddChild(root);
        for (int i = 0; i < 3; i++)
        {
            var z = new Label
            {
                Text = "Z",
                Modulate = new Color(1f, 1f, 1f, 0f),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            z.AddThemeFontSizeOverride("font_size", 30 - i * 6);
            z.AddThemeColorOverride("font_color", VisualsConfig.ZzzColor);
            z.AddThemeColorOverride("font_outline_color", new Color(0.1f, 0.07f, 0.06f));
            z.AddThemeConstantOverride("outline_size", 6);
            root.AddChild(z);
            var tw = z.CreateTween().SetLoops();
            tw.TweenInterval(i * 0.8);
            tw.TweenCallback(Callable.From(() => { z.Position = Vector2.Zero; z.Modulate = new Color(1f, 1f, 1f, 0f); }));
            tw.TweenProperty(z, "modulate:a", 1f, 0.4);
            tw.Parallel().TweenProperty(z, "position", new Vector2(26f, -70f), 2.4);
            tw.TweenProperty(z, "modulate:a", 0f, 0.5);
            tw.TweenInterval(2.4 - i * 0.8 + 0.01);
        }
    }

    /// <summary>A palm-leaf fan: the handle end is the pivot, the leaf swings back and forth over the head.</summary>
    private static void Fan(Node parent, Vector2 at, float side)
    {
        float sc = VisualsConfig.FanScale > 0.01f ? VisualsConfig.FanScale : 1f;
        var pivot = new Node2D { Name = "SS_Fan", Position = at, Scale = new Vector2(side * sc, sc) };
        // Drawn pointing left (toward the head when side = +1, i.e. the holder is to the right).
        var arm = new Node2D { Rotation = Mathf.DegToRad(-20f) };
        arm.AddChild(new Line2D
        {
            Points = new[] { Vector2.Zero, new Vector2(-38f, 0f) },
            Width = 6f,
            DefaultColor = VisualsConfig.PoleEndColor,
            BeginCapMode = Line2D.LineCapMode.Round,
        });
        var leaf = new List<Vector2>();
        Vector2 c = new(-70f, 0f);
        for (int i = 0; i < 30; i++)
        {
            float t = Mathf.Tau * i / 30f;
            float r = 30f * (0.9f + 0.1f * Mathf.Cos(t * 7f));
            leaf.Add(c + new Vector2(Mathf.Cos(t) * r * 1.05f, Mathf.Sin(t) * r * 0.85f));
        }
        var arr = leaf.ToArray();
        arm.AddChild(new Polygon2D { Polygon = arr, Color = VisualsConfig.FanColor });
        arm.AddChild(new Line2D { Points = arr.Append(arr[0]).ToArray(), Width = 2.5f, DefaultColor = VisualsConfig.FanEdgeColor, JointMode = Line2D.LineJointMode.Round });
        for (int i = 0; i < 7; i++)
        {
            float a = Mathf.Pi + Mathf.DegToRad(-60f + 20f * i);
            arm.AddChild(new Line2D { Points = new[] { new Vector2(-38f, 0f), c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 24f }, Width = 2f, DefaultColor = VisualsConfig.FanEdgeColor });
        }
        pivot.AddChild(arm);
        parent.AddChild(pivot);
        float speed = VisualsConfig.FanSpeed > 0.05f ? VisualsConfig.FanSpeed : 1f;
        double half = 0.45 / speed;
        var tw = arm.CreateTween().SetLoops();
        tw.TweenProperty(arm, "rotation", Mathf.DegToRad(25f), half).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        tw.TweenProperty(arm, "rotation", Mathf.DegToRad(-20f), half).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
    }
}

[HarmonyPatch(typeof(NRestSiteRoom), nameof(NRestSiteRoom._Ready))]
internal static class CampfireRoomPatch
{
    private static void Postfix(NRestSiteRoom __instance)
    {
        try { CampfireScene.OnRoomReady(__instance); }
        catch (Exception e) { StretcherSpireMod.Note("campfire: hook failed, original scene kept: " + e.Message); }
    }
}
