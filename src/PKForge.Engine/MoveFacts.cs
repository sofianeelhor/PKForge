using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>A move in one save's game: its type and PP there, with the reference power, accuracy and effect.</summary>
internal static class MoveFacts
{
    public static MoveChoice Of(SaveFile save, int move)
    {
        var fact = DexFacts.Move(move);
        var types = MoveInfo.GetTypeTable(save.Context);
        var pp = MoveInfo.GetPPTable(save.Context);
        var type = move < types.Length ? types[move] : fact?.Type ?? 0;
        return new MoveChoice(move, type, TypeFacts.CategoryIn(save.Generation, fact?.Category ?? MoveCategory.Status, type),
            fact?.Power ?? 0, fact?.Accuracy ?? 0, move < pp.Length ? pp[move] : 0, default, fact?.Effect ?? "");
    }
}
