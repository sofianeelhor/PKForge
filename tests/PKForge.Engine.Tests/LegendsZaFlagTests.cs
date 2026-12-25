using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>Legends: Z-A's story switches and values, kept under the hash of their names.</summary>
public sealed class LegendsZaFlagTests
{
    private static SaveEngineSession Open()
    {
        var save = LegendsZaSave.Blank();
        LegendsZaSave.Name(save.Blocks.Flags, "SYS_FLAG_GAME_CLEAR", LegendsZaSave.ProjectM, "flag_nobody_knows");
        LegendsZaSave.Name(save.Blocks.Event, "flag_Ev_sub_120_010", "flag_Ev_m01_0020", "flag_Ev_m01_0010");
        LegendsZaSave.Name(save.Blocks.FieldItems, TechnicalMachine9a.TechnicalMachines[0].FieldItem, "itb_a0101_115", "itd_d01_02_03");
        LegendsZaSave.Name(save.Blocks.Quest, "SYS_WORK_QUEST_10", "SYS_WORK_QUEST_2", "SYS_WORK_MAINQUEST_01_02", "SYS_WORK_DLCQUEST_03_01_2");
        LegendsZaSave.Name(save.Blocks.WorkMable, "SYS_WORK_MOMIJI_QUEST_0001_0002");
        return LegendsZaSave.Open(save.Write().ToArray());
    }

    [Fact]
    public void SwitchesAreListedByName()
    {
        using var session = Open();
        var flags = EventFlagService.Load(session).Flags;

        // Only the names a save holds; the empty places of a table are none.
        Assert.Equal(9, flags.Count(f => f.Bank != EventFlagBank.Block));
        Assert.Contains(flags, f => f is { Bank: EventFlagBank.System, Label: "Main story finished", Category: "Story", Risky: true });
        Assert.Contains(flags, f => f is { Label: "Mewtwo's mission: Project M", Category: "Gifts", Risky: true, Id: LegendsZaSave.ProjectM });
        Assert.Contains(flags, f => f is { Bank: EventFlagBank.FieldItem, Category: "TMs found", Risky: false });
        Assert.Contains(flags, f => f is { Id: "itb_a0101_115", Category: "Items on the ground" });
        Assert.Contains(flags, f => f is { Id: "itd_d01_02_03", Category: "Items on the ground" });
        Assert.Equal(["flag_Ev_m01_0010", "flag_Ev_m01_0020", "flag_Ev_sub_120_010"], flags.Where(f => f.Category == "Story events").Select(f => f.Id));
    }

    [Fact]
    public void AStepIsToldByMoreThanItsInternalName()
    {
        using var session = Open();
        var steps = EventFlagService.Load(session).Flags.Where(f => f.Category == "Story events").ToList();
        Assert.Equal(["Event m01_0010", "Event m01_0020", "Event sub_120_010"], steps.Select(f => f.Label));
        Assert.All(steps, f => Assert.NotEqual(f.Id, f.Label));
    }

    [Fact]
    public void ASwitchTheGameMayNotUseSaysSo()
    {
        var save = LegendsZaSave.Blank();
        LegendsZaSave.Name(save.Blocks.Flags, "flag_FastTravel_a01_02", "flag_FastTravel_a01_03", "flag_FastTravel_Cafe_15");
        LegendsZaSave.Name(save.Blocks.FieldItems, "itb_a0502_78", "itb_a0502_79");
        using var session = LegendsZaSave.Open(save.Write().ToArray());
        Assert.Equal(["Area 01, spot 02", "Area 01, spot 03 (maybe unused)", "Café 15 (maybe unused)", "Item 0502_78", "Item 0502_79 (maybe unused)"],
            EventFlagService.Load(session).Flags.Where(f => f.Bank != EventFlagBank.Block).Select(f => f.Label));
    }

    [Fact]
    public void AValueIsAskedAndToldInPlainWords()
    {
        using var session = Open();
        var quest = EventFlagService.Load(session).Work.Single(w => w.Id == "SYS_WORK_QUEST_2");
        Assert.Equal(("a whole number, 0 or more", "SYS_WORK_QUEST_2"), (quest.Range, quest.Reference));
        Assert.Equal("Quest 2 = 255", EventFlagService.SetWork(session, quest.Index, 255).Message);
        // Where a value has a number, a guide gives it.
        using var other = new SaveEngine().OpenBlankSession(5);
        var numbered = EventFlagService.Load(other).Work[3];
        Assert.Equal(("a whole number from 0 to 65535", "#0003"), (numbered.Range, numbered.Reference));
    }

    [Fact]
    public void ANameNobodyKnowsKeepsItsHashAndHides()
    {
        using var session = Open();
        var flags = EventFlagService.Load(session).Flags;
        var id = FnvHash.HashFnv1a_64("flag_nobody_knows").ToString("X16");
        Assert.False(flags.Single(f => f.Id == id).Labeled);
        Assert.DoesNotContain(EventFlagService.Filter(flags, new EventFilter()), f => f.Id == id);
        Assert.Equal(id, Assert.Single(EventFlagService.Filter(flags, new EventFilter(Query: id))).Id);
    }

    [Fact]
    public void ANumberSearchesTheNamesAndNotThePlacesInTheSave()
    {
        using var session = Open();
        var work = EventFlagService.Load(session).Work;
        Assert.Equal("SYS_WORK_QUEST_10", Assert.Single(EventFlagService.Filter(work, new EventFilter(Query: "10"))).Id);
        Assert.Contains(EventFlagService.Filter(EventFlagService.Load(session).Flags, new EventFilter(Query: "120")), f => f.Id == "flag_Ev_sub_120_010");
    }

    [Fact]
    public void QuestsSayTheirProgressInOrder()
    {
        using var session = Open();
        var work = EventFlagService.Load(session).Work;
        Assert.Equal(["Main quest 1-2", "Mega Dimension quest 3-1, part 2", "Quest 2", "Quest 10", "Task 0001-0002"], work.Select(w => w.Label));
        Assert.All(work, w => Assert.True(w.Risky));
        Assert.All(work, w => Assert.Equal("Not activated", w.ValueName));
    }

    [Fact]
    public void ChangesReachTheRightPlaceAndNothingElse()
    {
        using var session = Open();
        var catalog = EventFlagService.Load(session);
        var mission = catalog.Flags.Single(f => f.Id == LegendsZaSave.ProjectM);
        var quest = catalog.Work.Single(w => w.Id == "SYS_WORK_QUEST_2");
        var task = catalog.Work.Single(w => w.Id.StartsWith("SYS_WORK_MOMIJI"));
        Assert.True(EventFlagService.SetFlag(session, mission.Bank, mission.Index, true).Success);
        Assert.True(EventFlagService.SetWork(session, quest.Index, 255).Success);
        Assert.True(EventFlagService.SetWork(session, task.Index, 7).Success);

        var after = EventFlagService.Load(session);
        Assert.Equal([mission.Id], after.Flags.Where(f => f.Changed).Select(f => f.Id));
        Assert.Equal([quest.Id, task.Id], after.Work.Where(w => w.Changed).Select(w => w.Id));

        using var reopened = LegendsZaSave.Open(session.Serialize().ToArray());
        var blocks = ((SAV9ZA)reopened.SaveFile).Blocks;
        Assert.Equal((false, true, false), (blocks.Flags.GetValue(0), blocks.Flags.GetValue(1), blocks.Flags.GetValue(2)));
        Assert.Equal((0ul, 255ul, 0ul, 0ul), (blocks.Quest.GetValue(0), blocks.Quest.GetValue(1), blocks.Quest.GetValue(2), blocks.Quest.GetValue(3)));
        Assert.Equal(7ul, blocks.WorkMable.GetValue(0));
        Assert.Equal(FnvHash.HashFnv1a_64("SYS_WORK_QUEST_2"), blocks.Quest.GetKey(1));
    }

    [Fact]
    public void AnEmptyPlaceIsNeverWritten()
    {
        using var session = Open();
        Assert.False(EventFlagService.SetFlag(session, EventFlagBank.System, 3, true).Success);
        Assert.False(EventFlagService.SetWork(session, 4, 1).Success);
        Assert.False(EventFlagService.SetWork(session, 1, -1).Success);
    }
}
