using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace Sts2Headless;

// AlphaDefect's encoder (linked by scripts/link_encoder.ps1) reads a few things from its headless engine. In the game
// these are stand-ins. Combat only needs RunSession.State; the rest is out-of-combat screens (rewards, the crystal
// sphere, the map, the rest site), which teammates do not decide yet. When they do, fill these in from the game.
// Header ints 12 (combats won) and 13 (steps) are not read by the network.

public sealed class RunSession
{
    public static RunState State => RunManager.Instance.DebugOnlyGetState()!;
    public bool CombatOnly => false;
    public bool IsVictory => false;
    public int Steps => 0;
    internal PendingCardChoice? Selecting => null;
    internal IReadOnlyList<int> SelectedIndices => Array.Empty<int>();
    internal static (int actual, int nominal, int extra) RestHealInfo(Player p) => (0, 0, 0);
}

public sealed class PendingRewards
{
    public RewardsSet Set => null!;
    public List<Reward> Available => new();
}

public static class RewardsFlow
{
    public static PendingRewards? Pending => null;
    public static RewardsSet? ActiveSet => null;
    public static Reward? ActiveChoice => null;
    public static IReadOnlySet<Reward>? ActiveAttempted => null;
    public static IEnumerable<Reward> Unclaimed(RewardsSet set, IReadOnlySet<Reward>? attempted, Reward? except) => Array.Empty<Reward>();
}

public static class FakeScreens
{
    public static MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereMinigame? CrystalSphere => null;
}

public static class UiFlows
{
    public static int CombatsWon => 0;
}

public static class RunSessionMap
{
    public static IEnumerable<MapPoint> Travelable(RunState s) => Array.Empty<MapPoint>();
}
