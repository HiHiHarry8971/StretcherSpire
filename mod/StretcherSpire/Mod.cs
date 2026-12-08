using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace StretcherSpire;

/// <summary>
/// Spike (M0.5): turn a standard single-player run into a "fake multiplayer" run with the human (老大) plus
/// <see cref="DummyCount"/> extra players, using the game's own single-player net service. The extra players do not
/// act yet; this build only checks that the run starts, the first fight can be finished, and the run saves and loads.
/// </summary>
[ModInitializer(nameof(Init))]
public static class StretcherSpireMod
{
    /// <summary>Teammates added to a new standard run (switches.txt teammates_count: 1 = 前担 only, 2 = 前担 and 后担).</summary>
    public static int DummyCount => Switches.TeammateCount;

    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SlayTheSpire2", "StretcherSpire", "spike.log");

    public static void Init()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            Note("---- loaded (spike 0.0.13) ----");
            Switches.Load(Path.GetDirectoryName(LogPath)!);
            Banter.Load();
            // Patch class by class, so one failing patch does not stop the others.
            var harmony = new Harmony("StretcherSpire");
            foreach (Type t in typeof(StretcherSpireMod).Assembly.GetTypes())
            {
                if (t.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try { harmony.CreateClassProcessor(t).Patch(); }
                catch (Exception e) { Note($"patch {t.Name} FAILED: {e.GetType().Name}: {e.Message}"); }
            }
            Note("patches applied: " + string.Join(", ", Harmony.GetAllPatchedMethods()
                .Where(m => Harmony.GetPatchInfo(m)?.Owners.Contains("StretcherSpire") == true)
                .Select(m => m.DeclaringType?.Name + "." + m.Name)));
            Subscribe();
            VisualArt.StretcherVisuals.Init();
            OnnxProbe.Run();
        }
        catch (Exception e)
        {
            Note("init failed: " + e);
        }
    }

    internal static void Note(string msg)
    {
        string line = $"{DateTime.Now:HH:mm:ss.fff} {msg}";
        try { File.AppendAllText(LogPath, line + Environment.NewLine); } catch { /* logging must never break the game */ }
        try { MegaCrit.Sts2.Core.Logging.Log.Info("[StretcherSpire] " + msg); } catch { }
    }

    private static void Subscribe()
    {
        RunManager.Instance.RunStarted += rs => Safe("RunStarted", () => Note("run started: " + Describe(rs.Players) + $", fakeMP={RunManager.Instance.IsSingleplayerOrFakeMultiplayer}"));
        RunManager.Instance.RoomEntered += () => Safe("RoomEntered", () =>
        {
            TeammateEvents.OnRoomEntered();
            RunState? rs = RunManager.Instance.DebugOnlyGetState();
            Note("room entered; players: " + (rs == null ? "<no run>" : Describe(rs.Players)));
        });
        CombatManager.Instance.CombatSetUp += cs => Safe("CombatSetUp", () =>
        {
            TeammateEvents.PopSelectors();
            DeadBossTurnPass.OnCombatOver();
            Note($"combat set up: {Describe(cs.Players)}; enemies: " + string.Join(", ", cs.Enemies.Select(e => $"{e.Name} {e.CurrentHp}/{e.MaxHp}")));
        });
        CombatManager.Instance.TurnStarted += cs => Safe("TurnStarted", () =>
        {
            Note($"turn started: round {cs.RoundNumber}, side {cs.CurrentSide}; {Describe(cs.Players)}");
            DeadBossTurnPass.OnTurnStarted(cs);
            Banter.OnTurnStarted(cs);
        });
        CombatManager.Instance.AboutToSwitchToEnemyTurn += _ => Safe("AboutToSwitchToEnemyTurn", DeadBossTurnPass.OnTurnOver);
        CombatManager.Instance.TurnEnded += _ => Safe("TurnEnded", DeadBossTurnPass.OnTurnOver);
        CombatManager.Instance.CombatWon += _ => Safe("CombatWon", () => Note("combat WON"));
        CombatManager.Instance.CombatEnded += _ => Safe("CombatEnded", () =>
        {
            DeadBossTurnPass.OnCombatOver();
            Note("combat ended");
        });
    }

    private static void Safe(string where, Action a)
    {
        try { a(); } catch (Exception e) { Note($"{where} handler failed: {e.GetType().Name}: {e.Message}"); }
    }

    internal static string Describe(IEnumerable<Player> players) =>
        string.Join(" | ", players.Select(p =>
            $"{p.Character.Id.Entry}#{p.NetId}{(p.NetId == LocalContext.NetId ? "(local)" : "")} {p.Creature.CurrentHp}/{p.Creature.MaxHp}"));
}

/// <summary>
/// Marks the window in which the game builds the RunState for a new single-player run.
/// Checked against the v0.114.0 code: every new-run screen calls NGame.StartNewSingleplayerRun only when the lobby's
/// net service is single-player, and passes its own mode: character select = Standard (isCustomGame false, also with a
/// typed seed), custom run = isCustomGame true, daily = Daily (+ dailyTime; the only mode that uploads to leaderboards),
/// Dread and Blitz = their modes. Real multiplayer lobbies go through StartNewMultiplayerRun, which this window never
/// covers; loading a saved run does not call RunState.CreateForNewRun at all.
/// </summary>
[HarmonyPatch(typeof(NGame), nameof(NGame.StartNewSingleplayerRun))]
internal static class SingleplayerStartWindow
{
    [ThreadStatic] internal static bool Active;
    [ThreadStatic] internal static GameMode Mode;
    [ThreadStatic] internal static bool Custom;
    [ThreadStatic] internal static bool Daily;

    private static void Prefix(GameMode gameMode, bool isCustomGame, DateTimeOffset? dailyTime)
    {
        Active = true;
        Mode = gameMode;
        Custom = isCustomGame;
        Daily = dailyTime.HasValue;
    }

    // The async method runs synchronously up to its first await, and RunState.CreateForNewRun is called before it.
    private static void Postfix() => Active = false;
}

/// <summary>Adds the dummy teammates to the player list of a new standard single-player run.</summary>
[HarmonyPatch(typeof(RunState), nameof(RunState.CreateForNewRun))]
internal static class AddTeammates
{
    private static void Prefix(ref IReadOnlyList<Player> players)
    {
        if (!SingleplayerStartWindow.Active)
        {
            // Multiplayer lobbies (StartNewMultiplayerRun) and debug bootstraps build runs outside the window.
            StretcherSpireMod.Note($"skip: run created outside a single-player start ({players.Count} players), no teammates");
            return;
        }
        if (SingleplayerStartWindow.Mode != GameMode.Standard || SingleplayerStartWindow.Custom || SingleplayerStartWindow.Daily)
        {
            StretcherSpireMod.Note($"skip: mode {SingleplayerStartWindow.Mode}, custom={SingleplayerStartWindow.Custom}, daily={SingleplayerStartWindow.Daily} (only standard runs get teammates)");
            return;
        }
        if (players.Count != 1)
        {
            StretcherSpireMod.Note($"skip: single-player start with {players.Count} players, no teammates");
            return;
        }
        if (!Switches.Teammates)
        {
            StretcherSpireMod.Note("skip: switch teammates=off, single-player run");
            return;
        }
        try
        {
            Player boss = players[0];
            UnlockStateLike unlocks = new(SaveManager.Instance.GenerateUnlockStateFromProgress());
            // Teammates' characters (Ai/TeammatePolicy.cs): forced by teammate_chars in switches.txt, else the characters
            // whose network is installed, strongest first, 老大's own character last; distinct while there are enough.
            // Ironclad when nothing else is available; a character without a network plays by the simple rules.
            List<CharacterModel> pool = TeammateCharacters(boss, unlocks.Has);
            var list = new List<Player> { boss };
            for (int i = 0; i < StretcherSpireMod.DummyCount && i < pool.Count; i++)
                list.Add(Player.CreateForNewRun(pool[i], unlocks.State, boss.NetId + 1 + (ulong)i));
            players = list;
            Banter.PendingPartyStart = true;
            StretcherSpireMod.Note("teammates added: " + StretcherSpireMod.Describe(list));
        }
        catch (Exception e)
        {
            StretcherSpireMod.Note("adding teammates failed, run continues single-player: " + e);
        }
    }

    /// <summary>The characters of the teammates to add, in seat order (前担 first). Never throws for a missing model.</summary>
    internal static List<CharacterModel> TeammateCharacters(Player boss, Func<CharacterModel, bool> unlocked)
    {
        CharacterModel? Find(string id) => ModelDb.AllCharacters.FirstOrDefault(c => c.Id.Entry.Equals(id, StringComparison.OrdinalIgnoreCase));
        int n = StretcherSpireMod.DummyCount;
        var pool = new List<CharacterModel>();
        if (Switches.TeammateChars.Count > 0)
        {
            foreach (string id in Switches.TeammateChars)
                if (Find(id) is { } c) pool.Add(c);
                else StretcherSpireMod.Note($"teammate_chars: no character {id}, ignored");
            // fewer names than teammates: repeat the list (one name = every teammate plays it)
            for (int i = 0; pool.Count > 0 && pool.Count < n; i++) pool.Add(pool[i]);
            if (pool.Count > 0) { StretcherSpireMod.Note("teammate characters: " + string.Join(", ", pool.Take(n).Select(c => c.Id.Entry)) + " (teammate_chars)"); return pool.Take(n).ToList(); }
        }
        // auto: unlocked characters only (a forced list may name any); how the game treats a locked character's dummy
        // player is untested
        var installed = Ai.TeammatePolicy.Installed().Select(s => Find(s.Character)).OfType<CharacterModel>().ToList();
        var ranked = installed.Where(unlocked).ToList();
        if (ranked.Count < installed.Count)
            StretcherSpireMod.Note("teammate characters: not unlocked yet, skipped: " + string.Join(", ", installed.Except(ranked).Select(c => c.Id.Entry)));
        pool.AddRange(ranked.Where(c => c.Id != boss.Character.Id));
        pool.AddRange(ranked.Where(c => c.Id == boss.Character.Id));
        if (pool.Count == 0 && Find("IRONCLAD") is { } iron) pool.Add(iron);     // always unlocked
        if (pool.Count == 0) pool.AddRange(ModelDb.AllCharacters.Where(c => c.Id != boss.Character.Id));
        for (int i = 0; pool.Count > 0 && pool.Count < n; i++) pool.Add(pool[i]);
        StretcherSpireMod.Note("teammate characters: " + string.Join(", ", pool.Take(n).Select(c => c.Id.Entry))
            + $" (by network strength, 老大 plays {boss.Character.Id.Entry})");
        return pool.Take(n).ToList();
    }

    private readonly struct UnlockStateLike
    {
        public readonly MegaCrit.Sts2.Core.Unlocks.UnlockState State;
        public UnlockStateLike(MegaCrit.Sts2.Core.Unlocks.UnlockState s) => State = s;
        public bool Has(CharacterModel c) => State.Characters.Contains(c);
    }
}
