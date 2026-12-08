using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Saves;

namespace StretcherSpire;

/// <summary>
/// The teammates' characters: random by default, and on the single-player character select screen two small portraits
/// (前担, 后担) that cycle through the candidates on click (left: next, right: previous). The picks made there are used
/// by <see cref="AddTeammates"/> when the run starts. Every UI step is guarded: a failure only logs and the run falls
/// back to a random roll.
/// </summary>
internal static class TeammatePicker
{
    /// <summary>Picks from the character select screen (character ids, seat order), or null for a random roll.</summary>
    private static string[]? _picks;
    /// <summary>Which seats the player changed by hand (those are kept when 老大 switches character).</summary>
    private static readonly bool[] _touched = new bool[StretcherSpireMod.DummyCount];
    private static readonly Random _rng = new();

    internal static CharacterModel? Find(string id) =>
        ModelDb.AllCharacters.FirstOrDefault(c => c.Id.Entry.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Unlocked characters with an installed network; Ironclad (always unlocked) when there are none.</summary>
    internal static List<CharacterModel> Candidates(Func<CharacterModel, bool> unlocked)
    {
        var installed = Ai.TeammatePolicy.Installed().Select(s => Find(s.Character)).OfType<CharacterModel>().ToList();
        var list = installed.Where(unlocked).ToList();
        if (list.Count == 0 && Find("IRONCLAD") is { } iron) list.Add(iron);
        if (list.Count == 0) list.AddRange(ModelDb.AllCharacters.Take(1));
        return list;
    }

    /// <summary>Random teammates: distinct, not 老大's character while there are enough, repeats only when needed.</summary>
    internal static List<CharacterModel> Roll(List<CharacterModel> candidates, string? bossId, Random rng)
    {
        var others = candidates.Where(c => c.Id.Entry != bossId).OrderBy(_ => rng.Next()).ToList();
        var order = others.Concat(candidates.Where(c => c.Id.Entry == bossId)).ToList();
        var result = new List<CharacterModel>();
        for (int i = 0; order.Count > 0 && result.Count < StretcherSpireMod.DummyCount; i++)
            result.Add(order[i % order.Count]);
        return result;
    }

    /// <summary>
    /// The screen's picks if every one is still a candidate; null otherwise. Clears them (one run per pick). A seat the
    /// player did not click that clashes with 老大's final character (e.g. 老大 chose Random) is re-rolled.
    /// </summary>
    internal static List<CharacterModel>? TakePicks(List<CharacterModel> candidates, string bossId)
    {
        string[]? picks = _picks;
        _picks = null;
        if (picks == null || picks.Length != StretcherSpireMod.DummyCount) return null;
        var chosen = picks.Select(id => candidates.FirstOrDefault(c => c.Id.Entry == id)).ToList();
        if (chosen.Any(c => c == null)) { StretcherSpireMod.Note("teammate picker: picks no longer valid, rolling"); return null; }
        for (int i = 0; i < chosen.Count; i++)
        {
            if (_touched[i] || chosen[i]!.Id.Entry != bossId) continue;
            var free = candidates.Where(c => c.Id.Entry != bossId && !chosen.Contains(c)).ToList();
            if (free.Count == 0) free = candidates.Where(c => c.Id.Entry != bossId).ToList();
            if (free.Count > 0) chosen[i] = free[_rng.Next(free.Count)];
        }
        return chosen!;
    }

    // ---- UI ----

    private const string RootName = "StretcherTeammatePicker";
    private static readonly string[] SeatLabels = { "前担", "后担" };

    private static List<CharacterModel> UiCandidates()
    {
        var state = SaveManager.Instance.GenerateUnlockStateFromProgress();
        return Candidates(c => state.Characters.Contains(c));
    }

    private static bool Wanted(NCharacterSelectScreen screen) =>
        Switches.Teammates && Switches.TeammateChars.Count == 0
        && screen.Lobby?.NetService?.Type == NetGameType.Singleplayer;

    /// <summary>Screen shown: reroll the random default and draw the portraits (hidden outside single-player).</summary>
    internal static void OnOpened(NCharacterSelectScreen screen)
    {
        _picks = null;
        Control? root = screen.GetNodeOrNull<Control>(RootName);
        if (!Wanted(screen)) { if (root != null) root.Visible = false; return; }
        root ??= Build(screen);
        root.Visible = true;
        Array.Clear(_touched);
        string? boss = BossId(screen);
        _picks = Roll(UiCandidates(), boss, _rng).Select(c => c.Id.Entry).ToArray();
        StretcherSpireMod.Note($"teammate picker: rolled {string.Join(", ", _picks)} (老大 on screen: {boss ?? "none"})");
        Refresh(root);
    }

    /// <summary>老大 changed character: reroll seats the player did not touch that now clash with it.</summary>
    internal static void OnBossChanged(NCharacterSelectScreen screen)
    {
        if (_picks == null || screen.GetNodeOrNull<Control>(RootName) is not { Visible: true } root) return;
        string? boss = BossId(screen);
        var candidates = UiCandidates();
        for (int i = 0; i < _picks.Length; i++)
        {
            if (_touched[i] || _picks[i] != boss) continue;
            var free = candidates.Where(c => c.Id.Entry != boss && !_picks.Contains(c.Id.Entry)).ToList();
            if (free.Count == 0) free = candidates.Where(c => c.Id.Entry != boss).ToList();
            if (free.Count > 0) _picks[i] = free[_rng.Next(free.Count)].Id.Entry;
        }
        Refresh(root);
    }

    private static string? BossId(NCharacterSelectScreen screen)
    {
        var button = Traverse.Create(screen).Field<NCharacterSelectButton?>("_selectedButton").Value;
        return button == null || button.IsRandom ? null : button.Character?.Id.Entry;
    }

    private static void Cycle(Control root, int seat, int step)
    {
        if (_picks == null) return;
        var candidates = UiCandidates();
        if (candidates.Count == 0) return;
        int at = candidates.FindIndex(c => c.Id.Entry == _picks[seat]);
        int next = ((at < 0 ? 0 : at + step) % candidates.Count + candidates.Count) % candidates.Count;
        _picks[seat] = candidates[next].Id.Entry;
        _touched[seat] = true;
        StretcherSpireMod.Note($"teammate picker: {SeatLabels[seat]} -> {_picks[seat]}");
        Refresh(root);
    }

    private static Control Build(NCharacterSelectScreen screen)
    {
        var root = new HBoxContainer { Name = RootName, MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddThemeConstantOverride("separation", 18);
        // Top right, clear of the info panel (left) and the character buttons (bottom).
        root.AnchorLeft = root.AnchorRight = 1f;
        root.AnchorTop = root.AnchorBottom = 0f;
        root.OffsetLeft = -330; root.OffsetRight = -40; root.OffsetTop = 110; root.OffsetBottom = 290;
        root.GrowHorizontal = Control.GrowDirection.Begin;
        Font? font = null;
        try { font = screen.GetNodeOrNull<Label>("InfoPanel/VBoxContainer/HpGoldSpacer/HpGold/Hp/Label")?.GetThemeFont("font"); }
        catch (Exception e) { StretcherSpireMod.Note("teammate picker: no game font: " + e.Message); }
        for (int seat = 0; seat < SeatLabels.Length; seat++)
        {
            var box = new VBoxContainer { Name = $"Seat{seat}", MouseFilter = Control.MouseFilterEnum.Ignore };
            box.AddThemeConstantOverride("separation", 2);
            var icon = new TextureRect
            {
                Name = "Icon",
                CustomMinimumSize = new Vector2(120, 120),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = Control.MouseFilterEnum.Stop,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            };
            int s = seat;
            icon.Connect(Control.SignalName.GuiInput, Callable.From<InputEvent>(ev =>
            {
                try
                {
                    if (ev is InputEventMouseButton { Pressed: true } mb && mb.ButtonIndex is MouseButton.Left or MouseButton.Right)
                    {
                        Cycle(root, s, mb.ButtonIndex == MouseButton.Left ? 1 : -1);
                        icon.AcceptEvent();
                    }
                }
                catch (Exception e) { StretcherSpireMod.Note("teammate picker: click failed: " + e.Message); }
            }));
            icon.Connect(Control.SignalName.MouseEntered, Callable.From(() => icon.Modulate = new Color(1.2f, 1.2f, 1.2f)));
            icon.Connect(Control.SignalName.MouseExited, Callable.From(() => icon.Modulate = Colors.White));
            var label = new Label { Name = "Label", HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
            if (font != null) label.AddThemeFontOverride("font", font);
            label.AddThemeFontSizeOverride("font_size", 22);
            label.AddThemeColorOverride("font_outline_color", Colors.Black);
            label.AddThemeConstantOverride("outline_size", 6);
            box.AddChild(icon);
            box.AddChild(label);
            root.AddChild(box);
        }
        screen.AddChild(root);
        return root;
    }

    private static void Refresh(Control root)
    {
        if (_picks == null) return;
        for (int seat = 0; seat < _picks.Length; seat++)
        {
            var c = Find(_picks[seat]);
            if (root.GetNodeOrNull<TextureRect>($"Seat{seat}/Icon") is { } icon && c != null) icon.Texture = c.CharacterSelectIcon;
            if (root.GetNodeOrNull<Label>($"Seat{seat}/Label") is { } label)
            {
                string name = "";
                try { name = c?.Title.GetFormattedText() ?? ""; } catch { }
                label.Text = name == "" ? SeatLabels[seat] : $"{SeatLabels[seat]}\n{name}";
            }
        }
    }
}

[HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.OnSubmenuOpened))]
internal static class TeammatePickerOpenPatch
{
    private static void Postfix(NCharacterSelectScreen __instance)
    {
        try { TeammatePicker.OnOpened(__instance); }
        catch (Exception e) { StretcherSpireMod.Note("teammate picker: setup failed, teammates will be random: " + e); }
    }
}

[HarmonyPatch(typeof(NCharacterSelectScreen), nameof(NCharacterSelectScreen.SelectCharacter))]
internal static class TeammatePickerSelectPatch
{
    private static void Postfix(NCharacterSelectScreen __instance)
    {
        try { TeammatePicker.OnBossChanged(__instance); }
        catch (Exception e) { StretcherSpireMod.Note("teammate picker: update failed: " + e.Message); }
    }
}
