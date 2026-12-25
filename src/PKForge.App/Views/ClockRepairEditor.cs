using PKForge.App.Theme;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// Ruby/Sapphire/Emerald clock repair (PKHeX SAV_RTC3), explained in plain words. Writes use
/// <see cref="SaveAction.RepairRtc"/>, which Hardcore mode refuses like every other data edit.
/// </summary>
public static class ClockRepairEditor
{
    private const string Reset = "Reset both clocks (recommended)";
    private const string BerryFix = "Berry fix (move past the 1-year bug)";
    private const string ArmReset = "Let the game ask for the time again";
    private const string Explain = "What do these do?";

    private const SaveAction Action = SaveAction.RepairRtc;

    public static async Task ShowAsync(Grid host, ISaveEngineSession session, BoxBrowserViewModel viewModel)
    {
        while (true)
        {
            var state = ClockRepairService.GetState(session);
            var detail =
                $"Clock start: {state.Initial}{Environment.NewLine}" +
                $"Last berry/event update: {state.Elapsed}{Environment.NewLine}" +
                (state.ResetArmed ? "The game's clock reset is on." : "The game's clock reset is off.") +
                Environment.NewLine + "Your emulator's own clock (mGBA's RTC data) is not changed.";
            if (await WorldEventsMenu.BlockedAsync(host, "Clock repair", detail, Action)) return;

            var choice = await EditorMenu.ShowAsync(host, "Clock repair", detail,
                new PadOption(Reset, Accent: UiTokens.Green, IconPath: "restore",
                    Detail: "After a dead battery, or a move to another device."),
                new PadOption(BerryFix, IconPath: "fix", Accent: WorldEventsMenu.Good(state.BerryFixApplied),
                    Detail: "When berries stopped growing after a year."),
                new PadOption(ArmReset, IconPath: "calendar", Accent: WorldEventsMenu.Good(state.ResetArmed)),
                new PadOption(Explain, IconPath: "info"));
            switch (choice)
            {
                case Reset:
                    if (!await WorldEventsMenu.WriteAsync(viewModel, s =>
                        {
                            ClockRepairService.ResetClocks(s);
                            return "Clocks reset: berries and daily events restart from now.";
                        }, Action)) return;
                    break;
                case BerryFix:
                    if (!await WorldEventsMenu.WriteAsync(viewModel, s =>
                        $"Berry fix applied: {ClockRepairService.ApplyBerryFix(s).Elapsed}.", Action)) return;
                    break;
                case ArmReset:
                    if (!await WorldEventsMenu.WriteAsync(viewModel, s =>
                        {
                            ClockRepairService.ArmInGameReset(s);
                            return "Clock reset on: the game asks for the time when it next starts.";
                        }, Action)) return;
                    break;
                case Explain:
                    await EditorMenu.ShowAsync(host, "About the clock",
                        "The game keeps two times: when its clock started, and when berries and daily events last moved on. " +
                        "If the clock is behind, nothing grows." +
                        Environment.NewLine + Environment.NewLine +
                        "Reset both clocks: for a dead battery, or a save moved to another device or emulator." +
                        Environment.NewLine + Environment.NewLine +
                        "Berry fix: in Ruby and Sapphire, berries stop growing after a year. This gets them going again." +
                        Environment.NewLine + Environment.NewLine +
                        "Let the game ask for the time again: opens the game's own clock screen.",
                        "OK");
                    break;
                default:
                    return;
            }
        }
    }
}
