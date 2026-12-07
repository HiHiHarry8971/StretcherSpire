using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Runs;

namespace Sts2Headless;

// Part of AlphaDefect's Observation (linked from upstream by scripts/link_encoder.ps1, which points every
// "Players[0]" of the encoder here). Set Actor to encode the game as one teammate sees it; leave it null for Players[0].
public sealed partial class Observation
{
    /// <summary>The player the next Encode is for; null means Players[0]. Not thread-safe, like the encoder itself.</summary>
    public static Player? Actor;

    public static Player ActorOf(RunState s) => Actor ?? s.Players[0];

    /// <summary>The acting player's own copy of the current event (each player has one; null Actor: the local player's).</summary>
    public static MegaCrit.Sts2.Core.Models.EventModel ActorEvent() => Actor == null
        ? RunManager.Instance.EventSynchronizer.GetLocalEvent()
        : RunManager.Instance.EventSynchronizer.GetEventForPlayer(Actor);
}
