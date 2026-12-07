using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace Sts2Headless;

// AlphaDefect's encoder (linked by scripts/link_encoder.ps1) reads a few things from its headless engine. In the game
// these are stand-ins. Combat only needs RunSession.State. Out of combat, the caller (StretcherSpire.Ai.OocPolicy) sets
// the screen state of the acting teammate before encoding and clears it after: the card being chosen from
// (Selecting/SelectedIndices) and the rewards set (RewardsFlow.ActiveSet...). RestHealInfo and RunSessionMap.Travelable
// are upstream's own code (RunSession.cs). Header ints 12 (combats won) and 13 (steps) are not read by the network.

public sealed class RunSession
{
    public static RunState State => RunManager.Instance.DebugOnlyGetState()!;
    public bool CombatOnly => false;
    public bool IsVictory => false;
    public int Steps => 0;
    internal PendingCardChoice? Selecting { get; set; }
    internal IReadOnlyList<int> SelectedIndices { get; set; } = Array.Empty<int>();

    /// <summary>Upstream RunSession.RestHealInfo, unchanged.</summary>
    internal static (int actual, int nominal, int extra) RestHealInfo(Player p)
    {
        var cr = p.Creature;
        int nominal = (int)HealRestSiteOption.GetHealAmount(p);
        int actual = Math.Clamp(nominal, 0, Math.Max(0, cr.MaxHp - cr.CurrentHp));
        int extra = 0;
        foreach (var m in p.RunState.IterateHookListeners(null))
        {
            int n = m.ModifyExtraRestSiteHealText(p, Array.Empty<MegaCrit.Sts2.Core.Localization.LocString>()).Count;
            if (n > 0 && m.ModifyRestSiteHealAmount(cr, 100m) == 100m) extra += n;
        }
        return (actual, nominal, extra);
    }
}

public sealed class PendingRewards
{
    public RewardsSet Set => null!;
    public List<Reward> Available => new();
}

public static class RewardsFlow
{
    public static PendingRewards? Pending => null;
    public static RewardsSet? ActiveSet { get; set; }
    public static Reward? ActiveChoice { get; set; }
    public static IReadOnlySet<Reward>? ActiveAttempted { get; set; }

    /// <summary>Upstream RewardsFlow.Unclaimed, unchanged.</summary>
    public static IEnumerable<Reward> Unclaimed(RewardsSet set, IReadOnlySet<Reward>? attempted, Reward? except) =>
        set.Rewards.Where(r => !r.SuccessfullySelected && r != except && (attempted == null || !attempted.Contains(r)));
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
    /// <summary>Upstream RunSessionMap.Travelable (the rules of NMapScreen.RecalculateTravelability), unchanged.</summary>
    public static IEnumerable<MapPoint> Travelable(RunState s)
    {
        var map = s.Map;
        if (s.VisitedMapCoords.Count == 0) return new[] { map.StartingMapPoint };
        MapCoord last = s.VisitedMapCoords[^1];
        if (map.SecondBossMapPoint != null && last == map.BossMapPoint.coord) return new[] { map.SecondBossMapPoint };
        if (last.row == map.GetRowCount() - 1) return new[] { map.BossMapPoint };
        var point = map.GetPoint(last);
        return point == null ? new[] { map.StartingMapPoint } : MapTravel.GetTravelablePointsFrom(s, point);
    }
}
