using System;
using System.Collections.Generic;
using System.IO;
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
/// The stretcher team's rest site, layout C of docs/campfire-storyboard.md: a low, dark shot around the game's own fire.
/// 前担 sits big in the lower left, 后担 in the lower right (the game's own rest-site sitting animations, scaled up and
/// moved down); 老大 sleeps behind the fire on a stretcher propped on two crates, his combat body frozen on the last frame
/// of <c>die</c> under a patched quilt, with Zzz and drool into a bucket. The stretcher, quilt, pillow and bucket are
/// the mod's own pictures (<c>assets/campfire_*.png</c>); the darkening, the long shadows thrown up the wall, the fire's
/// glow, Zzz and drool are drawn in code. When the game puts the fire out, the glow goes and the scene turns cold.
///
/// Every game node that is changed (the characters' position, scale, flip, visibility) is recorded first and put back if
/// anything fails, so a failure shows the game's own scene. Nothing added takes mouse input. Switch: <c>campfire</c> in
/// visuals.txt.
/// </summary>
internal static class CampfireScene
{
    private const string BackName = "SS_CampfireBack";
    private const string StretcherName = "SS_CampfireStretcher";
    private const string GlowName = "SS_CampfireGlow";

    // The art is drawn at twice its in-game size.
    private const float ArtScale = 0.5f;

    private static readonly Dictionary<string, Texture2D?> Textures = new();

    internal static void OnRoomReady(NRestSiteRoom room)
    {
        VisualsConfig.Refresh();
        if (!VisualsConfig.Campfire || !Team.Active)
            return;
        // One frame later, so every rest-site character has finished its own _Ready.
        Callable.From(() => Build(room)).CallDeferred();
    }

    private static Texture2D? Tex(string name)
    {
        if (Textures.TryGetValue(name, out var t) && t != null && GodotObject.IsInstanceValid(t))
            return t;
        string path = Path.Combine(ModDependencies.ModDir, "assets", "campfire_" + name + ".png");
        Texture2D? tex = null;
        if (File.Exists(path))
        {
            Image img = Image.LoadFromFile(path);
            if (img != null && !img.IsEmpty())
            {
                img.GenerateMipmaps();
                tex = ImageTexture.CreateFromImage(img);
            }
        }
        Textures[name] = tex;
        return tex;
    }

    private static void Build(NRestSiteRoom room)
    {
        var undo = new List<Action>();
        var added = new List<Node>();
        try
        {
            if (!GodotObject.IsInstanceValid(room) || !room.IsInsideTree())
                return;

            // ---- validate first: nothing of the game is changed until everything we need is here ----
            Player? boss = room.Characters.Select(c => c.Player).FirstOrDefault(p => LocalContext.IsMe(p));
            NRestSiteCharacter? bossChar = boss == null ? null : room.GetCharacterForPlayer(boss);
            if (boss == null || bossChar == null)
            {
                StretcherSpireMod.Note("campfire: no rest-site character for 老大, original scene kept");
                return;
            }
            string[] art = { "stretcher", "blanket", "pillow", "bucket" };
            string[] missing = art.Where(a => Tex(a) == null).ToArray();
            if (missing.Length > 0)
            {
                StretcherSpireMod.Note($"campfire: missing art {string.Join(",", missing)} in {Path.Combine(ModDependencies.ModDir, "assets")}, original scene kept");
                return;
            }
            Control? bg = room.GetNodeOrNull<Control>("BgContainer");
            if (bg == null || bg.GetChildCount() == 0)
            {
                StretcherSpireMod.Note("campfire: no BgContainer, original scene kept");
                return;
            }
            // 前担 first, then 后担, then anyone else (替补担 keeps the game's seat).
            List<NRestSiteCharacter> mates = Team.Teammates()
                .Select(p => room.GetCharacterForPlayer(p))
                .Where(c => c != null && GodotObject.IsInstanceValid(c))
                .Select(c => c!)
                .ToList();

            Geometry geo = Measure(room, bg);

            // ---- our own nodes ----
            // Back layer, right after the act's background: darkening, long shadows, then the stretcher, then the glow.
            // The characters' slots come after it, so both 小弟 are drawn in front of everything we add.
            var back = new Node2D { Name = BackName };
            bg.AddChild(back);
            bg.MoveChild(back, 1);
            added.Add(back);
            Vector2 bgScale = bg.GetGlobalTransform().Scale;
            float inv = Math.Abs(bgScale.X) > 0.001f ? 1f / Math.Abs(bgScale.X) : 1f; // back is in global units
            back.Scale = Vector2.One * inv;
            back.GlobalPosition = Vector2.Zero;

            if (VisualsConfig.CampfireDarken > 0.001f)
                back.AddChild(Darkening(geo));

            float s = VisualsConfig.CampfireScale > 0.01f ? VisualsConfig.CampfireScale : 1f;
            Vector2 ground = new(geo.Fire.X + VisualsConfig.CampfireOffsetX, geo.Fire.Y + VisualsConfig.CampfireOffsetY);

            // 小弟 targets (feet), worked out before anything moves so the shadows can go under them.
            float mateY = VisualsConfig.CampfireMateY;
            var targets = new List<(NRestSiteCharacter c, Vector2 at, bool left)>();
            for (int i = 0; i < Math.Min(2, mates.Count); i++)
            {
                bool left = i == 0;
                float x = geo.Fire.X + (left ? -1f : 1f) * VisualsConfig.CampfireMateDx;
                targets.Add((mates[i], new Vector2(x, mateY), left));
            }

            var shadows = new Node2D { Name = "SS_Shadows" };
            if (VisualsConfig.CampfireShadows)
            {
                back.AddChild(shadows);
                foreach (var t in targets)
                    shadows.AddChild(LongShadow(t.at, geo.Fire, 150f * VisualsConfig.CampfireMateScale, geo.View));
                shadows.AddChild(LongShadow(ground, geo.Fire, 260f * s, geo.View, 0.7f));
            }

            var stretcher = new Node2D { Name = StretcherName, Position = ground, Scale = Vector2.One * s, Modulate = VisualsConfig.CampfireTint };
            back.AddChild(stretcher);
            BuildStretcher(stretcher, boss, out NCreatureVisuals body, out Vector2 head);
            Vector2 headGlobal = stretcher.ToGlobal(head);

            Node2D? glow = null;
            if (VisualsConfig.CampfireGlow)
            {
                glow = Glow(geo.Fire);
                back.AddChild(glow);
            }

            // ---- now change the game's nodes, each one recorded ----
            // 老大's sitting animation (and the Necrobinder's fire sprites / Osty) is hidden; ControlRoot (hitbox,
            // thought bubble anchors) stays and moves with him to the stretcher.
            foreach (Node2D n in bossChar.GetChildren().OfType<Node2D>().Where(n => n.Visible && !n.Name.ToString().StartsWith("SS_")))
            {
                Node2D node = n;
                node.Visible = false;
                undo.Add(() => { if (GodotObject.IsInstanceValid(node)) node.Visible = true; });
            }
            {
                Vector2 old = bossChar.GlobalPosition;
                NRestSiteCharacter bc = bossChar;
                undo.Add(() => { if (GodotObject.IsInstanceValid(bc)) bc.GlobalPosition = old; });
                bossChar.GlobalPosition = headGlobal + new Vector2(VisualsConfig.CampfireBossUiX, VisualsConfig.CampfireBossUiY);
            }

            var mateDrawn = new List<Node2D>(); // only the nodes we moved get the fire's tint (not bubbles added later)
            foreach (var t in targets)
                mateDrawn.AddRange(PlaceMate(room, t.c, t.at, t.left, geo, undo));
            if (mates.Count > 2)
                StretcherSpireMod.Note($"campfire: {mates.Count} teammates, the ones after 后担 keep the game's seats");
            if (mates.Count == 0)
                StretcherSpireMod.Note("campfire: no teammates at the rest site, only 老大's stretcher is shown");

            // The fire going out (the game hides %RestSiteLighting): glow off, the scene turns cold.
            Control? lighting = geo.Lighting;
            void FireState()
            {
                bool lit = lighting == null || !GodotObject.IsInstanceValid(lighting) || lighting.Visible;
                if (GodotObject.IsInstanceValid(stretcher))
                    stretcher.Modulate = lit ? VisualsConfig.CampfireTint : VisualsConfig.CampfireOutTint;
                if (glow != null && GodotObject.IsInstanceValid(glow))
                    glow.Visible = lit;
                if (GodotObject.IsInstanceValid(shadows))
                    shadows.Modulate = new Color(1f, 1f, 1f, lit ? 1f : 0.45f);
                foreach (Node2D d in mateDrawn)
                    if (GodotObject.IsInstanceValid(d))
                        d.Modulate = lit ? VisualsConfig.CampfireMateTint : VisualsConfig.CampfireOutTint;
                // The game shows the proceed button when the fire goes out: check the 小弟 against it once it is there.
                if (!lit && !_outChecked && GodotObject.IsInstanceValid(room))
                {
                    _outChecked = true;
                    Banter.CampfireOut();   // 火熄了 (台词库 v2)
                    room.GetTree().CreateTimer(1.5).Timeout += () =>
                    {
                        try
                        {
                            if (!GodotObject.IsInstanceValid(room) || !GodotObject.IsInstanceValid(back)) return;
                            Geometry now = Measure(room, bg);
                            foreach (var t in targets)
                                if (GodotObject.IsInstanceValid(t.c)) KeepClear(t.c, now);
                            Describe("fire out", room, now, back, body, bossChar, targets.Select(t => t.c));
                        }
                        catch (Exception e) { StretcherSpireMod.Note("campfire: fire-out check failed: " + e.Message); }
                    };
                }
            }
            _outChecked = false;
            if (lighting != null)
            {
                var cb = Callable.From(FireState);
                lighting.Connect(CanvasItem.SignalName.VisibilityChanged, cb);
                back.TreeExiting += () => { if (GodotObject.IsInstanceValid(lighting) && lighting.IsConnected(CanvasItem.SignalName.VisibilityChanged, cb)) lighting.Disconnect(CanvasItem.SignalName.VisibilityChanged, cb); };
            }
            FireState();

            StretcherSpireMod.Note($"campfire: scene built (C): fire {geo.Fire} ({geo.FireSource}), stretcher ground {ground} scale {s:0.##}, head {headGlobal}, "
                + $"mates {targets.Count}/{mates.Count}, lighting {(lighting == null ? "not found" : "found")}, die {(body.SpineAnimation.GetCurrentAnimationName() ?? "?")}");
            Describe("built", room, geo, back, body, bossChar, targets.Select(t => t.c));
            Banter.CampfireBuilt(room, VisualsConfig.CampfireZzz, VisualsConfig.CampfireDrool && VisualsConfig.CampfireBucket);   // 打呼噜, 口水桶 (台词库 v2)
            var bodyRef = body;
            var bossRef = bossChar;
            var mateRefs = targets.Select(t => t.c).ToList();
            room.GetTree().CreateTimer(2.0).Timeout += () =>
            {
                try { Describe("after 2s", room, Measure(room, bg), back, bodyRef, bossRef, mateRefs); }
                catch (Exception e) { StretcherSpireMod.Note("campfire: check failed: " + e.Message); }
            };
        }
        catch (Exception e)
        {
            StretcherSpireMod.Note("campfire: building the scene failed, original scene shown: " + e);
            for (int i = undo.Count - 1; i >= 0; i--)
            {
                try { undo[i](); }
                catch (Exception e2) { StretcherSpireMod.Note("campfire: restoring failed: " + e2.Message); }
            }
            foreach (Node n in added)
                if (GodotObject.IsInstanceValid(n)) n.QueueFree();
        }
    }

    // ------------------------------------------------------------------ geometry

    private sealed class Geometry
    {
        internal Rect2 View;
        internal Vector2 Fire;
        internal string FireSource = "";
        internal Rect2? Choices;
        internal Rect2? Proceed;
        internal Control? Lighting;
        internal List<Vector2> Slots = new();
    }

    private static Geometry Measure(NRestSiteRoom room, Control bg)
    {
        var g = new Geometry { View = room.GetViewport()?.GetVisibleRect() ?? new Rect2(0, 0, 1920, 1080) };
        for (int i = 1; i <= 4; i++)
            if (room.GetNodeOrNull<Control>($"BgContainer/Character_{i}") is Control slot)
                g.Slots.Add(slot.GlobalPosition);
        // The fire: x is the middle of the four seats around it, unless visuals.txt names it; y from visuals.txt.
        float fx = VisualsConfig.CampfireFireX;
        if (fx <= 0f)
        {
            fx = g.Slots.Count > 0 ? g.Slots.Average(p => p.X) : g.View.Size.X * 0.49f;
            g.FireSource = g.Slots.Count > 0 ? $"x from {g.Slots.Count} seats" : "x from screen";
        }
        else g.FireSource = "x from visuals.txt";
        g.Fire = new Vector2(fx, VisualsConfig.CampfireFireY);
        if (room.GetNodeOrNull<Control>("%ChoicesContainer") is Control choices)
            g.Choices = ScreenRect(choices);
        if (room.ProceedButton is Control proceed && GodotObject.IsInstanceValid(proceed))
            g.Proceed = proceed.IsVisibleInTree() ? ScreenRect(proceed) : null;
        Node? background = bg.GetChildCount() > 0 ? bg.GetChild(0) : null;
        g.Lighting = background?.GetNodeOrNull<Control>("%RestSiteLighting") ?? FindByName(background, "RestSiteLighting") as Control;
        return g;
    }

    private static Node? FindByName(Node? root, string name)
    {
        if (root == null) return null;
        foreach (Node c in root.GetChildren())
        {
            if (c.Name.ToString() == name) return c;
            if (FindByName(c, name) is Node f) return f;
        }
        return null;
    }

    // ------------------------------------------------------------------ the two 小弟

    private static IEnumerable<Node2D> DrawChildren(NRestSiteCharacter c) =>
        c.GetChildren().OfType<Node2D>().Where(n => !n.Name.ToString().StartsWith("SS_"));

    /// <summary>
    /// Moves a teammate's rest-site character to <paramref name="feet"/>, scales its drawing (and ControlRoot, so the
    /// hitbox and the thought-bubble anchors follow the bigger body; the bubbles themselves keep their size) and faces
    /// it toward the fire. Keeps the hitbox below the option cards and off the proceed button.
    /// </summary>
    private static bool _outChecked;

    private static List<Node2D> PlaceMate(NRestSiteRoom room, NRestSiteCharacter c, Vector2 feet, bool left, Geometry geo, List<Action> undo)
    {
        float k = VisualsConfig.CampfireMateScale > 0.05f ? VisualsConfig.CampfireMateScale : 1f;
        Vector2 oldPos = c.GlobalPosition;
        var scaled = new List<(CanvasItem n, Vector2 scale, Vector2 pos, Color mod)>();
        foreach (Node2D n in DrawChildren(c))
            scaled.Add((n, n.Scale, n.Position, n.Modulate));
        Control? controlRoot = c.GetNodeOrNull<Control>("ControlRoot");
        Vector2 rootScale = controlRoot?.Scale ?? Vector2.One, rootPos = controlRoot?.Position ?? Vector2.Zero;
        bool flipped = false;
        undo.Add(() =>
        {
            if (!GodotObject.IsInstanceValid(c)) return;
            if (flipped) c.FlipX();
            foreach (var (n, sc, pos, mod) in scaled)
                if (GodotObject.IsInstanceValid(n) && n is Node2D n2) { n2.Scale = sc; n2.Position = pos; n2.Modulate = mod; }
            if (controlRoot != null && GodotObject.IsInstanceValid(controlRoot)) { controlRoot.Scale = rootScale; controlRoot.Position = rootPos; }
            c.GlobalPosition = oldPos;
        });

        // Facing: the game flips every odd seat. Unflipped faces right (the seats left of the fire are even).
        int index = room.Characters.IndexOf(c);
        bool isFlipped = index % 2 == 1;
        bool wantFlipped = !left ^ VisualsConfig.CampfireMateFlip;
        if (isFlipped != wantFlipped)
        {
            c.FlipX();
            flipped = true;
        }

        foreach (Node2D n in DrawChildren(c))
        {
            n.Scale *= k;
            n.Position *= k;
        }
        if (controlRoot != null)
        {
            controlRoot.Scale *= k;
            controlRoot.Position *= k;
        }
        c.GlobalPosition = feet;
        KeepClear(c, geo);
        return scaled.Select(x => x.n).OfType<Node2D>().ToList();
    }

    /// <summary>Keeps a 小弟's hitbox (about the body) under the option cards and off the proceed button (if visible).</summary>
    private static void KeepClear(NRestSiteCharacter c, Geometry geo)
    {
        if (c.GetNodeOrNull<Control>("%Hitbox") is not Control hit) return;
        float margin = 8f;
        Rect2 r = ScreenRect(hit);
        if (geo.Choices is Rect2 ch && r.Position.Y < ch.End.Y + margin && r.End.X > ch.Position.X && r.Position.X < ch.End.X)
            c.GlobalPosition += new Vector2(0f, ch.End.Y + margin - r.Position.Y);
        r = ScreenRect(hit);
        if (geo.Proceed is Rect2 pr && pr.Size.X > 1f && r.Intersects(pr))
            c.GlobalPosition += new Vector2(pr.Position.X - margin - r.End.X, 0f);
    }

    /// <summary>A control's rect on screen from its four transformed corners (correct under a mirrored parent).</summary>
    private static Rect2 ScreenRect(Control c)
    {
        Transform2D t = c.GetGlobalTransform();
        Vector2 sz = c.Size;
        Vector2[] p = { t * Vector2.Zero, t * new Vector2(sz.X, 0f), t * new Vector2(0f, sz.Y), t * sz };
        Vector2 min = new(p.Min(v => v.X), p.Min(v => v.Y)), max = new(p.Max(v => v.X), p.Max(v => v.Y));
        return new Rect2(min, max - min);
    }

    // ------------------------------------------------------------------ 老大's stretcher

    /// <summary>
    /// The stretcher picture with its origin on the ground under its middle (art units are halved: the PNGs are 2x).
    /// Back to front: stretcher on crates, pillow, 老大's body (last frame of <c>die</c>), quilt, bucket, drool, Zzz.
    /// <paramref name="head"/> is where Zzz and drool start, in the stretcher node's space.
    /// </summary>
    private static void BuildStretcher(Node2D root, Player boss, out NCreatureVisuals body, out Vector2 head)
    {
        Sprite2D Put(string name, Vector2 bottomCentre)
        {
            Texture2D tex = Tex(name)!;
            var sp = new Sprite2D
            {
                Name = "SS_" + name,
                Texture = tex,
                Centered = false,
                Scale = Vector2.One * ArtScale,
                Position = bottomCentre - new Vector2(tex.GetWidth() * 0.5f, tex.GetHeight()) * ArtScale,
                TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
            };
            root.AddChild(sp);
            return sp;
        }

        // Stretcher art: 1120 x 380, crates down to 370, canvas top about 140 (all in 2x pixels).
        Put("stretcher", new Vector2(0f, 5f));
        float canvasTop = -(370f - 145f) * ArtScale; // local y of the canvas surface
        head = new Vector2(VisualsConfig.CampfireHeadX, canvasTop + VisualsConfig.CampfireHeadY);
        Put("pillow", new Vector2(head.X - 5f, canvasTop + 22f));

        body = boss.Creature.CreateVisuals() ?? throw new InvalidOperationException("no creature visuals");
        var pivot = new Node2D { Name = "SS_Sleeper" };
        root.AddChild(pivot);
        pivot.AddChild(body); // its _Ready sets up the Spine body
        foreach (Control ctl in Descendants(body).OfType<Control>())
            ctl.MouseFilter = Control.MouseFilterEnum.Ignore;
        // The body is in the stretcher's space, whose scale is campfire_scale; campfire_body_scale is its on-screen scale.
        float bodyScale = VisualsConfig.CampfireBodyScale > 0.01f ? VisualsConfig.CampfireBodyScale : 0.75f;
        float parentScale = Math.Abs(root.GetGlobalTransform().Scale.X);
        pivot.Scale = new Vector2(VisualsConfig.CampfireBodyFlip ? -1f : 1f, 1f) * (bodyScale / Math.Max(parentScale, 0.01f));
        pivot.Rotation = Mathf.DegToRad(VisualsConfig.CampfireBodyRotation);
        pivot.Position = new Vector2(VisualsConfig.CampfireBodyX, canvasTop + VisualsConfig.CampfireBodyY);
        // The last frame of the death animation, as the game shows a player who enters combat dead.
        if (body.SpineBody == null || !body.SpineBody.HasAnimation("die"))
            throw new InvalidOperationException("老大's body has no die animation");
        body.SpineAnimation.SetAnimation("die", loop: false);
        using (var track = body.SpineAnimation.GetCurrentTrack())
            track?.SetTrackTime(track.GetAnimationEnd());

        // The quilt covers the body from the shoulders down; its turned-down hem is at the head end (left).
        Put("blanket", new Vector2(VisualsConfig.CampfireBlanketX, canvasTop + 30f + VisualsConfig.CampfireBlanketY));

        // Bucket art: 170 x 190, water surface at 40 (2x pixels); it stands on the ground under the mouth.
        Vector2 mouth = head + new Vector2(10f, 14f);
        float bucketBottom = 2f;
        float rimY = bucketBottom - (190f - 40f) * ArtScale;
        if (VisualsConfig.CampfireBucket)
            Put("bucket", new Vector2(mouth.X, bucketBottom));
        if (VisualsConfig.CampfireDrool)
            Drool(root, mouth, VisualsConfig.CampfireBucket ? rimY - (mouth.Y + 10f) : 40f);
        if (VisualsConfig.CampfireZzz)
            Zzz(root, head + new Vector2(-10f, -30f));
    }

    // ------------------------------------------------------------------ light and shadow (code-drawn)

    /// <summary>Darkens the background toward the edges and the top, so the fire's circle is what you see.</summary>
    private static Control Darkening(Geometry geo)
    {
        var grad = new Gradient();
        float a = Mathf.Clamp(VisualsConfig.CampfireDarken, 0f, 1f);
        grad.SetColor(0, new Color(0f, 0f, 0f, 0f));
        grad.SetColor(1, new Color(0.02f, 0.01f, 0.03f, a));
        grad.SetOffset(0, 0.28f);
        grad.SetOffset(1, 1f);
        var tex = new GradientTexture2D
        {
            Gradient = grad,
            Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.72f),
            FillTo = new Vector2(1.05f, 0.0f),
            Width = 256,
            Height = 144,
        };
        return new TextureRect
        {
            Name = "SS_Dark",
            Texture = tex,
            Position = geo.View.Position,
            Size = geo.View.Size,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
    }

    /// <summary>
    /// A long shadow thrown up the cave wall by someone standing at <paramref name="feet"/> in front of a low fire: a
    /// band from the feet away from the fire and upward, fading out. It flickers with the fire.
    /// </summary>
    private static Node2D LongShadow(Vector2 feet, Vector2 fire, float width, Rect2 view, float strength = 1f)
    {
        Vector2 away = (feet - fire);
        float lean = Mathf.Clamp(away.X / 900f, -0.6f, 0.6f);
        float topY = view.Position.Y + view.Size.Y * 0.05f;
        float h = feet.Y - topY;
        var root = new Node2D { Name = "SS_Shadow", Position = feet };
        float baseA = Mathf.Clamp(VisualsConfig.CampfireShadowAlpha * strength, 0f, 1f);
        var poly = new Polygon2D
        {
            Polygon = new[]
            {
                new Vector2(-width * 0.5f, 0f), new Vector2(width * 0.5f, 0f),
                new Vector2(width * 0.9f + lean * h, -h), new Vector2(-width * 0.9f + lean * h, -h),
            },
            VertexColors = new[]
            {
                new Color(0f, 0f, 0f, baseA), new Color(0f, 0f, 0f, baseA),
                new Color(0f, 0f, 0f, 0f), new Color(0f, 0f, 0f, 0f),
            },
        };
        root.AddChild(poly);
        root.TreeEntered += () =>
        {
            var tw = root.CreateTween().SetLoops();
            tw.TweenProperty(root, "scale", new Vector2(1.03f, 1.05f), 0.35).SetTrans(Tween.TransitionType.Sine);
            tw.TweenProperty(root, "scale", new Vector2(0.98f, 0.97f), 0.5).SetTrans(Tween.TransitionType.Sine);
            tw.TweenProperty(root, "scale", Vector2.One, 0.4).SetTrans(Tween.TransitionType.Sine);
        };
        return root;
    }

    /// <summary>The fire's warm glow, added over the stretcher's lower edge: a soft additive circle that flickers.</summary>
    private static Node2D Glow(Vector2 fire)
    {
        var grad = new Gradient();
        Color c = VisualsConfig.CampfireGlowColor;
        grad.SetColor(0, c);
        grad.SetColor(1, new Color(c.R, c.G, c.B, 0f));
        var tex = new GradientTexture2D
        {
            Gradient = grad,
            Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.5f),
            FillTo = new Vector2(1f, 0.5f),
            Width = 128,
            Height = 128,
        };
        float r = VisualsConfig.CampfireGlowRadius;
        var root = new Node2D { Name = GlowName, Position = fire + new Vector2(0f, -40f) };
        var sp = new Sprite2D
        {
            Texture = tex,
            Scale = new Vector2(2f * r / 128f, 1.5f * r / 128f),
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
        };
        root.AddChild(sp);
        root.TreeEntered += () =>
        {
            var tw = sp.CreateTween().SetLoops();
            tw.TweenProperty(sp, "modulate:a", 0.82f, 0.3).SetTrans(Tween.TransitionType.Sine);
            tw.TweenProperty(sp, "modulate:a", 1f, 0.45).SetTrans(Tween.TransitionType.Sine);
            tw.TweenProperty(sp, "modulate:a", 0.9f, 0.25).SetTrans(Tween.TransitionType.Sine);
            tw.TweenProperty(sp, "modulate:a", 1f, 0.5).SetTrans(Tween.TransitionType.Sine);
        };
        return root;
    }

    // ------------------------------------------------------------------ log

    /// <summary>Logs where everything ended up, against the UI, so the layout can be tuned from one test.</summary>
    private static void Describe(string when, NRestSiteRoom room, Geometry geo, Node2D back, NCreatureVisuals body, NRestSiteCharacter bossChar, IEnumerable<NRestSiteCharacter> mates)
    {
        if (!GodotObject.IsInstanceValid(back))
        {
            StretcherSpireMod.Note($"campfire [{when}]: scene node is gone (freed)");
            return;
        }
        StretcherSpireMod.Note($"campfire [{when}]: view {geo.View}, seats {string.Join(" ", geo.Slots.Select(p => $"({p.X:0},{p.Y:0})"))}, "
            + $"cards {R(geo.Choices)}, proceed {R(geo.Proceed)} visible={room.ProceedButton?.IsVisibleInTree()}");
        if (GodotObject.IsInstanceValid(body))
        {
            var (bp, bs) = StretcherVisuals.BoundsRect(body);
            Transform2D t = body.GetGlobalTransform();
            StretcherSpireMod.Note($"campfire [{when}]: 老大 body global {t.Origin} scale {t.Scale} bounds {bp}/{bs} anim {body.SpineAnimation.GetCurrentAnimationName()} visible={body.IsVisibleInTree()}");
        }
        if (GodotObject.IsInstanceValid(bossChar) && bossChar.GetNodeOrNull<Control>("%Hitbox") is Control bh)
            StretcherSpireMod.Note($"campfire [{when}]: 老大 seat moved to {bossChar.GlobalPosition}, hitbox {R(ScreenRect(bh))}");
        int i = 0;
        foreach (NRestSiteCharacter m in mates)
        {
            string name = i++ == 0 ? "前担" : "后担";
            if (!GodotObject.IsInstanceValid(m)) continue;
            Rect2? hit = m.GetNodeOrNull<Control>("%Hitbox") is Control hb ? ScreenRect(hb) : null;
            bool overCards = hit is Rect2 h && geo.Choices is Rect2 c && h.Intersects(c);
            bool overProceed = hit is Rect2 h2 && geo.Proceed is Rect2 p && p.Size.X > 1f && h2.Intersects(p);
            StretcherSpireMod.Note($"campfire [{when}]: {name} at {m.GlobalPosition} scale {m.GetGlobalTransform().Scale}, hitbox {R(hit)}"
                + (overCards ? " OVER THE CARDS" : "") + (overProceed ? " OVER THE PROCEED BUTTON" : ""));
        }
        if (when == "built")
        {
            Control bgc = room.GetNode<Control>("BgContainer");
            Node? background = bgc.GetChildCount() > 0 ? bgc.GetChild(0) : null;
            if (background != null)
                StretcherSpireMod.Note("campfire: background tree: " + Tree(background, 0, 3));
            StretcherSpireMod.Note("campfire: BgContainer children: " + string.Join(",", bgc.GetChildren().Select(n => n.Name.ToString())));
        }
    }

    private static string R(Rect2? r) => r is Rect2 x ? $"({x.Position.X:0},{x.Position.Y:0} {x.Size.X:0}x{x.Size.Y:0})" : "none";

    private static string Tree(Node n, int depth, int max)
    {
        string self = n.Name + ":" + n.GetClass() + (n is CanvasItem ci && !ci.Visible ? "(hidden)" : "")
            + (n is Node2D n2 ? $"@{n2.GlobalPosition.X:0},{n2.GlobalPosition.Y:0}" : n is Control c ? $"@{c.GlobalPosition.X:0},{c.GlobalPosition.Y:0}" : "");
        if (depth >= max || n.GetChildCount() == 0) return self;
        return self + "[" + string.Join(" ", n.GetChildren().Take(12).Select(c => Tree(c, depth + 1, max))) + (n.GetChildCount() > 12 ? " …" : "") + "]";
    }

    private static IEnumerable<Node> Descendants(Node n)
    {
        foreach (Node c in n.GetChildren())
        {
            yield return c;
            foreach (Node d in Descendants(c)) yield return d;
        }
    }

    // ------------------------------------------------------------------ drool and Zzz

    /// <summary>A drop of drool that swells at the mouth, falls <paramref name="fall"/> pixels, and starts again.</summary>
    private static void Drool(Node parent, Vector2 at, float fall)
    {
        var root = new Node2D { Name = "SS_Drool", Position = at };
        var thread = new Line2D { Points = new[] { Vector2.Zero, new Vector2(0f, 10f) }, Width = 3f, DefaultColor = VisualsConfig.DroolColor };
        var drop = new Polygon2D { Polygon = DropShape(6f), Color = VisualsConfig.DroolColor, Position = new Vector2(0f, 10f) };
        root.AddChild(thread);
        root.AddChild(drop);
        parent.AddChild(root); // tweens start once the nodes are in the tree
        var tw = root.CreateTween().SetLoops();
        tw.TweenProperty(drop, "scale", Vector2.One, 1.4).From(Vector2.One * 0.3f);
        tw.Parallel().TweenProperty(thread, "scale", new Vector2(1f, 1.8f), 1.4).From(Vector2.One);
        tw.TweenProperty(drop, "position", new Vector2(0f, 10f + Math.Max(fall, 20f)), 0.45).SetEase(Tween.EaseType.In).SetTrans(Tween.TransitionType.Quad);
        tw.TweenProperty(drop, "modulate:a", 0f, 0.08);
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

    /// <summary>Three Zs floating up and to the left from the head, one after another, growing and fading out.</summary>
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
            z.AddThemeFontSizeOverride("font_size", 34);
            z.AddThemeColorOverride("font_color", VisualsConfig.ZzzColor);
            z.AddThemeColorOverride("font_outline_color", new Color(0.1f, 0.07f, 0.06f));
            z.AddThemeConstantOverride("outline_size", 8);
            root.AddChild(z);
            var tw = z.CreateTween().SetLoops();
            tw.TweenInterval(i * 0.9);
            tw.TweenCallback(Callable.From(() => { z.Position = Vector2.Zero; z.Scale = Vector2.One * 0.6f; z.Modulate = new Color(1f, 1f, 1f, 0f); }));
            tw.TweenProperty(z, "modulate:a", 1f, 0.4);
            tw.Parallel().TweenProperty(z, "position", new Vector2(-40f, -60f), 2.7);
            tw.Parallel().TweenProperty(z, "scale", Vector2.One * 1.35f, 2.7);
            tw.TweenProperty(z, "modulate:a", 0f, 0.5);
            tw.TweenInterval(2.7 - i * 0.9 + 0.01);
        }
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
