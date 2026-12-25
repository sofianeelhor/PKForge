using PKForge.Domain;
using PKForge.Infrastructure;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>What a game's card relies on: read only, the saves of one game, its restore points and their days.</summary>
public sealed class GameCardRulesTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 14, 0, 0, TimeSpan.FromHours(1));
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pkforge-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    // ── Read only ───────────────────────────────────────────────────────────

    private static SaveSnapshot Snap(byte[] bytes) => new("PKM Test", 4, bytes, [], "test.sav");

    private (SafeSaveWriter Writer, JsonSaveIdentityStore Identities, FakeFiles Files) Writing(LayoutRisk? risk = null)
    {
        var identities = new JsonSaveIdentityStore(Path.Combine(_root, "identities.json"));
        var files = new FakeFiles([1]);
        return (new SafeSaveWriter(new FakeEngine(risk), new FileBackupService(Path.Combine(_root, "points")), files, identities), identities, files);
    }

    [Fact]
    public async Task ALockedSaveIsNeverWrittenButCanGoBack()
    {
        Directory.CreateDirectory(_root);
        var (writer, identities, files) = Writing();
        identities.Set(new SaveIdentity("doc", Locked: true));

        Assert.Equal(SaveAccessKind.Locked, writer.AccessOf("doc", Snap([1])).Kind);
        var refusal = await Assert.ThrowsAsync<UnsafeSaveWriteException>(() => writer.WriteAsync("doc", Snap([1]), new byte[] { 2 }).AsTask());
        Assert.False(refusal.RequiresConfirmation); // not the ROM hack question
        Assert.Equal(0, files.Writes);

        // Going back to a restore point is the way out of a mistake: it stays open.
        await writer.WriteScopedAsync("doc", Snap([1]), new byte[] { 2 }, WriteScope.Everything);
        Assert.Equal(1, files.Writes);

        identities.Set(identities.Get("doc")! with { Locked = false });
        Assert.Null(writer.WhyWritesAreRefused("doc", Snap([1])));
        await writer.WriteAsync("doc", Snap([2]), new byte[] { 3 });
        Assert.Equal(2, files.Writes);
    }

    [Fact]
    public void WhatCantBeLiftedIsToldBeforeWhatCan()
    {
        Directory.CreateDirectory(_root);
        var (writer, identities, _) = Writing(new LayoutRisk(LayoutRiskKind.SuspectedHack, "Odd species."));
        Assert.Equal(new SaveAccess(SaveAccessKind.SuspectedHack, "Odd species."), writer.AccessOf("doc", Snap([1])));

        identities.Set(new SaveIdentity("doc", Locked: true));
        Assert.Equal(SaveAccessKind.Locked, writer.AccessOf("doc", Snap([1])).Kind);

        writer.ConfirmLayoutRisk("doc");
        identities.Set(identities.Get("doc")! with { Locked = false });
        Assert.Equal(SaveAccessKind.Open, writer.AccessOf("doc", Snap([1])).Kind);
        // Withdrawn, it is read only again without the other lock.
        writer.RevokeLayoutRisk("doc");
        Assert.Equal(SaveAccessKind.SuspectedHack, writer.AccessOf("doc", Snap([1])).Kind);

        identities.Set(new SaveIdentity("doc", GameChoiceId: "hack-cfru", Locked: true));
        var access = writer.AccessOf("doc", Snap([1]));
        Assert.Equal(SaveAccessKind.NoEngine, access.Kind);
        Assert.True(access.ForGood);
    }

    [Fact]
    public void ALayoutThatWouldBreakIsReadOnlyWhateverThePlayerSet()
    {
        Directory.CreateDirectory(_root);
        var (writer, identities, _) = Writing(new LayoutRisk(LayoutRiskKind.CorruptingLayout, "Larger blocks."));
        identities.Set(new SaveIdentity("doc", AcceptedHackRisk: true, Locked: true));
        Assert.Equal(new SaveAccess(SaveAccessKind.Corrupting, "Larger blocks."), writer.AccessOf("doc", Snap([1])));
    }

    [Fact]
    public void AReasonThatFollowsAColonStartsASentenceInARefusal()
    {
        Directory.CreateDirectory(_root);
        var (writer, identities, _) = Writing(new LayoutRisk(LayoutRiskKind.CorruptingLayout, "it looks like a ROM hack.", "Section 3 is larger."));
        Assert.Equal("It looks like a ROM hack. Nothing was written.", writer.WhyWritesAreRefused("doc", Snap([1])));
        identities.Set(new SaveIdentity("doc", GameChoiceId: "hack-cfru"));
        Assert.Equal("PKForge can show this ROM hack but can't edit it. Nothing was written.", writer.WhyWritesAreRefused("doc", Snap([1])));
    }

    [Fact]
    public void TheLockIsKeptAndAnOlderFileHasNone()
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, "identities.json");
        new JsonSaveIdentityStore(path).Set(new SaveIdentity("doc", Locked: true));
        var kept = new JsonSaveIdentityStore(path).Get("doc");
        Assert.True(kept?.Locked);
        Assert.False(kept!.IsEmpty);
        Assert.True(SaveIdentityResolver.Resolve(SaveIdentityRules.Guess("Platinum", 4, "p.sav", null, "p"), kept).IsLocked);

        File.WriteAllText(path, File.ReadAllText(path).Replace("\"Locked\": true", "\"Hidden\": true").Replace("\"Locked\":true", "\"Hidden\":true"));
        Assert.False(new JsonSaveIdentityStore(path).Get("doc")?.Locked ?? false);
    }

    // ── Which game ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Lazarus")]
    [InlineData("Perfect Emerald")]
    public void AHackKnownByNameKeepsItWhenItIsTheOnlyAnswer(string game)
    {
        var guess = SaveIdentityRules.Guess(game, 3, "x.sav", null, "x");
        var only = Assert.Single(SaveIdentityRules.ChoicesFor(guess.Family, guess.Label));
        Assert.Equal($"Pokémon {game}", only.Label);
        var resolved = SaveIdentityResolver.Resolve(guess, new SaveIdentity("doc", GameChoiceId: only.Id));
        Assert.Equal($"Pokémon {game}", resolved.DisplayName);
        Assert.Equal(guess.ArtLabel, resolved.ArtLabel);
    }

    [Fact]
    public void AnUntoldPairIsAskedInAFewWords() =>
        Assert.Equal("FireRed or LeafGreen?", SaveIdentityRules.EditionQuestion(SaveIdentityRules.Guess("FireRed / LeafGreen", 3, "x.sav", null, "x")));

    // ── The saves of a game ─────────────────────────────────────────────────

    private static DetectedSave Save(string id, string trainer, int days, string game = "Platinum", bool copy = false, int trainerId = 1, int generation = 4) =>
        new(id, id + ".sav", game, EmulatorKind.MelonDS, false, Now.AddDays(-days), generation, trainer, "1:00:00", IsCopy: copy, TrainerId: trainerId);

    [Fact]
    public void TheSavesOfAGameStartWithItsOwn()
    {
        DetectedSave[] saves =
        [
            Save("a", "Lucas", 3), Save("b", "Dawn", 1), Save("c", "Sam", 9), Save("a-old", "Lucas", 20, copy: true),
            Save("x", "Lucas", 0, "Black"), Save("y", "Lucas", 0, generation: 5),
        ];
        var entries = SaveLibrary.Build(saves, Now, kind => kind.ToString());

        var ofA = SaveLibrary.OfGame(entries, saves[0]);
        Assert.Equal(["a", "b", "c"], ofA.Select(group => group.Lead.Save.DocumentId));
        Assert.Equal("a-old", Assert.Single(ofA[0].Versions).Save.DocumentId);
        // An older copy's card is its playthrough's.
        Assert.Equal("a", SaveLibrary.OfGame(entries, saves[3])[0].Lead.Save.DocumentId);
        Assert.Equal(["b", "a", "c"], SaveLibrary.OfGame(entries, saves[1]).Select(group => group.Lead.Save.DocumentId));
        Assert.Single(SaveLibrary.OfGame(entries, saves[4]));
    }

    // ── Restore points ──────────────────────────────────────────────────────

    private static BackupInfo Point(string id, DateTimeOffset made, bool kept = false, string? document = "doc") =>
        new(id, made, "sha", "save", "f", 4, 1, "Edit", document, kept);

    [Fact]
    public async Task ASnapshotNeverCostsAnOrdinaryPoint()
    {
        var service = new FileBackupService(_root, maxVersions: 2);
        for (byte i = 1; i <= 2; i++)
        {
            await service.CreateAsync(Snap([i]), $"Edit {i}", "doc");
            await Task.Delay(5); // ids are timestamps
        }
        await service.CreatePinnedAsync(Snap([9]), "Snapshot: before the League", "doc");
        var kept = await service.ListAsync();
        Assert.Equal(3, kept.Count);
        Assert.True(kept.Single(point => point.ChangeDescription == "Snapshot: before the League").Pinned);
    }

    [Fact]
    public void LettingAnOldPointGoIsToldWhenItGoesAtOnce()
    {
        var kept = Point("kept", Now.AddDays(-30), kept: true);
        List<BackupInfo> points = [.. Enumerable.Range(0, RestorePoints.Allowance).Select(i => Point($"p{i}", Now.AddHours(-i)))];
        Assert.True(RestorePoints.GoesAtOnce([.. points, kept], kept));
        Assert.False(RestorePoints.GoesAtOnce([.. points.Skip(1), kept], kept));
        // Other saves' points and kept ones take no place here; a newer point stays among the newest.
        Assert.False(RestorePoints.GoesAtOnce([.. points.Skip(1), Point("other", Now, document: "else"), Point("k", Now, kept: true), kept], kept));
        Assert.False(RestorePoints.GoesAtOnce(points, Point("new", Now.AddMinutes(1), kept: true)));
        Assert.False(RestorePoints.GoesAtOnce(points, points[^1]));
    }

    [Theory]
    [InlineData(0, "Today")]
    [InlineData(1, "Yesterday")]
    [InlineData(4, "Dec 20")]
    [InlineData(400, "Nov 19, 2025")]
    public void ADayIsNamedAsThePlayerWould(int ago, string name) => Assert.Equal(name, RestorePoints.Day(Now.AddDays(-ago), Now));

    [Fact]
    public void ThePackedBladesAreTheNewestAndEveryKeptOne()
    {
        List<BackupInfo> points = [.. Enumerable.Range(0, 40).Select(i => Point($"p{i}", Now.AddHours(-i), kept: i is 35 or 39))];
        var packed = RestoreBlades.Packed(points);
        Assert.Equal(RestoreBlades.Most, packed.Count);
        Assert.Equal(Enumerable.Range(0, 26).Append(35).Append(39), packed);
        Assert.Equal([0, 1, 2], RestoreBlades.Packed([.. points.Take(3)]));
    }

    [Fact]
    public void ADayIsPartedFromTheNextWhileThereIsRoom()
    {
        List<BackupInfo> points = [Point("a", Now), Point("b", Now.AddHours(-1)), Point("c", Now.AddDays(-1)), Point("d", Now.AddDays(-2))];
        Assert.Equal([0f, 2, 5, 8], RestoreBlades.Offsets(points, [0, 1, 2, 3], Now.Offset));
        List<BackupInfo> many = [.. Enumerable.Range(0, 28).Select(i => Point($"p{i}", Now.AddDays(-i)))];
        Assert.True(RestoreBlades.Offsets(many, RestoreBlades.Packed(many), Now.Offset)[^1] + 2 <= RestoreBlades.Widest);
    }

    [Fact]
    public void LAndRGoFromDayToDay()
    {
        List<BackupInfo> points = [Point("a", Now), Point("b", Now.AddHours(-1)), Point("c", Now.AddDays(-1)), Point("d", Now.AddDays(-1).AddHours(-1)), Point("e", Now.AddDays(-9))];
        var days = RestoreBlades.Days(points, [0, 1, 2, 3, 4], Now);
        Assert.Equal(["Today", "Yesterday", "Dec 15"], days.Select(day => day.Name));
        Assert.Equal(2, RestoreBlades.Turn(days, 1, 1));
        Assert.Equal(4, RestoreBlades.Turn(days, 4, 1));
        Assert.Equal(2, RestoreBlades.Turn(days, 3, -1)); // its own first one before
        Assert.Equal(0, RestoreBlades.Turn(days, 2, -1));
        // Sifted, a day only has what is shown.
        Assert.Equal([3, 4], RestoreBlades.Days(points, [3, 4], Now).SelectMany(day => day.Points));
    }

    [Fact]
    public void WhenTheyDontAllFitTheOnesAroundTheOpenOneAreSpread()
    {
        Assert.Equal((0, 30), RestoreBlades.Window(30, 12, 59));
        Assert.Equal((0, 59), RestoreBlades.Window(90, 3, 59));
        Assert.Equal((31, 59), RestoreBlades.Window(90, 88, 59));
        Assert.Equal((21, 59), RestoreBlades.Window(90, 50, 59));
    }

    // ── What changed, in two words ──────────────────────────────────────────

    [Fact]
    public void WhatChangedIsToldByWhoItIsAbout()
    {
        static string Name(int species) => species switch { 4 => "Charmander", 5 => "Charmeleon", 25 => "Pikachu", _ => "?" };
        static JournalState State(uint money, params JournalMon[] roster) => new(money, 60, 1, 1, null, roster);
        var facts = SaveJournal.Diff(
            State(100, new JournalMon("a", 4, 0, 15, "Flamey", null)),
            State(900, new JournalMon("a", 5, 0, 16, "Flamey", null), new JournalMon("b", 25, 0, 5, null, null)), Name);
        Assert.Equal("Pikachu and 1 more", SaveJournal.Headline(facts));
        Assert.Equal("Money", SaveJournal.Headline(SaveJournal.Diff(State(1), State(2), Name)));
        Assert.Equal("Nothing", SaveJournal.Headline([]));
    }

    [Fact]
    public void ALanguageIsToldInWords()
    {
        Assert.Equal("French", SaveLanguages.NameOf("FR"));
        Assert.Null(SaveLanguages.NameOf(null));
        Assert.Null(SaveLanguages.NameOf("XX"));
    }

    private sealed class FakeFiles(byte[] held) : ISaveFileAccess
    {
        private byte[] _held = held;
        public int Writes { get; private set; }
        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(string documentId, CancellationToken cancellationToken = default) => new(_held);
        public ValueTask WriteAtomicallyAsync(string documentId, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
        {
            Writes++;
            _held = bytes.ToArray();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeEngine(LayoutRisk? risk) : ISaveEngine
    {
        public LayoutRisk? AssessLayoutRisk(ReadOnlyMemory<byte> bytes) => risk;
        public bool Validate(ReadOnlyMemory<byte> bytes) => true;
        public SaveSnapshot Open(ReadOnlyMemory<byte> bytes, string? displayName = null) => throw new NotSupportedException();
        public ISaveEngineSession OpenSession(ReadOnlyMemory<byte> bytes, string? displayName = null) => throw new NotSupportedException();
        public ReadOnlyMemory<byte> Serialize(SaveSnapshot snapshot) => throw new NotSupportedException();
        public SaveDescription? TryDescribe(ReadOnlyMemory<byte> bytes, string? displayName = null) => throw new NotSupportedException();
        public BankEntryInfo? TryDescribeEntity(byte[] bytes, string sourceName, string? format = null) => throw new NotSupportedException();
        public ISaveEngineSession? OpenEntitySession(byte[] entityBytes, string? displayName = null, string? format = null) => throw new NotSupportedException();
        public ISaveEngineSession OpenBlankSession(int generation, string? displayName = null) => throw new NotSupportedException();
    }
}
