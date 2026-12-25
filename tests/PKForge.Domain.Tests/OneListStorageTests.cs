using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>
/// Let's Go shows its party twice, in the party and in the boxes that hold it: one Pokémon is
/// marked once, counted once, and followed when the boxes close up behind another.
/// </summary>
public sealed class OneListStorageTests
{
    /// <summary>One box holding five; the second and the fourth are the party's two members.</summary>
    private static readonly SlotSummary[] Slots =
    [
        .. Enumerable.Range(0, 25).Select(slot => Row(0, slot, slot < 5 ? 10 + slot : null, slot switch { 1 => new SlotRef(-1, 0), 3 => new SlotRef(-1, 1), _ => null })),
        .. Enumerable.Range(0, 6).Select(slot => Row(-1, slot, slot switch { 0 => 11, 1 => 13, _ => null }, slot switch { 0 => new SlotRef(0, 1), 1 => new SlotRef(0, 3), _ => null })),
    ];

    private static SlotSummary Row(int box, int slot, int? species, SlotRef? also) => new(box, slot, species, null, false, true) { Also = also };

    private static StorageMarks Marks()
    {
        var marks = new StorageMarks();
        marks.Know(Slots);
        return marks;
    }

    [Fact]
    public void Each_one_counts_once() => Assert.Equal([10, 11, 12, 13, 14], Slots.Once().Where(s => s.Species is not null).Select(s => s.Species!.Value));

    [Fact]
    public void A_member_is_marked_once_and_shows_in_both_places()
    {
        var marks = Marks();
        Assert.True(marks.Toggle(Slots, -1, 0));
        Assert.True(marks.Contains(0, 1));
        Assert.True(marks.Contains(-1, 0));
        Assert.Equal(1, marks.Count);
        Assert.Equal([(-1, 0), (0, 1)], marks.Shown);
        // Unmarked from the other place, it is unmarked.
        Assert.True(marks.Toggle(Slots, 0, 1));
        Assert.Equal(0, marks.Count);
        Assert.False(marks.Contains(-1, 0));
    }

    [Fact]
    public void Marking_a_box_leaves_the_party_out()
    {
        var marks = Marks();
        Assert.True(marks.TogglePage(Slots, 0));
        Assert.Equal([(0, 0), (0, 2), (0, 4)], marks.Ordered);
        Assert.False(marks.TogglePage(Slots, 0));
        Assert.Equal(0, marks.Count);
        marks.MarkAllBoxes(Slots);
        Assert.Equal(3, marks.Count);
        marks.InvertPage(Slots, 0);
        Assert.Equal(0, marks.Count);
        marks.MarkBoxes(Slots, [0]);
        Assert.Equal(3, marks.Count);
    }

    [Fact]
    public void Marking_the_party_page_marks_its_members_only_once()
    {
        var marks = Marks();
        marks.Toggle(Slots, 0, 1);
        marks.MarkPage(Slots, -1);
        Assert.Equal(2, marks.Count);
        Assert.True(marks.IsPageFullyMarked(Slots, -1));
        marks.UnmarkPage(-1);
        Assert.Equal(0, marks.Count);
    }

    [Fact]
    public void Marks_follow_their_Pokemon_when_the_boxes_close_up()
    {
        var marks = Marks();
        marks.Toggle(Slots, 0, 0); // leaves
        marks.Toggle(Slots, 0, 4); // stays, and moves up
        marks.Toggle(Slots, -1, 1); // stays in the party
        var staying = marks.Staying([(0, 0)]);
        Assert.Equal(2, staying.Count);

        var packing = new ListPacking(Enumerable.Range(1, 4).ToDictionary(slot => new SlotRef(0, slot), slot => new SlotRef(0, slot - 1)));
        marks.Know([Row(-1, 1, 13, new SlotRef(0, 2)), Row(0, 2, 13, new SlotRef(-1, 1))]);
        marks.Resume(staying, packing);
        Assert.Equal([(-1, 1), (0, 3)], marks.Ordered);
        Assert.True(marks.Contains(0, 2));
    }

    [Fact]
    public void Releasing_a_member_by_either_place_forgets_its_mark()
    {
        var marks = Marks();
        marks.Toggle(Slots, 0, 1);
        Assert.Empty(marks.Staying([(-1, 0)]));
    }

    [Fact]
    public void The_place_nobody_moved_from_is_its_own_answer()
    {
        Assert.False(ListPacking.None.Moved);
        Assert.Equal(new SlotRef(3, 4), ListPacking.None.Of(new SlotRef(3, 4)));
    }
}
