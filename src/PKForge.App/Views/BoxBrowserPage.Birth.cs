using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

// A creation, shown on the page while it is made: see SaveDial.PaintBirth.
public sealed partial class BoxBrowserPage
{
    /// <summary>Creates a Pokémon in a slot, telling it on the page; gives why when it can't be.</summary>
    /// <param name="name">Who it is, for what is said of it.</param>
    /// <param name="whyNot">Looks for the reason when nothing was found.</param>
    private async Task<GenerationRefusal?> BirthAsync(string waiting, string name, int slot, IBirthSheet sheet, Func<Birth?> plan,
        Func<ILegalizerService, ISaveEngineSession, int, GenerationOutcome> create, Func<ILegalizerService, ISaveEngineSession, GenerationRefusal?> whyNot)
    {
        var box = _viewModel.BoxIndex;
        async Task<GenerationRefusal?> MakeAsync()
        {
            GenerationOutcome? outcome = null;
            var ok = await _viewModel.RunLegalizerAsync((legalizer, s) => outcome = create(legalizer, s, box), slot);
            _canvas.InvalidateSurface();
            if (ok) return null;
            // Not written, or refused before it was even looked for: that is said as it is.
            if (outcome is not { Success: false } none) return new(null, _viewModel.Status ?? "Not saved.");
            if (!none.Searched || _sessionsFor() is not { } session
                || IPlatformApplication.Current?.Services.GetService<ILegalizerService>() is not { } judge) return new(null, none.Message);
            try { return await Task.Run(() => whyNot(judge, session)) ?? new(null, none.Message); }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException or IndexOutOfRangeException)
            {
                AppLog.Warn("create", $"The reason could not be looked for: {error.Message}");
                return new(null, none.Message);
            }
        }

        if (!MotionSetting.Decorative || plan() is not { } it)
        {
            var wait = LoadingOverlay.Show(_hostGrid, waiting);
            GenerationRefusal? refused;
            try { refused = await MakeAsync(); }
            finally { wait.Close(); }
            if (refused is null) { sheet.LetGo(); return null; }
            // The sheet says why itself.
            foreach (var toast in _hostGrid.Children.OfType<StatusToast>()) toast.Dismiss();
            sheet.Refuse(refused, name);
            return refused;
        }

        ShowTab(0);
        var birth = new SaveBirth(it, Unmarked(Scene()) with { Tab = 0 }) { From = sheet.Leave };
        Task<GenerationRefusal?>? making = null;
        SecondScreenClaim? claim = null;
        BirthLower? lower = null;
        var freed = false;
        (int Box, int Slot) born = (box, slot);
        void See()
        {
            // The page reads its file, and its verdict, on its own: what it finds is shown here too.
            if (birth.There is null || _shownAt != born || _shown is not { } file || (ReferenceEquals(file, it.Made) && birth.There.Pending == _shownPending)) return;
            it.Made = file;
            it.Pending = _shownPending;
            birth.There = Unmarked(Scene()) with { Tab = 0 };
        }
        await StageOverlay.PlayAsync(_hostGrid, async () =>
        {
            making = MakeAsync();
            if (await EvolutionOverlay.FrontAsync(_sprites, it.Look) is { } art) it.Body = new BirthBody(art);
            var dial = new SaveDial(_sprites, static () => { });
            if (Second is { } second)
            {
                second.TripLower = lower = new BirthLower(it, _sprites, sheet is not CreateWindow);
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
                born = (_viewModel.BoxIndex, _viewModel.SelectedSlot);
                var service = IPlatformApplication.Current?.Services.GetService<IMonSummaryService>();
                var session = _sessionsFor();
                var made = session is null ? null : await Task.Run(() => Summary(service, session, born.Box, born.Slot));
                if (made is null) { scene!.Length = 0; return ""; }
                BirthPlan.Settle(it, made);
                it.Where = born.Box < 0 ? "your party" : SafeBoxName(born.Box);
                birth.There = Unmarked(Scene()) with { Tab = 0, Shown = made };
                it.Time.Known(it.Tick);
                scene!.Length = (int)MathF.Ceiling(it.Time.Length);
                scene.SaidAt = (int)it.Time.Full;
                return $"{it.Name} is in {it.Where}.";
            }
            return scene = new StageOverlay.Scene(int.MaxValue, static (_, _) => 1, static (_, _, _, _, _) => null, "",
                () =>
                {
                    if (it.Made is not null) sheet.LetGo();
                    claim?.Dispose();
                    if (Second is { } was && ReferenceEquals(was.TripLower, lower)) was.TripLower = null;
                },
                () =>
                {
                    dial.EndBirth();
                    lower?.Free();
                    it.Body?.Dispose();
                    birth.Start?.Page.Dispose();
                    birth.Back?.Page.Dispose();
                })
            {
                Making = TellAsync(), SelfTimed = true,
                Whole = (canvas, info, seconds) =>
                {
                    See();
                    dial.PaintBirth(canvas, info, birth, seconds);
                    // Out of the way while the page still covers it.
                    if (!freed && it.Made is not null && it.Tick > 18)
                    {
                        freed = true;
                        MainThread.BeginInvokeOnMainThread(sheet.Hide);
                    }
                    lower?.Follow();
                },
            };
        });
        var refusal = await (making ?? MakeAsync());
        // It said that it is there; anything more there was to say comes after.
        if (refusal is null)
        {
            sheet.LetGo();
            if (_viewModel.Status is { } said && said != GenerationOutcome.MadeLegal) _toast.Show(said, _viewModel.StatusTone);
        }
        return refusal;
    }
}
