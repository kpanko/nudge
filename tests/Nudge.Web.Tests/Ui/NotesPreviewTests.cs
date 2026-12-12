using Nudge.Web.Components;

namespace Nudge.Web.Tests.Ui;

/// <summary>An item's notes as the one plain line shown under its
/// title in a list.</summary>
public sealed class NotesPreviewTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t\n")]
    [InlineData("---\n***")]
    [InlineData("```\n```")]
    [InlineData("> ---")]
    [InlineData("> ```\n> ```")]
    [InlineData("- - -")]
    public void NoText_ShowsNothing(string? notes)
    {
        Assert.Null(NotesPreview.Of(notes));
    }

    [Theory]
    [InlineData("Plain words.", "Plain words.")]
    [InlineData("First line\nsecond line", "First line second line")]
    [InlineData("One\r\n\r\nTwo", "One Two")]
    [InlineData("  lots   of\tspace  ", "lots of space")]
    [InlineData("# Heading\nbody", "Heading body")]
    [InlineData("### Small heading", "Small heading")]
    [InlineData("- milk\n- eggs", "milk eggs")]
    [InlineData("* one\n+ two", "one two")]
    [InlineData("1. first\n2) second", "first second")]
    [InlineData("- [ ] open\n- [x] done", "open done")]
    [InlineData("> quoted\n> > deeper", "quoted deeper")]
    [InlineData("**bold** and __bold__", "bold and bold")]
    [InlineData("*soft* and _soft_", "soft and soft")]
    [InlineData("~~gone~~ kept", "gone kept")]
    [InlineData("run `dotnet test` now", "run dotnet test now")]
    [InlineData("see [the guide](https://example.test/g)", "see the guide")]
    [InlineData("![a fern](https://example.test/f.png)", "a fern")]
    [InlineData("<https://example.test/x>", "https://example.test/x")]
    [InlineData("[guide](https://example.test/a_(b))", "guide")]
    [InlineData("[guide](https://example.test/a_(b_(c))) ok", "guide ok")]
    [InlineData("![f](https://example.test/a_(b_(c)).png)", "f")]
    [InlineData("![fern](https://example.test/f_(1).png) ok", "fern ok")]
    [InlineData("[t](https://example.test \"Title\")", "t")]
    [InlineData("run `__init__` now", "run __init__ now")]
    [InlineData("**bold** `*kept*` _soft_", "bold *kept* soft")]
    [InlineData("```milk```", "milk")]
    [InlineData("`[guide](https://example.test)`", "[guide](https://example.test)")]
    [InlineData("**bold `code` bold**", "bold code bold")]
    [InlineData("```cs\nvar x = 1;\n```", "var x = 1;")]
    [InlineData("Low beam = 9006 (high = 9005).", "Low beam = 9006 (high = 9005).")]
    public void Markdown_IsTakenOut(
        string notes,
        string expected)
    {
        Assert.Equal(expected, NotesPreview.Of(notes));
    }

    [Theory]
    [InlineData("rename snake_case_name here")]
    [InlineData("2 * 3 * 4 = 24")]
    [InlineData("a_b and c_d")]
    [InlineData("price is 5*")]
    public void LoneMarks_AreKept(string notes)
    {
        Assert.Equal(notes, NotesPreview.Of(notes));
    }

    [Fact]
    public void LongNotes_AreCutShort()
    {
        var notes = string.Join(' ', Enumerable.Repeat("word", 100));

        var preview = NotesPreview.Of(notes)!;

        Assert.True(preview.Length <= NotesPreview.MaxLength + 1);
        Assert.EndsWith("…", preview);
        Assert.StartsWith("word word", preview);
    }

    [Theory]
    [InlineData(199)]
    [InlineData(198)]
    public void Cut_NeverSplitsACharacter(int letters)
    {
        var notes = new string('a', letters) + "\U0001F600more";

        var preview = NotesPreview.Of(notes)!;

        Assert.EndsWith("\u2026", preview);
        var body = preview[..^1];
        Assert.False(char.IsHighSurrogate(body[^1]), "a half character");
    }

    [Fact]
    public void MarkersInTheNotes_AreDropped()
    {
        Assert.Equal("a7b c", NotesPreview.Of("a\uE0007\uE001b `c`"));
    }

    [Fact]
    public void ShortNotes_AreNotCut()
    {
        var notes = new string('a', NotesPreview.MaxLength);

        Assert.Equal(notes, NotesPreview.Of(notes));
    }
}
