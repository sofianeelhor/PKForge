using PKForge.Domain;
using PKForge.Infrastructure;
using PKHeX.Core;
using Xunit;
using static PKForge.Domain.EmulatorKind;

namespace PKForge.Engine.Tests;

/// <summary>
/// A Pokémon copied from one save into another that isn't the one being edited: it lands in the first
/// empty slot, the file as it was is kept first, and nothing at all is written when it can't go.
/// </summary>
public sealed class SaveCopierTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pkforge-copy-" + Guid.NewGuid().ToString("N"));
    private readonly SaveEngine _engine = new();
    private readonly MemoryAccess _files = new();
    private readonly FileBackupService _backups;
    private readonly SaveSessionService _sessions;
    private readonly SaveCopier _copier;
    private static readonly DetectedSave Here = Save("content://here", "Pokémon Black"), There = Save("content://there", "Pokémon Black");

    public SaveCopierTests()
    {
        _backups = new FileBackupService(_root);
        _sessions = new SaveSessionService(_files, _engine);
        _copier = new SaveCopier(_files, new SafeSaveWriter(_engine, _backups, _files), _engine, _sessions);
        _files.Files[Here.DocumentId] = File((495, 9), (25, 12), (143, 30));
        _files.Files[There.DocumentId] = File((495, 9), (16, 5));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task TheCopyLandsInTheFirstEmptySlotAndBothSavesThenHaveIt()
    {
        var (here, there) = (_files.Files[Here.DocumentId], _files.Files[There.DocumentId]);
        var before = await MeetAsync();
        Assert.Equal([25, 143], before.OnlyInFirst.Select(mon => mon.Slot.Species!.Value));

        var copy = await CopyAsync(before.OnlyInFirst[1].Slot);

        Assert.Equal(new SlotRef(0, 1), copy.Landed);
        Assert.Same(here, _files.Files[Here.DocumentId]); // where it came from is only read
        var after = await MeetAsync();
        Assert.Equal([25], after.OnlyInFirst.Select(mon => mon.Slot.Species!.Value));
        Assert.Equal([16], after.OnlyInSecond.Select(mon => mon.Slot.Species!.Value));
        Assert.Contains(after.InBoth, pair => pair.Second.Slot is { Box: 0, Slot: 1, Species: 143 });

        // The file as it was is a restore point, and going back to it undoes the copy.
        var point = Assert.Single(await _backups.ListAsync());
        Assert.Equal((copy.BackupId, There.DocumentId), (point.BackupId, point.DocumentId));
        Assert.Equal("Snorlax arrived from a transfer", point.ChangeDescription);
        Assert.Equal(there, (await _backups.ReadAsync(point.BackupId)).ToArray());
        await new SaveRestorer(_files, _backups, new SafeSaveWriter(_engine, _backups, _files), _engine, _sessions).RestoreAsync(There, point);
        Assert.Equal(there, _files.Files[There.DocumentId]);
    }

    [Fact]
    public async Task OneInTheTeamIsCopiedIntoABox()
    {
        _files.Files[There.DocumentId] = File();
        var copy = await CopyAsync(new SlotSummary(-1, 0, 495, null, false, true));
        Assert.Equal(new SlotRef(0, 0), copy.Landed);
        Assert.Equal([495], Boxed(_files.Files[There.DocumentId]));
        Assert.Empty(Team(_files.Files[There.DocumentId]));
    }

    [Fact]
    public async Task AFullSaveIsLeftAsItWas()
    {
        var full = (SAV5BW)SaveUtil.GetSaveFile(File((495, 9)))!;
        for (var slot = 0; slot < full.SlotCount; slot++) full.SetBoxSlotAtIndex(Mon(full, 16, 5), slot, EntityImportSettings.None);
        var bytes = _files.Files[There.DocumentId] = full.Write().ToArray();

        var copy = await CopyAsync(new SlotSummary(0, 0, 25, null, false, true));

        Assert.True(copy.Full);
        Assert.Null(copy.Landed);
        Assert.Same(bytes, _files.Files[There.DocumentId]);
        Assert.Empty(await _backups.ListAsync());
    }

    [Fact]
    public async Task ARefusedPokemonWritesNothing()
    {
        var bytes = _files.Files[There.DocumentId];
        // Sprigatito is in no save of 2010.
        var copy = await _copier.CopyAsync(new PK9 { Species = 906, CurrentLevel = 5 }.Data.ToArray(), "PK9", "Sprigatito", There);
        Assert.Null(copy.Landed);
        Assert.False(copy.Full);
        Assert.Same(bytes, _files.Files[There.DocumentId]);
        Assert.Empty(await _backups.ListAsync());
    }

    [Fact]
    public async Task AFileThatChangedSinceItWasReadKeepsWhatItGained()
    {
        // The emulator saved again while the two were on screen: the copy goes on top of that.
        var changed = File((495, 9), (16, 5), (150, 70));
        _files.Files[There.DocumentId] = changed;
        var copy = await CopyAsync(new SlotSummary(0, 0, 25, null, false, true));
        Assert.Equal(new SlotRef(0, 2), copy.Landed);
        Assert.Equal([16, 150, 25], Boxed(_files.Files[There.DocumentId]));
    }

    [Fact]
    public async Task ASaveOpenInTheAppShowsTheArrivalAndItsNextEditKeepsIt()
    {
        await _sessions.OpenAsync(new PickedDocument(There.DocumentId, "Black"));
        await CopyAsync(new SlotSummary(0, 0, 25, null, false, true));

        Assert.Equal([16, 25], Species(_sessions.Current!.Snapshot, 0));
        Assert.Equal([16, 25], Species(_sessions.CurrentSession!.Snapshot, 0));
        Assert.True(_sessions.Current.Snapshot.OriginalBytes.Span.SequenceEqual(_files.Files[There.DocumentId]));

        // An edit that names no slot: on the game as it was opened, it would write the arrival away.
        var open = _sessions.CurrentSession!;
        open.ReleaseSlot(0, 0);
        var writer = new SafeSaveWriter(_engine, _backups, _files);
        await writer.WriteAsync(There.DocumentId, _sessions.Current.Snapshot, open.Serialize());
        Assert.Equal([25], Boxed(_files.Files[There.DocumentId]));
    }

    [Fact]
    public async Task AWrittenSaveThatCannotBeLoadedAgainIsSaidToBeWritten()
    {
        var moody = new MoodyEngine(_engine);
        var sessions = new SaveSessionService(_files, moody);
        var copier = new SaveCopier(_files, new SafeSaveWriter(_engine, _backups, _files), _engine, sessions);
        await sessions.OpenAsync(new PickedDocument(There.DocumentId, "Black"));
        moody.Refuses = true;
        using var here = await _copier.OpenAsync(Here);
        var mon = here.ExportSlot(0, 0);
        await Assert.ThrowsAsync<SaveAlreadyWrittenException>(() => copier.CopyAsync(mon.Data, mon.Format, "Pikachu", There));
        Assert.Equal([16, 25], Boxed(_files.Files[There.DocumentId]));
        Assert.Null(sessions.Current); // it is not shown as it was before
    }

    public static TheoryData<string, string> Hacks => new()
    {
        { "thor/retroarch/mGBA/Radical-red-champ.sav", "Radical Red" }, { "thor/retroarch/mGBA/Pokémon Unbound (v2.1.1.1).srm", "Unbound" },
        { "romhacks/boundless-black-2-issue98.sav", "Boundless Black 2" }, { "romhacks/quetzal-9.1.sav", "Quetzal" },
        { "romhacks/recharged-yellow.sav", "Recharged Yellow" }, { "boxes-empty/soulgold-1.2.srm", "Soul Gold" },
        { "romhacks/lazarus.sav", "Lazarus" }, { "romhacks/heart-and-soul.sav", "Heart and Soul" },
        { "romhacks/batch-2026-11-12/loose/Pokemon Fire Red Extended 3.5.3.sav", "Fire Red Extended" },
        { "romhacks/batch-2026-11-12/saves/saves/Pokemon - Elite Redux.sav", "Elite Redux" },
        { "romhacks/batch-2026-11-12/saves/saves/Pokemon - Exceeded.sav", "Exceeded" },
        { "thor/nds/Pokemon - Platinum Version (Europe).sav", "Pokémon Platinum" }, { "thor/retroarch/mGBA/Pokemon Fire Red.sav", "Pokémon FireRed" },
    };

    /// <summary>Every engine: one more of a Pokémon in the other file, and nobody else moved.</summary>
    [Theory]
    [MemberData(nameof(Hacks))]
    public async Task AnyGamesPokemonReachesAnotherFileOfThatGame(string file, string label)
    {
        if (CfruPk3ConversionTests.TestData(file) is not { } bytes) return;
        var (here, there) = (Save("content://a", label), Save("content://b", label));
        (_files.Files[here.DocumentId], _files.Files[there.DocumentId]) = (bytes, bytes);
        using var first = await _copier.OpenAsync(here);
        var mons = SaveRosters.Read(first);
        var mon = mons.First(m => !m.InTeam || mons.All(other => other.InTeam));
        var export = first.ExportSlot(mon.Slot.Box, mon.Slot.Slot);

        var copy = await _copier.CopyAsync(export.Data, export.Format, "It", there);

        Assert.NotNull(copy.Landed);
        Assert.Equal(bytes, _files.Files[here.DocumentId]);
        using var second = await _copier.OpenAsync(there);
        var meeting = SaveMatch.Meet(mons, SaveRosters.Read(second), SaveRosters.SameFamily);
        Assert.Empty(meeting.OnlyInFirst);
        var twin = Assert.Single(meeting.OnlyInSecond);
        Assert.Equal((copy.Landed.Value.Box, copy.Landed.Value.Slot, mon.Slot.Species), (twin.Slot.Box, twin.Slot.Slot, twin.Slot.Species));
        Assert.Equal(first.ReadEntity(mon.Slot.Box, mon.Slot.Slot).Level, second.ReadEntity(twin.Slot.Box, twin.Slot.Slot).Level);
        Assert.Equal(bytes, (await _backups.ReadAsync(Assert.Single(await _backups.ListAsync()).BackupId)).ToArray());
    }

    private async Task<SaveCopy> CopyAsync(SlotSummary from)
    {
        using var here = await _copier.OpenAsync(Here);
        var mon = here.ExportSlot(from.Box, from.Slot);
        return await _copier.CopyAsync(mon.Data, mon.Format, here.ReadEntity(from.Box, from.Slot).SpeciesName, There);
    }

    private async Task<SaveMeeting> MeetAsync()
    {
        using var here = await _copier.OpenAsync(Here);
        using var there = await _copier.OpenAsync(There);
        return SaveMatch.Meet(SaveRosters.Read(here), SaveRosters.Read(there), SaveRosters.SameFamily);
    }

    private int[] Boxed(byte[] file) => Species(file, 0);
    private int[] Team(byte[] file) => Species(file, -1);

    private int[] Species(byte[] file, int box)
    {
        using var session = _engine.OpenSession(file, "Black");
        return Species(session.Snapshot, box);
    }

    private static int[] Species(SaveSnapshot snapshot, int box) => [.. snapshot.Slots.Where(slot => slot.Box == box && slot.Species is > 0).Select(slot => slot.Species!.Value)];

    private static DetectedSave Save(string id, string label) => new(id, "a.sav", label, MelonDS, false, null, 5);

    /// <summary>A Black save: the first one leads the team, the others stand in box 1. The same species is the same Pokémon in every file.</summary>
    private static byte[] File(params (ushort Species, byte Level)[] mons)
    {
        var save = (SAV5BW)BlankSaveFile.Get(GameVersion.B, "ASH", LanguageID.English);
        if (mons.Length > 0) save.SetPartySlotAtIndex(Mon(save, mons[0].Species, mons[0].Level), 0, EntityImportSettings.None);
        for (var i = 1; i < mons.Length; i++) save.SetBoxSlotAtIndex(Mon(save, mons[i].Species, mons[i].Level), 0, i - 1, EntityImportSettings.None);
        return save.Write().ToArray();
    }

    private static PKM Mon(SaveFile save, ushort species, byte level)
    {
        var mon = save.BlankPKM;
        (mon.Species, mon.CurrentLevel, mon.OriginalTrainerName, mon.TID16, mon.Move1, mon.Language, mon.PID) =
            (species, level, save.OT, save.TID16, 33, (int)LanguageID.English, 0x51A0_0000u + species);
        mon.Nickname = SpeciesName.GetSpeciesNameGeneration(species, (int)LanguageID.English, save.Generation);
        mon.RefreshChecksum();
        return mon;
    }

    private sealed class MemoryAccess : ISaveFileAccess
    {
        public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(string documentId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ReadOnlyMemory<byte>>(Files[documentId].ToArray());
        public ValueTask WriteAtomicallyAsync(string documentId, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
        {
            Files[documentId] = bytes.ToArray();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Opens saves until it is told not to.</summary>
    private sealed class MoodyEngine(ISaveEngine inner) : ISaveEngine
    {
        public bool Refuses { get; set; }
        public ISaveEngineSession OpenSession(ReadOnlyMemory<byte> bytes, string? displayName = null) =>
            Refuses ? throw new InvalidDataException("No.") : inner.OpenSession(bytes, displayName);
        public SaveSnapshot Open(ReadOnlyMemory<byte> bytes, string? displayName = null) => inner.Open(bytes, displayName);
        public bool Validate(ReadOnlyMemory<byte> bytes) => inner.Validate(bytes);
        public SaveDescription? TryDescribe(ReadOnlyMemory<byte> bytes, string? displayName = null) => inner.TryDescribe(bytes, displayName);
        public BankEntryInfo? TryDescribeEntity(byte[] bytes, string sourceName, string? format = null) => inner.TryDescribeEntity(bytes, sourceName, format);
        public ISaveEngineSession? OpenEntitySession(byte[] entityBytes, string? displayName = null, string? format = null) => inner.OpenEntitySession(entityBytes, displayName, format);
        public ISaveEngineSession OpenBlankSession(int generation, string? displayName = null) => inner.OpenBlankSession(generation, displayName);
    }
}
