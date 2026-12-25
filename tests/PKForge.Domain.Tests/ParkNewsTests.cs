using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The park's news: a week of it, and the pieces the player keeps.</summary>
public sealed class ParkNewsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 18, 0, 0, TimeSpan.Zero);

    private static ParkNewsItem News(string id, double daysAgo, bool kept = false) =>
        new(id, Now - TimeSpan.FromDays(daysAgo), $"Story {id}", [], Kept: kept);

    [Fact]
    public void A_week_later_only_the_kept_news_is_left()
    {
        var book = ParkNews.Add([], [News("old", 8), News("kept", 9, kept: true), News("new", 1)], Now);
        Assert.Equal(["new", "kept"], book.Select(n => n.Id));
    }

    [Fact]
    public void The_same_news_comes_once_and_stays_kept()
    {
        var book = ParkNews.Add([News("a", 1, kept: true)], [News("a", 1), News("b", 2)], Now);
        Assert.Equal(2, book.Length);
        Assert.True(book.Single(n => n.Id == "a").Kept);
    }

    [Fact]
    public void Keeping_a_journal_moment_brings_it_into_the_book_and_letting_it_go_lets_the_week_take_it()
    {
        var moment = News("journal", 2);
        var book = ParkNews.Keep([], moment, kept: true, Now);
        Assert.Equal(["journal"], ParkNews.KeptOnes(book).Select(n => n.Id));
        book = ParkNews.Keep(book, moment, kept: false, Now + TimeSpan.FromDays(6));
        Assert.Empty(ParkNews.KeptOnes(book));
        Assert.Empty(ParkNews.Add(book, [], Now + TimeSpan.FromDays(6)));
    }

    [Fact]
    public void The_week_mixes_the_book_and_the_journal_newest_first_each_once()
    {
        var week = ParkNews.ThisWeek([News("a", 1), News("b", 3)], [News("b", 3), News("c", 2), News("gone", 10)], Now);
        Assert.Equal(["a", "c", "b"], week.Select(n => n.Id));
    }

    [Theory]
    [InlineData(10, 9, "Today")]
    [InlineData(9, 22, "Yesterday")]
    [InlineData(7, 12, "Monday")]
    [InlineData(1, 12, "December 1")]
    public void News_is_filed_under_its_day(int day, int hour, string expected) =>
        Assert.Equal(expected, ParkNews.Day(new DateTime(2026, 12, day, hour, 0, 0), new DateTime(2026, 12, 10, 18, 0, 0)));
}
