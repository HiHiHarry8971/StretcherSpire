using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StretcherSpire;

/// <summary>
/// Feature switches for bisecting an in-game failure without rebuilding. Read once at load from
/// <c>%APPDATA%\SlayTheSpire2\StretcherSpire\switches.txt</c>: one <c>name = off</c> (or <c>on</c>) per line, <c>#</c> starts a
/// comment. A missing file or unknown name changes nothing; every switch is on by default. The effective values are logged.
/// </summary>
internal static class Switches
{
    /// <summary>Add the teammates to new standard runs at all (off: plain single-player, the mod does nothing else).</summary>
    internal static bool Teammates = true;
    /// <summary>How many teammates join a new standard run: 2 (前担 and 后担, default) or 1 (前担 only). Saved runs keep theirs.</summary>
    internal static int TeammateCount = 2;
    /// <summary>
    /// Force the teammates' characters for new runs: <c>teammate_chars = silent, defect</c> (character ids, comma separated,
    /// in seat order; one name for both). Empty (default, or <c>auto</c>): the strongest installed networks, not 老大's character.
    /// </summary>
    internal static List<string> TeammateChars = new();
    /// <summary>Teammates act in combat (off: they never play a card; 老大 fights alone beside them).</summary>
    internal static bool Combat = true;
    /// <summary>Combat by the teammates' character networks (off: the old simple rules).</summary>
    internal static bool CombatNet = true;
    /// <summary>The network may drink potions in combat (off: cards only).</summary>
    internal static bool CombatPotions = true;
    /// <summary>Teammates handle their reward sets: gold, card rewards, closing the set (off: their sets stay open, as in 0.0.6).</summary>
    internal static bool Rewards = true;
    /// <summary>Teammates use AlphaDefect's whole rewards screen: potions, relics, and which reward first (off: gold and card rewards only, 0.0.7).</summary>
    internal static bool OtherRewards = true;
    /// <summary>Teammates choose at the rest site (off: their sites close when 老大 leaves, as in 0.0.6).</summary>
    internal static bool RestSite = true;
    /// <summary>Teammates may smith at the rest site (off: Smith is never chosen; heal and the other options still are).</summary>
    internal static bool Smith = true;
    /// <summary>Teammates vote on treasure after 老大 with the network (off: the game's own random dummy votes, as in 0.0.6).</summary>
    internal static bool Treasure = true;
    /// <summary>Teammates choose in events: their own options in non-shared events, card selections in any event (off: skip, 0.0.8).</summary>
    internal static bool Events = true;
    /// <summary>Teammates shop with the network (off: they buy nothing, 0.0.8).</summary>
    internal static bool Shop = true;
    /// <summary>担架玩法: ask 老大 at combat start how to fight (off: no question, teammates act first as in 0.0.10).</summary>
    internal static bool Tactics = true;
    /// <summary>后担 may 手滑 on treasure: also vote for 老大's relic (off: never contests 老大, as in 0.0.10).</summary>
    internal static bool Slip = true;
    /// <summary>
    /// The remembered combat tactic: "remembered" (default: the "以后都这么打" answer if any, else ask), "ask" (forget the
    /// remembered answer and ask every combat), or force one: "first" (老大先请), "kill" (小弟开路，老大补刀), "drool" (本老大要流口水).
    /// </summary>
    internal static string Tactic = "remembered";
    /// <summary>How often teammates talk in speech bubbles: quiet (30%), normal (45%), chatty (60%) or off.</summary>
    internal static string Talk = "normal";

    private static readonly Dictionary<string, Action<bool>> Setters = new(StringComparer.OrdinalIgnoreCase)
    {
        ["teammates"] = v => Teammates = v,
        ["combat"] = v => Combat = v,
        ["combat_net"] = v => CombatNet = v,
        ["combat_potions"] = v => CombatPotions = v,
        ["rewards"] = v => Rewards = v,
        ["other_rewards"] = v => OtherRewards = v,
        ["rest_site"] = v => RestSite = v,
        ["smith"] = v => Smith = v,
        ["treasure"] = v => Treasure = v,
        ["events"] = v => Events = v,
        ["shop"] = v => Shop = v,
        ["tactics"] = v => Tactics = v,
        ["treasure_slip"] = v => Slip = v,
    };

    internal static void Load(string dir)
    {
        string path = Path.Combine(dir, "switches.txt");
        try
        {
            if (File.Exists(path))
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Split('#')[0].Trim();
                    if (line.Length == 0) continue;
                    string[] kv = line.Split('=', 2);
                    string name = kv[0].Trim(), val = kv.Length > 1 ? kv[1].Trim().ToLowerInvariant() : "";
                    if (name.Equals("talk", StringComparison.OrdinalIgnoreCase) && val is "quiet" or "normal" or "chatty" or "off")
                    {
                        Talk = val;
                        continue;
                    }
                    if (name.Equals("teammates_count", StringComparison.OrdinalIgnoreCase) && val is "1" or "2")
                    {
                        TeammateCount = val == "1" ? 1 : 2;
                        continue;
                    }
                    if (name.Equals("teammate_chars", StringComparison.OrdinalIgnoreCase))
                    {
                        TeammateChars = val is "" or "auto" ? new() : val.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .Select(x => x.ToUpperInvariant()).ToList();
                        continue;
                    }
                    if (name.Equals("tactic", StringComparison.OrdinalIgnoreCase) && val is "remembered" or "ask" or "first" or "kill" or "drool")
                    {
                        Tactic = val;
                        continue;
                    }
                    if (!Setters.TryGetValue(name, out var set) || (val != "on" && val != "off"))
                    {
                        StretcherSpireMod.Note($"switches: ignored line '{raw.Trim()}'");
                        continue;
                    }
                    set(val == "on");
                }
        }
        catch (Exception e) { StretcherSpireMod.Note("switches: reading failed, all on: " + e.Message); }
        StretcherSpireMod.Note("switches: " + string.Join(", ", new (string, bool)[]
        {
            ("teammates", Teammates), ("combat", Combat), ("combat_net", CombatNet), ("combat_potions", CombatPotions), ("rewards", Rewards),
            ("other_rewards", OtherRewards), ("rest_site", RestSite), ("smith", Smith), ("treasure", Treasure), ("events", Events), ("shop", Shop),
            ("tactics", Tactics), ("treasure_slip", Slip),
        }.Select(t => $"{t.Item1}={(t.Item2 ? "on" : "off")}")) + $", teammates_count={TeammateCount}, teammate_chars={(TeammateChars.Count == 0 ? "auto" : string.Join(",", TeammateChars))}, talk={Talk}, tactic={Tactic}" + (File.Exists(path) ? "" : " (no switches.txt)"));
    }
}
