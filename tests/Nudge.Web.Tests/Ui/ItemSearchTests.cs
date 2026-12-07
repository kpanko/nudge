using Nudge.Core;
using Nudge.Web.Components;

namespace Nudge.Web.Tests.Ui;

/// <summary>
/// The search's rules, on invented items: every word, in the title
/// or the notes, as part of a word, ignoring case in any script; open
/// items only; title matches first, then by due date and title; at
/// most fifty; matching projects by name; the matched words marked
/// in the title.
/// </summary>
public sealed class ItemSearchTests
{
    private static readonly DateOnly Day = new(2026, 12, 7);

    private static Item Open(
        string title,
        string notes = "",
        DateOnly? due = null)
    {
        var item = new Item(title)
        {
            State = ItemState.NextAction,
            Notes = notes,
        };
        if (due is { } date)
        {
            item.SetDue(date);
        }

        return item;
    }

    private static List<string> Titles(
        IEnumerable<Item> items,
        string query)
    {
        return ItemSearch.Find(items, [], query)
            .Items
            .Select(item => item.Title)
            .ToList();
    }

    [Fact]
    public void Words_SplitOnAnyWhiteSpace_EachOnce()
    {
        Assert.Equal(
            ["paint", "door"],
            ItemSearch.Words("  paint\tdoor\n PAINT "));
        Assert.Empty(ItemSearch.Words(" \t "));
        Assert.Empty(ItemSearch.Words(null));
    }

    [Fact]
    public void EveryWord_MustBeInTheTitleOrTheNotes()
    {
        var items = new[]
        {
            Open("Paint the door"),
            Open("Paint the fence"),
            Open("Sand it", notes: "Before we paint the door."),
            Open("Fix the door handle"),
        };

        Assert.Equal(
            ["Paint the door", "Sand it"],
            Titles(items, "door paint"));
    }

    [Fact]
    public void Words_MayBeSplitBetweenTitleAndNotes()
    {
        var items = new[] { Open("Paint the shed", notes: "Green, two coats") };

        Assert.Equal(["Paint the shed"], Titles(items, "shed green"));
    }

    [Fact]
    public void PartOfAWord_Matches_IgnoringCase()
    {
        var items = new[] { Open("Repaint the KITCHEN") };

        Assert.Equal(["Repaint the KITCHEN"], Titles(items, "PAINT kit"));
    }

    [Theory]
    [InlineData("café", "CAFÉ")]
    [InlineData("CAFÉ", "café")]
    [InlineData("Ölwechsel", "öL")]
    [InlineData("Σπίτι", "σΠΊ")]
    [InlineData("Дача", "даЧ")]
    public void Case_IsIgnored_BeyondAscii(
        string title,
        string query)
    {
        Assert.Equal([title], Titles([Open(title)], query));
    }

    [Fact]
    public void Accents_AreNotIgnored()
    {
        Assert.Empty(Titles([Open("Café")], "cafe"));
    }

    [Fact]
    public void NoWords_FindsNothing()
    {
        var items = new[] { Open("Paint the door") };

        Assert.Same(SearchResults.None, ItemSearch.Find(items, [], "  "));
    }

    [Fact]
    public void DoneAndDeleted_AreLeftOut()
    {
        var at = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var done = Open("Paint the done door");
        done.Complete(at, TimeZoneInfo.Utc);
        var deleted = Open("Paint the deleted door");
        deleted.Delete(at);
        var items = new[] { done, deleted, Open("Paint the open door") };

        Assert.Equal(["Paint the open door"], Titles(items, "paint"));
    }

    [Fact]
    public void Order_TitleMatchesFirst_ThenByDueDate_ThenByTitle()
    {
        var items = new[]
        {
            Open("Note, due first", notes: "paint", due: Day),
            Open("b undated paint"),
            Open("a undated paint"),
            Open("Paint later", due: Day.AddDays(3)),
            Open("Paint sooner", due: Day.AddDays(1)),
            Open("Note, undated", notes: "paint"),
        };

        Assert.Equal(
            [
                "Paint sooner",
                "Paint later",
                "a undated paint",
                "b undated paint",
                "Note, due first",
                "Note, undated",
            ],
            Titles(items, "paint"));
    }

    // A title with one of the words and notes with the other is found
    // by its notes: it comes after the titles that have them all.
    [Fact]
    public void TitleMatch_NeedsEveryWordInTheTitle()
    {
        var items = new[]
        {
            Open("Paint", notes: "the door", due: Day),
            Open("Door paint"),
        };

        Assert.Equal(["Door paint", "Paint"], Titles(items, "paint door"));
    }

    [Fact]
    public void AtMostFifty_AndSaysSo()
    {
        var items = Enumerable.Range(1, 51)
            .Select(i => Open($"Paint panel {i:D2}"))
            .ToList();

        var found = ItemSearch.Find(items, [], "paint");
        var fifty = ItemSearch.Find(items.Take(50), [], "paint");

        Assert.Equal(50, found.Items.Count);
        Assert.Equal("Paint panel 50", found.Items[^1].Title);
        Assert.True(found.Capped);
        Assert.Equal(50, fifty.Items.Count);
        Assert.False(fifty.Capped);
    }

    [Fact]
    public void Projects_MatchByName_InNameOrder_DeletedLeftOut()
    {
        var gone = new Project("Paint the old shed");
        gone.Delete(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero));
        var projects = new[]
        {
            new Project("Repaint the kitchen"),
            new Project("Garden"),
            new Project("paint the hall"),
            gone,
        };

        var found = ItemSearch.Find([], projects, "PAINT");

        Assert.Equal(
            ["paint the hall", "Repaint the kitchen"],
            found.Projects.Select(p => p.Name).ToList());
        Assert.Empty(found.Items);
    }

    [Fact]
    public void Highlight_MarksEveryMatch_MergingOverlaps()
    {
        var parts = ItemSearch.Highlight(
            "Paint, repaint the door",
            ["PAINT", "int", "door"]);

        Assert.Equal(
            [
                new TitlePart("Paint", true),
                new TitlePart(", re", false),
                new TitlePart("paint", true),
                new TitlePart(" the ", false),
                new TitlePart("door", true),
            ],
            parts);
    }

    [Fact]
    public void Highlight_WithNoMatch_IsTheTitle()
    {
        Assert.Equal(
            [new TitlePart("Sand it", false)],
            ItemSearch.Highlight("Sand it", ["paint"]));
    }

    [Fact]
    public void Highlight_BeyondAscii()
    {
        Assert.Equal(
            [new TitlePart("Le ", false), new TitlePart("CAFÉ", true)],
            ItemSearch.Highlight("Le CAFÉ", ["café"]));
    }
}
