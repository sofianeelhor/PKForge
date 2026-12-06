using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine.BoundlessBlack2;

/// <summary>
/// The "Form &amp; shiny" and "Trainers" fields of a Boundless Black 2 Pokémon, as Black 2 stores them:
/// the game's own form number, the PID (shininess, gender and the ability slot come from it; the
/// nature has its own byte in Gen 5) and the OT's gender. No form argument, mint, encryption
/// constant, handler or memory: a Gen 5 record has none.
/// </summary>
internal sealed partial class BoundlessBlack2EngineSession
{
    private static readonly int[] RotomFormMoves = [0, 315, 56, 59, 403, 437]; // Overheat, Hydro Pump, Blizzard, Air Slash, Leaf Storm
    private const int ThunderShock = 84;

    /// <summary>The species' forms in the game's numbering, or null when it has one.</summary>
    internal FormFieldInfo? FormField(int box, int slot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mon = ReadableMon(box, slot);
        var count = _tables.FormCount(mon.Species);
        if (count <= 1) return null;
        var choices = new List<FormChoice>(count);
        for (var form = 0; form < count; form++)
        {
            var (name, battleOnly) = FormLook(mon.Species, form);
            choices.Add(new FormChoice(form, name, true, battleOnly));
        }
        return new FormFieldInfo(_tables.NationalIdOf(mon.Species), mon.Form, choices);
    }

    /// <summary>
    /// A form's name and whether only a battle gives it. The forms the hack added carry the game's own
    /// name; Black 2's and the battle forms take PKHeX's (Mega, Gigantamax, Castform's weather, Zen Mode…).
    /// </summary>
    private (string Name, bool BattleOnly) FormLook(int species, int form)
    {
        var (pkhex, traits) = _tables.FormOf(species, form);
        var national = (ushort)_tables.NationalIdOf(species);
        var battleOnly = traits.Gigantamax || pkhex > 0 && FormInfo.IsBattleOnlyForm(national, (byte)pkhex, 9);
        if (_tables.FormName(species, form) is { Length: > 0 } own) return (own, battleOnly);
        var strings = GameInfo.GetStrings("en");
        if (traits.Gigantamax) return (FormConverter.GetGigantamaxName(strings.forms), true);
        if (pkhex >= 0)
            foreach (var context in (ReadOnlySpan<EntityContext>)[EntityContext.Gen9, EntityContext.Gen9a, EntityContext.Gen8, EntityContext.Gen7, EntityContext.Gen5])
                if (FormConverter.GetFormList(national, strings.Types, strings.forms, context) is var names
                    && pkhex < names.Length && names[pkhex].Length > 0)
                    return (names[pkhex], battleOnly);
        return (form == 0 ? "Standard" : $"Form {form}", battleOnly);
    }

    /// <summary>
    /// Changes the form as the game would find it: the ability keeps its slot in the new form's list,
    /// the party stats follow, Rotom swaps its form's move. A battle form is written when asked (HaX
    /// shows it) with a warning that the game sets it only in battle.
    /// </summary>
    internal FormChangeResult SetForm(int box, int slot, int form)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        var mon = ReadableMon(box, slot);
        var count = _tables.FormCount(mon.Species);
        if (count <= 1) throw new InvalidOperationException("This species has no alternate forms.");
        if ((uint)form >= (uint)count) throw new ArgumentOutOfRangeException(nameof(form), "That form does not exist for this species.");
        if (mon.Form == form) return new FormChangeResult(false, [], null);

        var notes = new List<string>();
        var slotOfAbility = AbilitySlotOf(mon);
        var oldAbility = mon.Ability;
        mon.Form = form;
        mon.Ability = AbilityIn(_tables.Abilities(mon.Species, form), slotOfAbility);
        if (mon.Ability != oldAbility) notes.Add($"Ability now {_tables.AbilityName(mon.Ability)}.");
        if (_tables.NationalIdOf(mon.Species) == (int)Species.Rotom && RotomMove(mon, form) is { } moved)
            notes.Add(moved);
        RefreshPartyTail(mon);
        Store(box, slot, mon);
        var (_, battleOnly) = FormLook(mon.Species, form);
        return new FormChangeResult(true, notes, battleOnly ? "This form only exists during a battle." : null);
    }

    /// <summary>Rotom's form move, as the game swaps it: the old form's move becomes the new one's, or it
    /// is learned into a free slot (else in place of the fourth); back to form 0 it is forgotten, Thunder
    /// Shock learned if nothing is left.</summary>
    private string? RotomMove(BoundlessBlack2Mon mon, int form)
    {
        int?[] wanted = new int?[4];
        var moves = mon.Moves;
        var newMove = form < RotomFormMoves.Length ? RotomFormMoves[form] : 0;
        var at = Array.FindIndex(moves, move => move != 0 && RotomFormMoves.Contains(move));
        string note;
        if (newMove == 0)
        {
            if (at < 0) return null;
            note = $"Forgot {_tables.MoveName(moves[at])}.";
            if (moves.Count(move => move != 0) == 1)
            {
                wanted[at] = ThunderShock;
                note += $" Learned {_tables.MoveName(ThunderShock)}.";
            }
            else
            {
                // The moves after it move up, with their PP, as the game keeps them.
                var (pp, ups) = (mon.Pp, mon.PpUps);
                var kept = Enumerable.Range(0, 4).Where(i => i != at && moves[i] != 0).ToList();
                int[] Packed(int[] values) => [.. kept.Select(i => values[i]), .. new int[4 - kept.Count]];
                (mon.Moves, mon.Pp, mon.PpUps) = (Packed(moves), Packed(pp), Packed(ups));
                return note;
            }
        }
        else if (at >= 0)
        {
            if (moves[at] == newMove) return null;
            note = $"{_tables.MoveName(moves[at])} became {_tables.MoveName(newMove)}.";
            wanted[at] = newMove;
        }
        else if (moves.Contains(newMove))
        {
            return null;
        }
        else
        {
            var free = Array.IndexOf(moves, 0);
            note = free < 0 ? $"Learned {_tables.MoveName(newMove)} in place of {_tables.MoveName(moves[3])}." : $"Learned {_tables.MoveName(newMove)}.";
            wanted[free < 0 ? 3 : free] = newMove;
        }
        SetMoves(mon, wanted);
        return note;
    }

    internal ShinyField ShinyField(int box, int slot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mon = ReadableMon(box, slot);
        return new ShinyField(mon.IsShiny, mon.IsShiny ? ShinyKind.Star : ShinyKind.None, false, mon.Pid, null, true);
    }

    /// <summary>Shiny or not through the PID's high half (<see cref="BoundlessBlack2Mon.SetShiny"/>): the
    /// ability slot, the gender and the nature stay.</summary>
    internal bool SetShinyKind(int box, int slot, ShinyKind kind)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        var mon = ReadableMon(box, slot);
        var shiny = kind != ShinyKind.None;
        if (mon.IsShiny == shiny) return false;
        mon.SetShiny(shiny);
        Store(box, slot, mon);
        return true;
    }

    /// <summary>
    /// Writes a raw PID. Black 2 reads the shininess and the gender from it, and the ability slot from
    /// bit 16 unless the hidden-ability flag is set: those follow, as PKHeX's editor does for a PK5, and
    /// every trait that moved is said.
    /// </summary>
    internal PersonalityEditResult SetPid(int box, int slot, uint pid)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        var mon = ReadableMon(box, slot);
        if (mon.Pid == pid) return new PersonalityEditResult(false, []);
        var (shiny, gender, ability) = (mon.IsShiny, mon.Gender, mon.Ability);
        mon.Pid = pid;
        mon.Gender = GenderFromPid(pid, _tables.GenderRatio(mon.Species));
        if (!mon.HiddenAbility)
            mon.Ability = AbilityIn(_tables.Abilities(mon.Species, mon.Form), (int)(pid >> 16 & 1));
        var changes = new List<string>();
        if (mon.IsShiny != shiny) changes.Add(mon.IsShiny ? "Now shiny." : "No longer shiny.");
        if (mon.Gender != gender) changes.Add($"Gender now {(mon.Gender switch { 0 => "male", 1 => "female", _ => "genderless" })}.");
        if (mon.Ability != ability) changes.Add($"Ability now {_tables.AbilityName(mon.Ability)}.");
        RefreshPartyTail(mon);
        Store(box, slot, mon);
        return new PersonalityEditResult(true, changes);
    }

    internal TrainerFields TrainerFields(int box, int slot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mon = ReadableMon(box, slot);
        return new TrainerFields(mon.OriginalTrainerGender, mon.Friendship, false, "", 0, null, 0, 0, 7);
    }

    internal void ApplyTrainerEdit(int box, int slot, TrainerFieldsEdit edit)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(edit);
        if (edit.HandlerName is not null || edit.HandlerGender is not null || edit.HandlerLanguage is not null
            || edit.HandlerFriendship is not null || edit.CurrentHandler is not null)
            throw new InvalidOperationException("Handling trainers are stored from Gen 6 on.");
        RequireWritable();
        var mon = ReadableMon(box, slot);
        var before = mon.Plain();
        if (edit.OtGender is { } otGender) mon.OriginalTrainerGender = Math.Clamp(otGender, 0, 1);
        if (edit.OtFriendship is { } friendship && !mon.IsEgg) mon.Friendship = friendship;
        if (!mon.Plain().AsSpan().SequenceEqual(before)) Store(box, slot, mon);
    }
}
