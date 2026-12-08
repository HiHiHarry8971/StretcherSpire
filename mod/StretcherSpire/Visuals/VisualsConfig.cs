using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;

namespace StretcherSpire.VisualArt;

/// <summary>
/// Tunables for the stretcher art, read from <c>visuals.txt</c> next to the DLL: one <c>name = value</c> per line, <c>#</c>
/// starts a comment. Re-read whenever the file changes (checked at combat set-up and every turn start), so the user can
/// tune while the game runs. Unknown names and bad values are logged and ignored; a missing file means the defaults.
/// </summary>
internal static class VisualsConfig
{
    // Feature switches.
    internal static bool Formation = true;      // 老大 on a stretcher between 前担 and 后担
    internal static bool Fallen = true;         // a dead player lies on a stretcher
    internal static bool BossLie = true;        // in formation, 老大's body is turned to lie on the stretcher
    internal static bool BearersFullColor = true; // undo the game's back-row dimming for the bearers
    internal static bool FrontPoleOverBody = true; // the near pole is drawn in front of the body

    // Formation layout (pixels in the ally container; + x is toward the enemies, + y is down).
    internal static float BearerDistance = 0f;  // 0 = auto from the creatures' sizes
    internal static float BearerGap = 0f;       // added to the auto distance
    internal static float FormationOffsetX = 0f;
    internal static float FormationOffsetY = 0f;
    internal static float LeftMargin = 40f;     // keep 后担 at least this far from the screen's left edge, or skip the formation

    // 老大 lying on the carried stretcher.
    internal static float BossRotation = -90f;  // degrees, + is clockwise
    internal static float BossOffsetX = 0f;
    internal static float BossOffsetY = 0f;
    internal static float BossLift = 40f;       // body centre above the stretcher
    internal static float CarryHeight = 110f;   // carried stretcher above the feet line

    // A fallen player.
    internal static float FallenRotation = 0f;
    internal static float FallenOffsetX = 0f;
    internal static float FallenOffsetY = 0f;
    internal static float FallenLift = 0f;
    internal static float GroundHeight = 16f;   // stretcher on the ground: its height above the feet line
    internal static float FallenDelay = 0.4f;   // seconds after the death animation before the stretcher appears

    // Stretcher shape (pixels in the creature's own space).
    internal static float ClothLength = 0f;     // 0 = auto from the body's size
    internal static float ClothDepth = 26f;     // the two poles' vertical spread (fake perspective)
    internal static float PoleWidth = 8f;
    internal static float PoleExtra = 34f;      // handles beyond the cloth (ground) / beyond the bearers' centres (carried)
    internal static float StretcherOffsetX = 0f;
    internal static float StretcherOffsetY = 0f;
    internal static float StretcherScale = 1f;
    internal static float ShadowHeight = 16f;

    internal static Color PoleColor = new(0.42f, 0.29f, 0.17f);
    internal static Color PoleEndColor = new(0.30f, 0.20f, 0.12f);
    internal static Color ClothColor = new(0.55f, 0.50f, 0.40f);
    internal static Color ClothEdgeColor = new(0.32f, 0.28f, 0.22f);
    internal static Color ShadowColor = new(0f, 0f, 0f, 0.35f);

    // Rest site (营火), layout C of docs/campfire-storyboard.md. Positions are screen pixels (1920 x 1080).
    internal static bool Campfire = true;
    internal static bool CampfireDrool = true;
    internal static bool CampfireZzz = true;
    internal static bool CampfireBucket = true;
    internal static bool CampfireShadows = true;
    internal static bool CampfireGlow = true;
    internal static float CampfireDarken = 0.6f;      // how dark the edges of the background get, 0 = off
    internal static float CampfireFireX = 0f;         // the fire's x, 0 = the middle of the four seats
    internal static float CampfireFireY = 850f;       // the fire's base
    internal static float CampfireScale = 0.9f;         // stretcher, quilt, pillow, bucket
    internal static float CampfireOffsetX = 0f;       // stretcher (ground under its middle) relative to the fire
    internal static float CampfireOffsetY = -160f;
    internal static float CampfireBodyScale = 0.75f;  // 老大's body on screen
    internal static float CampfireBodyX = -20f;       // body origin relative to the stretcher's canvas, stretcher units
    internal static float CampfireBodyY = 10f;
    internal static float CampfireBodyRotation = 0f;
    internal static bool CampfireBodyFlip = false;
    internal static float CampfireHeadX = -235f;      // where Zzz and drool start, stretcher units
    internal static float CampfireHeadY = -18f;
    internal static float CampfireBlanketX = 20f;
    internal static float CampfireBlanketY = 0f;
    internal static float CampfireBossUiX = 40f;      // 老大's hitbox / thought bubble relative to the head
    internal static float CampfireBossUiY = 60f;
    internal static float CampfireMateScale = 1.6f;   // the two 小弟, times their seat size
    internal static float CampfireMateDx = 430f;      // their distance left/right of the fire
    internal static float CampfireMateY = 1010f;      // their feet line
    internal static bool CampfireMateFlip = false;    // on: they face away from the fire (if the game's facing is the other way round)
    internal static float CampfireShadowAlpha = 0.55f;
    internal static float CampfireGlowRadius = 260f;
    internal static Color CampfireTint = new(1f, 0.94f, 0.86f);
    internal static Color CampfireMateTint = new(0.88f, 0.77f, 0.66f); // a bit darker, so they sit in the night instead of on it
    internal static Color CampfireOutTint = new(0.55f, 0.6f, 0.75f);
    internal static Color CampfireGlowColor = new(1f, 0.6f, 0.25f, 0.35f);
    internal static Color DroolColor = new(0.70f, 0.86f, 0.93f, 0.9f);
    internal static Color ZzzColor = new(0.92f, 0.88f, 0.80f);

    private static readonly Dictionary<string, Action<string>> Setters = new(StringComparer.OrdinalIgnoreCase)
    {
        ["formation"] = v => Formation = Bool(v),
        ["fallen_stretcher"] = v => Fallen = Bool(v),
        ["boss_lie"] = v => BossLie = Bool(v),
        ["bearers_full_color"] = v => BearersFullColor = Bool(v),
        ["front_pole_over_body"] = v => FrontPoleOverBody = Bool(v),
        ["bearer_distance"] = v => BearerDistance = F(v),
        ["bearer_gap"] = v => BearerGap = F(v),
        ["formation_offset_x"] = v => FormationOffsetX = F(v),
        ["formation_offset_y"] = v => FormationOffsetY = F(v),
        ["left_margin"] = v => LeftMargin = F(v),
        ["boss_rotation"] = v => BossRotation = F(v),
        ["boss_offset_x"] = v => BossOffsetX = F(v),
        ["boss_offset_y"] = v => BossOffsetY = F(v),
        ["boss_lift"] = v => BossLift = F(v),
        ["carry_height"] = v => CarryHeight = F(v),
        ["fallen_rotation"] = v => FallenRotation = F(v),
        ["fallen_offset_x"] = v => FallenOffsetX = F(v),
        ["fallen_offset_y"] = v => FallenOffsetY = F(v),
        ["fallen_lift"] = v => FallenLift = F(v),
        ["ground_height"] = v => GroundHeight = F(v),
        ["fallen_delay"] = v => FallenDelay = F(v),
        ["cloth_length"] = v => ClothLength = F(v),
        ["cloth_depth"] = v => ClothDepth = F(v),
        ["pole_width"] = v => PoleWidth = F(v),
        ["pole_extra"] = v => PoleExtra = F(v),
        ["stretcher_offset_x"] = v => StretcherOffsetX = F(v),
        ["stretcher_offset_y"] = v => StretcherOffsetY = F(v),
        ["stretcher_scale"] = v => StretcherScale = F(v),
        ["shadow_height"] = v => ShadowHeight = F(v),
        ["pole_color"] = v => PoleColor = Col(v),
        ["pole_end_color"] = v => PoleEndColor = Col(v),
        ["cloth_color"] = v => ClothColor = Col(v),
        ["cloth_edge_color"] = v => ClothEdgeColor = Col(v),
        ["shadow_color"] = v => ShadowColor = Col(v),
        ["campfire"] = v => Campfire = Bool(v),
        ["campfire_drool"] = v => CampfireDrool = Bool(v),
        ["campfire_zzz"] = v => CampfireZzz = Bool(v),
        ["campfire_bucket"] = v => CampfireBucket = Bool(v),
        ["campfire_shadows"] = v => CampfireShadows = Bool(v),
        ["campfire_glow"] = v => CampfireGlow = Bool(v),
        ["campfire_darken"] = v => CampfireDarken = F(v),
        ["campfire_fire_x"] = v => CampfireFireX = F(v),
        ["campfire_fire_y"] = v => CampfireFireY = F(v),
        ["campfire_scale"] = v => CampfireScale = F(v),
        ["campfire_offset_x"] = v => CampfireOffsetX = F(v),
        ["campfire_offset_y"] = v => CampfireOffsetY = F(v),
        ["campfire_body_scale"] = v => CampfireBodyScale = F(v),
        ["campfire_body_x"] = v => CampfireBodyX = F(v),
        ["campfire_body_y"] = v => CampfireBodyY = F(v),
        ["campfire_body_rotation"] = v => CampfireBodyRotation = F(v),
        ["campfire_body_flip"] = v => CampfireBodyFlip = Bool(v),
        ["campfire_head_x"] = v => CampfireHeadX = F(v),
        ["campfire_head_y"] = v => CampfireHeadY = F(v),
        ["campfire_blanket_x"] = v => CampfireBlanketX = F(v),
        ["campfire_blanket_y"] = v => CampfireBlanketY = F(v),
        ["campfire_boss_ui_x"] = v => CampfireBossUiX = F(v),
        ["campfire_boss_ui_y"] = v => CampfireBossUiY = F(v),
        ["campfire_mate_scale"] = v => CampfireMateScale = F(v),
        ["campfire_mate_dx"] = v => CampfireMateDx = F(v),
        ["campfire_mate_y"] = v => CampfireMateY = F(v),
        ["campfire_mate_flip"] = v => CampfireMateFlip = Bool(v),
        ["campfire_shadow_alpha"] = v => CampfireShadowAlpha = F(v),
        ["campfire_glow_radius"] = v => CampfireGlowRadius = F(v),
        ["campfire_tint"] = v => CampfireTint = Col(v),
        ["campfire_mate_tint"] = v => CampfireMateTint = Col(v),
        ["campfire_out_tint"] = v => CampfireOutTint = Col(v),
        ["campfire_glow_color"] = v => CampfireGlowColor = Col(v),
        ["drool_color"] = v => DroolColor = Col(v),
        ["zzz_color"] = v => ZzzColor = Col(v),
    };

    private static DateTime _stamp = DateTime.MinValue;
    private static bool _loadedOnce;

    private static string FilePath => Path.Combine(ModDependencies.ModDir, "visuals.txt");

    /// <summary>Re-reads the file if it changed since the last read; true if anything was (re)loaded.</summary>
    internal static bool Refresh()
    {
        try
        {
            string path = FilePath;
            DateTime stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            if (_loadedOnce && stamp == _stamp)
                return false;
            _stamp = stamp;
            _loadedOnce = true;
            RestoreDefaults();
            if (stamp == DateTime.MinValue)
            {
                StretcherSpireMod.Note("visuals: no visuals.txt, defaults used");
                return true;
            }
            var bad = new List<string>();
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = StripComment(raw);
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string name = line[..eq].Trim(), value = line[(eq + 1)..].Trim();
                if (!Setters.TryGetValue(name, out var set)) { bad.Add(name); continue; }
                try { set(value); } catch { bad.Add($"{name}={value}"); }
            }
            StretcherSpireMod.Note($"visuals: loaded visuals.txt (formation={On(Formation)}, fallen_stretcher={On(Fallen)}, boss_lie={On(BossLie)}, campfire={On(Campfire)})"
                + (bad.Count > 0 ? "; ignored: " + string.Join(", ", bad) : ""));
            return true;
        }
        catch (Exception e)
        {
            StretcherSpireMod.Note("visuals: reading visuals.txt failed, keeping previous values: " + e.Message);
            return false;
        }
    }

    /// <summary>
    /// Cuts a <c>#</c> comment: a <c>#</c> at the start of the line or after whitespace starts a comment, except the one
    /// that begins a value (colours like <c>pole_color = #6b4a2b</c>).
    /// </summary>
    internal static string StripComment(string line)
    {
        int eq = line.IndexOf('=');
        int valueStart = -1;
        if (eq >= 0)
        {
            valueStart = eq + 1;
            while (valueStart < line.Length && char.IsWhiteSpace(line[valueStart])) valueStart++;
        }
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] != '#' || i == valueStart) continue;
            if (i == 0 || char.IsWhiteSpace(line[i - 1]) || eq < 0 || i < eq)
                return line[..i];
        }
        return line;
    }

    private static Dictionary<System.Reflection.FieldInfo, object?>? _defaults;

    // A line removed from the file goes back to its default instead of keeping the last value read.
    private static void RestoreDefaults()
    {
        var fields = typeof(VisualsConfig).GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .Where(f => !f.Name.StartsWith("_") && !f.IsInitOnly && !f.IsLiteral && (f.FieldType == typeof(bool) || f.FieldType == typeof(float) || f.FieldType == typeof(Color)));
        if (_defaults == null)
        {
            _defaults = fields.ToDictionary(f => f, f => f.GetValue(null));
            return;
        }
        foreach (var (f, v) in _defaults)
            f.SetValue(null, v);
    }

    private static string On(bool b) => b ? "on" : "off";

    private static bool Bool(string v) => v.ToLowerInvariant() switch
    {
        "on" or "true" or "yes" or "1" => true,
        "off" or "false" or "no" or "0" => false,
        _ => throw new FormatException(),
    };

    private static float F(string v) => float.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture);

    // "#rrggbb" or "#rrggbbaa"
    private static Color Col(string v)
    {
        string s = v.TrimStart('#');
        if (s.Length != 6 && s.Length != 8) throw new FormatException();
        float C(int i) => Convert.ToInt32(s.Substring(i, 2), 16) / 255f;
        return new Color(C(0), C(2), C(4), s.Length == 8 ? C(6) : 1f);
    }
}
