using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// Which game the save is from: one blade for each game it can be, in its own picture. What decides
/// is written large: how many of the player's Pokémon were met there.
/// </summary>
internal sealed partial class GameCard
{
    private int _choice, _choiceFrom = -1;
    private (string Id, SaveIdentityGuess? Guess, IReadOnlyList<SaveGameChoice> List) _choices = ("", null, []);

    /// <summary>The games this save's bytes can be of.</summary>
    private IReadOnlyList<SaveGameChoice> Choices()
    {
        var guess = _model.GuessOf(_save);
        if (_choices.Id != _save.DocumentId || _choices.Guess != guess)
            _choices = (_save.DocumentId, guess, guess is null ? [] : SaveIdentityRules.ChoicesFor(guess.Family, guess.Label));
        return _choices.List;
    }

    /// <summary>The game it is taken for now; none while nobody could tell.</summary>
    private int ChoiceNow()
    {
        var (choices, said) = (Choices().ToList(), _save.Identity?.GameChoiceId);
        return choices.FindIndex(choice => said is not null ? choice.Id == said : choice.Label == _choices.Guess?.Label);
    }

    private void OpenWhich()
    {
        var choices = Choices();
        var likely = _reading?.Witnesses.MaxBy(witness => witness.Count) is { Count: > 0 } most ? choices.ToList().FindIndex(choice => choice.Id == most.ChoiceId) : -1;
        (_choice, _choiceFrom) = (Math.Max(0, ChoiceNow() is >= 0 and var now ? now : likely), -1);
        Go(GameCardFace.WhichGame);
    }

    /// <summary>What the player's Pokémon say of a choice: where they say something of its twin, none is an answer too.</summary>
    private EditionWitness? WitnessOf(SaveGameChoice choice) => _reading?.Witnesses.FirstOrDefault(witness => witness.ChoiceId == choice.Id)
        ?? (_reading?.Witnesses.Count > 0 && !choice.IsHack ? new EditionWitness(choice.Id, 0, []) : null);

    /// <summary>A hack read on another's layout: PKForge can show it and never writes it.</summary>
    private static bool IsClosed(SaveGameChoice choice) => SaveAccess.HasNoEditor(new SaveIdentity("", GameChoiceId: choice.Id));

    // ── Painting ───────────────────────────────────────────────────────────

    private void PaintWhich(ChipArt a, float spread, float rise)
    {
        if (spread >= 1 && rise >= 1 && !Playing("blade")) Keep(a, "wide", (_news, Face, _choice), art => DrawWhich(art, 1, 1, 1));
        else DrawWhich(a, spread, rise, DialShapes.Settle(At("blade")));
    }

    private void DrawWhich(ChipArt a, float spread, float rise, float turned)
    {
        var choices = Choices();
        if (choices.Count == 0) { PaintPicture(a, _save, a.Page.Width); return; }
        var (width, inset) = choices.Count > 4 ? (a.Page.Width + 8, 26) : (a.Page.Width + 34, 0);
        var wide = (choices.Count switch { 2 => 380, 3 => 316, 4 => 290, _ => 230 }) + MathF.Min(60, Extra(a) * .3f);
        if (_choiceFrom < 0) turned = 1;
        var edges = Edges(choices.Count, _choice, _choiceFrom, turned, width - inset, wide);
        for (var i = 0; i < edges.Length; i++) edges[i] = i == 0 ? -60 : DialShapes.Between(Window + i * 2, i == choices.Count ? Beyond(a) : edges[i] + inset, spread);
        for (var i = 0; i < choices.Count; i++) if (i != _choice) WhichBlade(a, choices[i], i, edges[i], edges[i + 1], false, rise);
        WhichBlade(a, choices[_choice], _choice, edges[_choice], edges[_choice + 1], true, rise);
        Rims(a, edges[_choice], edges[_choice + 1]);
        if (rise <= .02f) return;
        var now = ChoiceNow();
        Ring(a, Enumerable.Range(0, choices.Count).Where(i => i == now || i == _choice)
            .Select(i => new Hoop(edges[i], edges[i + 1], i == _choice ? "Which game is it?" : "Now", i == _choice, ["Which?"], i == _choice ? null : () => OpenChoice(i))), (1 - rise) * -58);
    }

    private void WhichBlade(ChipArt a, SaveGameChoice choice, int index, float from, float to, bool on, float rise)
    {
        var shape = Dial.Arc(from, to, Roof(a), Foot(a) + 1);
        var low = a.Page.Spare;
        // The part of the blade that is on the screen, at a height.
        float Left(float y) => MathF.Max(0, from + Dial.E(y));
        float Right(float y) => MathF.Min(a.Page.Width, to + Dial.E(y));
        float Middle(float y) => (Left(y) + Right(y)) / 2;
        var based = choice.IsHack && choice.ArtLabel is null;
        // A hack is built on the first game of its family: the same picture from its other end, in the shade.
        var label = choice.ArtLabel ?? Choices().FirstOrDefault(other => other.ArtLabel is not null)?.ArtLabel;
        a.Inside(shape, () =>
        {
            a.Rect(-1, Roof(a), a.Page.Width + 1, Foot(a) + 1, T.Panel);
            if (CardPictures.Banner(CardGame.Of(label), a.Page.Width, Foot(a) + a.Page.Spare, Arrived, out var none) is { } banner)
            {
                var x = Middle(170) - banner.Width * (based ? .86f : banner.Focus) + (based ? -4 : 6);
                banner.Draw(a, Math.Clamp(x, Right(166) - banner.Width, MathF.Max(Right(166) - banner.Width, Left(Roof(a)))), -a.Page.Spare - (banner.Height - Foot(a) - a.Page.Spare) / 2);
            }
            else if (none) a.Beams(y => MathF.Max(from, -20) + Dial.E(y), Roof(a), Foot(a), Spread(MathF.Min(to, a.Page.Width + 60) - MathF.Max(from, -20)), ColoursOf(_save), .6f, 0, 1);
        });
        Shut(a, from, to, based ? on ? .5f : .62f : on ? 0 : .3f);
        var up = (1 - rise) * -90;
        var top = -a.Page.Spare / 2 + up;
        var room = Right(80) - Left(80);
        if (based)
        {
            if (ChipArt.IconImage("patch") is { } patch) a.Trace(patch, Middle(60) - 4, 56 + top, 32, T.Value);
            var closed = IsClosed(choice);
            Words(a, "A ROM hack", Middle(100), 99 + top, room - 16, on ? 24 : 20, T.Value);
            Words(a, closed ? "another one" : label is null ? "" : $"built on {Plain(label)}", Middle(118), 119 + top + (on ? 2 : 0), room - 16, 16, T.ColdInk);
        }
        else if (CardPictures.Logo(CardGame.Of(choice.ArtLabel), on ? 176 : Choices().Count > 4 ? 78 : 104, on ? 100 : 64, Arrived, out var plain) is { } logo) logo.Middle(a, Middle(on ? 70 : 62) + (on ? 4 : -2), (on ? 76 : 62) + top);
        else if (plain) Words(a, Plain(choice.Label), Middle(66), 66 + top, room - 16, on ? 32 : 20, SKColors.White);

        var drop = ChipArt.Round((1 - rise) * 96);
        if (drop >= 95) return;
        a.Inside(shape, () =>
        {
            a.Canvas.Save();
            a.Canvas.Translate(ChipArt.Round(Dial.E(280 + drop) - Dial.E(280)), drop);
            if (on) OpenFoot(); else ShutFoot();
            a.Canvas.Restore();
        });
        if (!on) Tap(shape, () => OpenChoice(index));

        void ShutFoot()
        {
            var y = 308 + low;
            if (WitnessOf(choice) is { } witness)
            {
                Panel(a, from, to, 284 + low, false);
                var count = witness.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var (size, words) = (28, "met here");
                var x = Middle(y) - (ChipArt.Measure(count, size) + 6 + ChipArt.Measure(words)) / 2;
                a.Say(count, x, y, Idle, size: size);
                a.Say(words, x + ChipArt.Measure(count, size) + 6, y + 1, Label);
            }
            else if (Foreword(choice) is { } said)
            {
                Panel(a, from, to, 284 + low, false);
                Words(a, said, Middle(y), y, Right(y) - Left(y) - 12, 12, Label);
            }
        }

        void OpenFoot()
        {
            var witness = WitnessOf(choice);
            var said = witness is null ? Foreword(choice) : null;
            var head = (witness is null && said is null ? 294 : 250) + low;
            Panel(a, from, to, head, true);
            var (left, right) = (MathF.Max(from, -Dial.E(300 + low)), MathF.Min(to, a.Page.Width - Dial.E(300 + low) + 4));
            if (witness is not null)
            {
                var x = left + 16 + Dial.E(270 + low);
                var count = witness.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                a.Say(count, x, 275 + low, T.Value, size: 36);
                x += ChipArt.Measure(count, 36) + 9;
                a.Say("of your Pokémon", x, 268 + low, T.ColdInk);
                a.Say(witness.Count == 1 ? "was met here" : "were met here", x, 281 + low, T.ColdInk);
                x += ChipArt.Measure("of your Pokémon") + 14;
                var end = right + Dial.E(270 + low) - 12;
                var shown = witness.Shown.Take(Math.Max(1, (int)((end - x) / 27))).ToList();
                for (var i = 0; i < shown.Count; i++) Member(a, shown[i], false, x + (i + .5f) * MathF.Min(34, (end - x) / shown.Count), 286 + low, 3);
            }
            else if (said is not null) Words(a, said, (left + right) / 2 + Dial.E(275 + low), 275 + low, right - left - 24, 16, T.ColdInk);
            Button(a, left, right, "It's this one", "confirm", 301 + low, () => { if (index == _choice) Run(TakeChoiceAsync); }, 25);
        }
    }

    /// <summary>What there is to know of a choice that no Pokémon tells.</summary>
    private string? Foreword(SaveGameChoice choice) =>
        IsClosed(choice) ? "Read-only from then on"
        : choice.IsHack && choice.ArtLabel is null ? "You'll name it next"
        : choice.Label == _choices.Guess?.Label ? "Read from the save" : null;

    private static void Words(ChipArt a, string text, float x, float y, float room, float size, SKColor ink)
    {
        size = DialShapes.SizeFor(text, room, size);
        // White is written over a picture, and stays legible on it in a light theme too.
        a.Say(ChipArt.Fit(text, room, size), x, y, ink, SKTextAlign.Center, size, ink == SKColors.White ? new(6, 20, 50) : Cut);
    }

    private (string, string, bool) WhichTold() => ("", "Only the games this save fits are here.", false);

    // ── Keys ───────────────────────────────────────────────────────────────

    private void PressWhich(PadButton button)
    {
        switch (button)
        {
            case PadButton.Left: MoveChoice(-1); break;
            case PadButton.Right: MoveChoice(1); break;
            case PadButton.A: Run(TakeChoiceAsync); break;
            case PadButton.B: Back(); break;
        }
    }

    private void MoveChoice(int by) => OpenChoice(Math.Clamp(_choice + by, 0, Choices().Count - 1));

    private void OpenChoice(int index)
    {
        if (index == _choice) return;
        (_choiceFrom, _choice) = (_choice, index);
        Skip("spread");
        Play("blade", 0.26f);
        Redraw();
    }

    private async Task TakeChoiceAsync()
    {
        var choice = Choices()[_choice];
        if (_choice == ChoiceNow() && _save.Identity?.GameChoiceId is not null) { Back(); return; }
        if (IsClosed(choice) && !await PadMenu.ConfirmAsync(Host, "Another ROM hack?", "PKForge has no editor for it: the save will be read-only.", "It's this one")) return;
        // What the save says of itself needs nobody's word.
        var plain = choice.Label == _choices.Guess?.Label && !choice.IsHack;
        _model.Tell(_save, said => said with { GameChoiceId = plain ? null : choice.Id });
        Follow();
        // Its game may be another now: what stands beside it and what is read of it follow.
        Turn(_save);
        Back();
        if (choice.IsHack && choice.ArtLabel is null && _save.Identity?.IsRenamed != true) OpenName();
    }
}
