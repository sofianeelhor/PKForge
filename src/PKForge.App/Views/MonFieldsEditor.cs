using PKForge.App.Theme;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// Sub-editors for the per-format Pokémon fields: form, form argument, mint, shiny type and
/// raw PID / EC ("Form &amp; shiny"); OT gender, the handling trainer and memories ("Trainers");
/// and Technical Records. Each menu lists only what the format stores. Like the other
/// sub-editors they write to the session as they go, so callers gate them behind the
/// Hardcore edit door (box editor) or the entry's own Save (bank).
/// </summary>
public static class MonFieldsEditor
{
    internal static string Hex(uint value) => value.ToString("X8");

    internal static string Gender(int gender) => gender == 1 ? "Female" : "Male";

    private static async Task<bool> UnsupportedAsync(Grid host, string title, ISaveEngineSession session)
    {
        if (MonFieldService.IsSupported(session)) return false;
        await EditorMenu.ShowAsync(host, title, "This can't be edited in this ROM hack.", "OK");
        return true;
    }

    // ── Form & shiny ──

    internal static string ArgumentValue(FormArgumentField a) => a.Kind switch
    {
        FormArgumentKind.Named => a.Value < a.Names.Count ? a.Names[(int)a.Value] : a.Value.ToString(),
        FormArgumentKind.Triple or FormArgumentKind.TripleParty => $"{a.Remain} of {a.Max}",
        _ => a.Value.ToString(),
    };

    internal static async Task<bool> PickFormAsync(Grid host, ISaveEngineSession session, int box, int slot, FormFieldInfo form)
    {
        var items = form.Choices.Select(c => new PickItem(c.Form, c.Name, null,
                c.BattleOnly ? "Only exists during a battle" : !c.InGame ? "Not in this game" : null)
            { Muted = c.BattleOnly || !c.InGame }).ToList();
        var pick = await PickerMenu.ShowAsync(host, "Form", items, form.Form,
            filter: new PickerFilter("In this game", "Show all", item => !item.Muted, StartOn: !Services.HaXMode.IsOn));
        if (pick is null || pick.Id == form.Form) return false;
        var result = MonFieldService.SetForm(session, box, slot, pick.Id);
        var message = string.Join(" ", result.Notes);
        if (result.Warning is not null) message = message.Length == 0 ? result.Warning : $"{message}\n{result.Warning}";
        if (message.Length > 0) await EditorMenu.ShowAsync(host, pick.Name, message, "OK");
        return result.Changed;
    }

    internal static async Task<bool> EditArgumentAsync(Grid host, ISaveEngineSession session, int box, int slot, FormArgumentField argument)
    {
        if (argument.Kind == FormArgumentKind.TripleParty && box != -1)
        {
            await EditorMenu.ShowAsync(host, argument.Label, MonFieldService.PartyOnlyTimer, "OK");
            return false;
        }
        uint? value;
        if (argument.Kind == FormArgumentKind.Named)
        {
            var pick = await PickerMenu.ShowAsync(host, argument.Label,
                argument.Names.Select((name, i) => new PickItem(i, name)).ToList(), (int)argument.Value);
            value = pick is null ? null : (uint)pick.Id;
        }
        else
        {
            var triple = argument.Kind is FormArgumentKind.Triple or FormArgumentKind.TripleParty;
            var current = triple ? argument.Remain : (int)Math.Min(argument.Value, int.MaxValue);
            var typed = await StatsPopup.ShowSingleAsync(host, argument.Label, current, (int)argument.Max, $"0 - {argument.Max}");
            value = typed is { } t ? (uint)t : null;
        }
        if (value is null) return false;
        MonFieldService.SetFormArgument(session, box, slot, value.Value);
        return true;
    }

    internal static async Task<bool> PickMintAsync(Grid host, ISaveEngineSession session, int box, int slot, IGameDataService data)
    {
        var current = MonFieldService.GetStatNature(session, box, slot);
        var preview = MonFieldService.PreviewStatNature(session, box, slot);
        var pick = await NaturePicker.ShowAsync(host, data.NatureNames, current, preview, "Stat nature (mint)");
        if (pick is null || pick.Id == current) return false;
        MonFieldService.SetStatNature(session, box, slot, pick.Id);
        return true;
    }

    internal static async Task<bool> PickShinyAsync(Grid host, ISaveEngineSession session, int box, int slot, ShinyField shiny)
    {
        PadOption[] options = shiny.SupportsKind
            ? [new("Star", IconPath: "shiny"), new("Square", IconPath: "shiny"), new("Not shiny", IconPath: "clear")]
            : [new("Shiny", IconPath: "shiny"), new("Not shiny", IconPath: "clear")];
        var message = shiny.PidLinked ? "In Gen 3 to 5, its nature, gender or ability can change too." : null;
        var choice = await EditorMenu.ShowAsync(host, "Shiny", message, options);
        var kind = choice switch
        {
            "Star" or "Shiny" => ShinyKind.Star,
            "Square" => ShinyKind.Square,
            "Not shiny" => ShinyKind.None,
            _ => (ShinyKind?)null,
        };
        return kind is { } k && MonFieldService.SetShinyKind(session, box, slot, k);
    }

    internal static async Task<bool> EditPidAsync(Grid host, ISaveEngineSession session, int box, int slot, ShinyField shiny)
    {
        if (shiny.PidLinked && !await EditorMenu.ConfirmAsync(host, "PID",
                "In Gen 3 to 5, its shininess, nature, gender or ability can change too.",
                "Edit PID"))
            return false;
        var value = await AskHexAsync(host, "PID", shiny.Pid);
        if (value is null) return false;
        var result = MonFieldService.SetPid(session, box, slot, value.Value);
        if (result.Changes.Count > 0) await EditorMenu.ShowAsync(host, "PID", string.Join("\n", result.Changes), "OK");
        return result.Changed;
    }

    internal static async Task<bool> EditEcAsync(Grid host, ISaveEngineSession session, int box, int slot, ShinyField shiny)
    {
        var value = await AskHexAsync(host, "Encryption constant", shiny.EncryptionConstant ?? 0);
        if (value is null) return false;
        var result = MonFieldService.SetEncryptionConstant(session, box, slot, value.Value);
        if (result.Changes.Count > 0) await EditorMenu.ShowAsync(host, "Encryption constant", string.Join("\n", result.Changes), "OK");
        return result.Changed;
    }

    private static async Task<uint?> AskHexAsync(Grid host, string title, uint current)
    {
        while (true)
        {
            var text = await TextPopup.ShowLineAsync(host, title, "8 hex digits", Hex(current));
            if (text is null) return null;
            if (MonFieldService.TryParseHex(text, out var value)) return value;
            await EditorMenu.ShowAsync(host, title, "Enter up to 8 hexadecimal digits (0-9, A-F).", "OK");
        }
    }

    // ── Trainers & memories ──

    internal static async Task<int?> AskGenderAsync(Grid host, string title)
    {
        var choice = await EditorMenu.ShowAsync(host, title, null,
            new PadOption("Male", IconPath: "male"), new PadOption("Female", IconPath: "female"));
        return choice switch { "Male" => 0, "Female" => 1, _ => null };
    }

    /// <summary>Memory → its argument (when it takes one) → intensity → feeling, like PKHeX's memory editor.</summary>
    internal static async Task<bool> EditMemoryAsync(Grid host, ISaveEngineSession session, int box, int slot, MemoryField field)
    {
        var who = field.Handler ? "Handler memory" : "OT memory";
        if (!field.Editable)
        {
            await EditorMenu.ShowAsync(host, who, field.Reason, "OK");
            return false;
        }

        var start = MonFieldService.GetMemoryOptions(session, box, slot, field.Handler, field.Memory);
        var memory = await PickerMenu.ShowAsync(host, who,
            start.Memories.Select(m => new PickItem(m.Id, m.Name) { Muted = !m.Legal }).ToList(), field.Memory,
            filter: new PickerFilter("Legal", "Show all", item => item.Id == 0 || !item.Muted, StartOn: !Services.HaXMode.IsOn));
        if (memory is null) return false;
        if (memory.Id == 0)
        {
            MonFieldService.SetMemory(session, box, slot, new MemoryEdit(field.Handler, 0, 0, 0, 0));
            return true;
        }

        var options = MonFieldService.GetMemoryOptions(session, box, slot, field.Handler, memory.Id);
        var variable = 0;
        if (options.ArgumentCategory.Length > 0 && options.Arguments.Count > 1)
        {
            var argument = await PickerMenu.ShowAsync(host, options.ArgumentCategory,
                options.Arguments.Select(a => new PickItem(a.Id, a.Name)).ToList(), memory.Id == field.Memory ? field.Variable : null);
            if (argument is null) return false;
            variable = argument.Id;
        }
        var intensity = await PickerMenu.ShowAsync(host, "Intensity",
            options.Intensities.Where(i => i.Id > 0).Select(i => new PickItem(i.Id, i.Name) { Muted = !i.Legal }).ToList(),
            memory.Id == field.Memory ? field.Intensity : null,
            filter: new PickerFilter("Legal", "Show all", item => !item.Muted, StartOn: !Services.HaXMode.IsOn));
        if (intensity is null) return false;
        var feeling = await PickerMenu.ShowAsync(host, "Feeling",
            options.Feelings.Select(f => new PickItem(f.Id, f.Name) { Muted = !f.Legal }).ToList(),
            memory.Id == field.Memory ? field.Feeling : null,
            filter: new PickerFilter("Legal", "Show all", item => !item.Muted, StartOn: !Services.HaXMode.IsOn));
        if (feeling is null) return false;

        MonFieldService.SetMemory(session, box, slot, new MemoryEdit(field.Handler, memory.Id, intensity.Id, feeling.Id, variable));
        var text = MonFieldService.GetMemory(session, box, slot, field.Handler)?.Text;
        if (text is not null) await EditorMenu.ShowAsync(host, who, text, "OK");
        return true;
    }

    // ── Technical Records ──

    private const int GiveAllId = -1, ClearId = -2;

    public static async Task<bool> TechRecordsAsync(Grid host, ISaveEngineSession session, int box, int slot)
    {
        const string title = "Tech records";
        if (await UnsupportedAsync(host, title, session)) return false;
        var dirty = false;
        int? highlight = null;
        while (true)
        {
            var records = MonFieldService.GetTechRecords(session, box, slot);
            if (records is null)
            {
                await EditorMenu.ShowAsync(host, title, "Technical Records are stored by Sword/Shield, Scarlet/Violet and Legends: Z-A Pokémon.", "OK");
                return dirty;
            }
            var learned = records.Count(r => r.Learned);
            var items = new List<PickItem>
            {
                new(GiveAllId, "Give all learnable records", "confirm", "Every record this species or its evolutions can learn"),
                new(ClearId, "Clear all records", "delete"),
            };
            items.AddRange(records.Select(r => new PickItem(r.Index, $"{r.Label} {r.Name}", null, r.Permitted ? null : "Not learnable by this species")
            {
                TypeId = r.Type,
                Tag = r.Learned ? "Learned" : null,
                TagColor = r.Learned ? UiTokens.Green : null,
                Muted = !r.Permitted,
                Keywords = r.Label,
            }));
            var pick = await PickerMenu.ShowAsync(host, $"{title} · {learned} learned", items, highlight,
                filter: new PickerFilter("Learnable", "Show all", item => item.Id < 0 || !item.Muted, StartOn: !Services.HaXMode.IsOn));
            if (pick is null) return dirty;
            highlight = pick.Id;
            switch (pick.Id)
            {
                case GiveAllId: MonFieldService.SetAllLegalTechRecords(session, box, slot); break;
                case ClearId: MonFieldService.ClearTechRecords(session, box, slot); break;
                default:
                    var record = records.First(r => r.Index == pick.Id);
                    MonFieldService.SetTechRecord(session, box, slot, record.Index, !record.Learned);
                    break;
            }
            dirty = true;
        }
    }
}
