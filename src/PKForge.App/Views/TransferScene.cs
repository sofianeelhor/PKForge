using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// The cartridge scene (<see cref="TransferScenePaint"/>) of one transfer: a move between two
/// games, a copy between two games, or a duplicate inside one. Made before the write, while the
/// Pokémon still stand in their slots, and played once it has succeeded; disposing one that never
/// played (the write failed) frees its art. With Animations not on Full it is empty and plays nothing.
/// </summary>
internal sealed class TransferScene : IDisposable
{
    private readonly TransferSceneKind _kind;
    private readonly List<PortalMon> _members = [];
    private readonly Task<CartridgeArt>? _from;
    private readonly Task<CartridgeArt>? _to;
    private bool _handedOver;

    private TransferScene(TransferSceneKind kind, IReadOnlyList<SlotSummary> members, ISpriteService sprites, bool bdspStyle,
        Func<Task<CartridgeArt>> from, Func<Task<CartridgeArt>>? to)
    {
        _kind = kind;
        if (!MotionSetting.Decorative) return;
        foreach (var member in members.Where(m => m.Species is not null).Take(TransferScenePaint.MaxMembers(kind)))
        {
            using var icon = BoxGridRenderer.Snapshot(member, sprites, bdspStyle);
            if (icon is not null) _members.Add(new PortalMon(icon));
        }
        if (_members.Count == 0) return;
        _from = Task.Run(from);
        _to = to is null ? null : Task.Run(to);
    }

    /// <summary>From the open game into <paramref name="to"/>, the original leaving or staying.</summary>
    public static TransferScene Between(bool copy, DetectedSave? from, int generation, DetectedSave to,
        IReadOnlyList<SlotSummary> members, ISpriteService sprites, bool bdspStyle) =>
        new(copy ? TransferSceneKind.Copy : TransferSceneKind.Move, members, sprites, bdspStyle,
            () => CartridgeAsync(from, generation), () => CartridgeAsync(to, to.Generation));

    /// <summary>A second one into the same game.</summary>
    public static TransferScene Duplicate(DetectedSave? game, int generation, IReadOnlyList<SlotSummary> members, ISpriteService sprites, bool bdspStyle) =>
        new(TransferSceneKind.Duplicate, members, sprites, bdspStyle, () => CartridgeAsync(game, generation), null);

    /// <summary>A second one into the Bank.</summary>
    public static TransferScene DuplicateInBank(IReadOnlyList<SlotSummary> members, ISpriteService sprites) =>
        new(TransferSceneKind.Duplicate, members, sprites, bdspStyle: false, () =>
        {
            using var icon = SKBitmap.Decode(PksmIcons.GetPng("bank", PksmIcons.Ink));
            return Task.FromResult(new CartridgeArt(Pksm.ButtonBlue, icon));
        }, null);

    /// <summary>The save's cartridge as Home's shelf shows it: its colour and its label, the player's own image included.</summary>
    private static async Task<CartridgeArt> CartridgeAsync(DetectedSave? save, int generation)
    {
        var plastic = SaveColors.For(save?.Identity?.ColorKey, generation).ToSKColor();
        SKBitmap? label = null;
        try { if (save is not null && await GameArt.GetIconAsync(save).ConfigureAwait(false) is { } path) label = SKBitmap.Decode(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The cartridge's Poké Ball stands in.
        }
        using (label) return new CartridgeArt(plastic, label);
    }

    /// <summary>Plays it over a page's root grid, once the write has succeeded; says whether it played. <paramref name="line"/> is the whole outcome.</summary>
    public async Task<bool> PlayAsync(Grid host, string line)
    {
        if (_from is null || _handedOver) return false;
        return await StageOverlay.PlayAsync(host, async () =>
        {
            var from = await _from;
            var to = _to is null ? null : await _to;
            _handedOver = true;
            return new StageOverlay.Scene(TransferScenePaint.Length(_kind, _members.Count), TransferScenePaint.ScaleFor,
                (c, width, height, tick, dot) => TransferScenePaint.Draw(c, width, height, _kind, from, to, _members, line.Length, tick, dot),
                line, null, Free);
        });
    }

    private void Free()
    {
        foreach (var member in _members) member.Dispose();
        foreach (var art in new[] { _from, _to })
            _ = art?.ContinueWith(done => { if (done.IsCompletedSuccessfully) done.Result.Dispose(); }, TaskScheduler.Default);
    }

    public void Dispose()
    {
        if (_handedOver) return;
        _handedOver = true;
        Free();
    }
}
