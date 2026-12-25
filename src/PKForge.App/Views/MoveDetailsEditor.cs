using PKForge.App.Theme;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>One move of a Pokémon: the move itself, its PP and its PP Ups, each asked in turn.</summary>
public static class MoveDetailsEditor
{
    private static string MoveName(IGameDataService data, int id) =>
        id == 0 ? "(none)" : (uint)id < (uint)data.MoveNames.Count && data.MoveNames[id].Length > 0 ? data.MoveNames[id] : $"#{id}";

    internal static async Task<bool> EditMoveAsync(Grid host, ISaveEngineSession session, int box, int slot, int index)
    {
        var detail = session.GetMoveDetails(box, slot).Moves[index];
        if (detail.Move == 0)
        {
            await EditorMenu.ShowAsync(host, "Move details", "Choose a move first, then set its PP or PP Ups here.", "OK");
            return false;
        }

        var data = IPlatformApplication.Current!.Services.GetRequiredService<IGameDataService>();
        var facts = InfoPickers.Info?.GetMove(session, detail.Move);
        var summary = facts is null ? null
            : $"{TypeFacts.Name(facts.Type)} · {TypeFacts.CategoryName(facts.Category)} · {InfoKit.MoveNumbers(facts with { PP = detail.MaxPP })}";
        var choice = await EditorMenu.ShowAsync(host, $"Move {index + 1} · {MoveName(data, detail.Move)}", summary,
            new PadOption($"PP · {detail.PP}/{detail.MaxPP}"),
            new PadOption($"PP Ups · {detail.PPUps}/3", Detail: $"Max PP {detail.MaxPP}"),
            new PadOption("Restore PP", Detail: detail.PP == detail.MaxPP ? "Already full" : $"{detail.PP} → {detail.MaxPP}"));
        if (choice is null) return false;
        if (choice == "Restore PP")
        {
            if (detail.PP == detail.MaxPP) return false;
            var pp = session.GetMoveDetails(box, slot).Moves.Select(move => move.PP).ToArray();
            pp[index] = detail.MaxPP;
            session.ApplyMoveDetails(box, slot, new MoveDetailsEdit(PP: pp));
            return true;
        }

        if (choice.StartsWith("PP Ups", StringComparison.Ordinal)
            && InfoPickers.Info?.GetMaxPPByUps(session, box, slot, detail.Move) is { Count: 4 } byUps)
        {
            // Each option previews the max PP it gives: "PP Ups 3" over "Max PP 15 → 24".
            var upOptions = Enumerable.Range(0, 4).Select(ups => new PadOption($"PP Ups {ups}",
                Glyph: ups == detail.PPUps ? "●" : null, Accent: UiTokens.Blueprint,
                Detail: ups == detail.PPUps ? $"Max PP {byUps[ups]} (current)" : $"Max PP {detail.MaxPP} → {byUps[ups]}")).ToArray();
            var upChoice = await EditorMenu.ShowAsync(host, "PP Ups", null, upOptions);
            if (upChoice is null || !int.TryParse(upChoice[^1..], out var chosen) || chosen == detail.PPUps) return false;
            var upsNow = session.GetMoveDetails(box, slot).Moves.Select(move => move.PPUps).ToArray();
            upsNow[index] = chosen;
            session.ApplyMoveDetails(box, slot, new MoveDetailsEdit(PPUps: upsNow));
            return true;
        }

        var max = choice.StartsWith("PP Ups", StringComparison.Ordinal) ? 3 : detail.MaxPP;
        var current = choice.StartsWith("PP Ups", StringComparison.Ordinal) ? detail.PPUps : detail.PP;
        var picked = await StatsPopup.ShowSingleAsync(host, choice.StartsWith("PP Ups", StringComparison.Ordinal) ? "PP Ups" : "PP", current, max);
        if (picked is not { } value || value == current) return false;

        var currentDetails = session.GetMoveDetails(box, slot);
        if (choice.StartsWith("PP Ups", StringComparison.Ordinal))
        {
            var ups = currentDetails.Moves.Select(move => move.PPUps).ToArray();
            ups[index] = value;
            session.ApplyMoveDetails(box, slot, new MoveDetailsEdit(PPUps: ups));
        }
        else
        {
            var pp = currentDetails.Moves.Select(move => move.PP).ToArray();
            pp[index] = value;
            session.ApplyMoveDetails(box, slot, new MoveDetailsEdit(PP: pp));
        }
        return true;
    }
}
