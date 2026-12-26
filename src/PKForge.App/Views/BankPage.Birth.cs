using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

// A creation, shown on the page while it is made: see BankChip.PaintBirth.
public sealed partial class BankPage
{
    /// <summary>Creates a Pokémon in the Bank's next free space, telling it on the page; gives why when it can't be.</summary>
    private async Task<GenerationRefusal?> BirthAsync(string waiting, string name, IBirthSheet sheet, Func<Birth?> plan,
        Func<ILegalizerService, (GeneratedEntity? Made, GenerationOutcome Outcome)> create, Func<ILegalizerService, GenerationRefusal?> whyNot)
    {
        var services = IPlatformApplication.Current!.Services;
        var judge = services.GetRequiredService<ILegalizerService>();
        var said = "";
        async Task<GenerationRefusal?> MakeAsync(bool told = true)
        {
            try
            {
                var (generated, outcome) = await Task.Run(() => create(judge));
                if (generated is not null)
                {
                    Deposit(generated, quiet: told);
                    said = outcome.Message;
                    return null;
                }
                return (outcome.Searched ? await Task.Run(() => whyNot(judge)) : null) ?? new(null, outcome.Message);
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException or IndexOutOfRangeException)
            {
                AppLog.Warn("create", $"Not created in the Bank: {error.Message}");
                return new(null, ErrorText.Plain(error));
            }
        }

        if (!MotionSetting.Decorative || plan() is not { } it)
        {
            var wait = LoadingOverlay.Show(_hostGrid, waiting);
            GenerationRefusal? refused;
            try { refused = await MakeAsync(told: false); }
            finally { wait.Close(); }
            if (refused is null) { sheet.LetGo(); More(); }
            else sheet.Refuse(refused, name);
            return refused;
        }

        StopPicking();
        (_cardTab, _menu) = (0, null);
        RepaintGrid();
        var page = _chip.Page ?? new ChipPage(new SKImageInfo((int)_canvas.PageSize().Width, (int)_canvas.PageSize().Height));
        var birth = new BankBirth(it, Scene(page) with { Shown = null, Empty = null, HasCry = false, Tab = 0, Menu = null }) { From = sheet.Leave };
        Task<GenerationRefusal?>? making = null;
        SecondScreenClaim? claim = null;
        BirthLower? lower = null;
        var freed = false;
        var second = services.GetService<SecondScreenState>();
        var cried = false;
        await StageOverlay.PlayAsync(_hostGrid, async () =>
        {
            making = MakeAsync();
            if (await EvolutionOverlay.FrontAsync(_sprites, it.Look) is { } art) it.Body = new BirthBody(art);
            var chip = new BankChip(_sprites, static () => { });
            if (second is not null)
            {
                // Its own lower page rises once its stats are known; the third one is a view, not a drawing.
                second.TripLower = lower = new BirthLower(it, _sprites, sheet is not CreateWindow, Lower.Page == BankLower.SummaryPage ? null : Lower);
                claim = second.Routes.OpenOverlay(SecondScreenOwner.Trip);
            }
            StageOverlay.Scene? scene = null;
            async Task<string?> TellAsync()
            {
                await Task.Yield();
                if (await making is { } why)
                {
                    await birth.LeftAsync();
                    sheet.Refuse(why, it.Name);
                    it.Refused = why;
                    it.Time.Refuse(it.Tick, why.Choice is { } choice ? it.Values.ToList().FindIndex(v => v.Step.Choice == choice) : -1);
                    scene!.Length = (int)MathF.Ceiling(it.Time.Length);
                    return "";
                }
                var born = EntryAt(_selectedSlot);
                var made = born is null || services.GetService<ISaveEngine>() is not { } engine || services.GetService<IMonSummaryService>() is not { } summaries ? null
                    : await SummaryLoaders.FromBank(_bank, engine, summaries, born, analyzeLegality: false);
                if (made is null) { scene!.Length = 0; return ""; }
                BirthPlan.Settle(it, made);
                it.Where = "the Bank";
                if (_panelFor == born!.Id) _panelSummary ??= made;
                RepaintGrid();
                birth.There = Scene(page) with { Tab = 0, Menu = null };
                it.Time.Known(it.Tick);
                scene!.Length = (int)MathF.Ceiling(it.Time.Length);
                scene.SaidAt = (int)it.Time.Full;
                return $"{it.Name} is in the Bank.";
            }
            return scene = new StageOverlay.Scene(int.MaxValue, static (_, _) => 1, static (_, _, _, _, _) => null, "",
                () =>
                {
                    if (it.Made is not null) sheet.LetGo();
                    claim?.Dispose();
                    if (second is not null && ReferenceEquals(second.TripLower, lower)) second.TripLower = null;
                    RepaintGrid();
                },
                () =>
                {
                    chip.EndBirth();
                    lower?.Free();
                    it.Body?.Dispose();
                    birth.Start?.Page.Dispose();
                    birth.Back?.Page.Dispose();
                })
            {
                Making = TellAsync(), SelfTimed = true,
                Whole = (canvas, info, seconds) =>
                {
                    chip.PaintBirth(canvas, info, birth, seconds);
                    // Out of the way while the page still covers it.
                    if (!freed && it.Made is not null && it.Tick > 18)
                    {
                        freed = true;
                        MainThread.BeginInvokeOnMainThread(sheet.Hide);
                    }
                    // The cry comes 0.45 s after it is asked for: as its colours leap.
                    if (!cried && it.Tick >= it.Time.Wall - 8)
                    {
                        cried = true;
                        services.GetService<CryService>()?.PlaySettled(it.Look.Species, it.Look.Form, it.Shown.Generation, it.Look.Traits.Gigantamax);
                    }
                    lower?.Follow();
                },
            };
        });
        var refusal = await (making ?? MakeAsync());
        if (refusal is null) { sheet.LetGo(); More(); }
        return refusal;

        // What it could not be made with, or the game it comes from.
        void More()
        {
            if (said is not ("" or GenerationOutcome.MadeLegal)) _boxViewModel.Status = said;
        }
    }
}
