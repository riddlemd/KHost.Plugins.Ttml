using KHost.Abstractions.Models;
using static KHost.Plugins.Ttml.Tests.Ttml;

namespace KHost.Plugins.Ttml.Tests;

public sealed class TtmlLayoutTests
{
    private static TtmlDocument Lines(params (double Start, double End, string Text)[] lines)
        => new([.. lines.Select(l => new TtmlLine([new LyricSyllable(l.Start, l.End, l.Text)], null))], false);

    [Fact]
    public void NoLines_GiveNothing()
        => Assert.Null(TtmlLayout.Lay(new TtmlDocument([], false)));

    [Fact]
    public void EachRow_IsAPageOfItsOwn_AlternatingSlots()
    {
        var lyrics = TtmlLayout.Lay(Lines((10, 12, "a"), (13, 15, "b"), (16, 18, "c")))!;

        Assert.Equal(3, lyrics.Pages.Count);
        var tops = lyrics.Pages.Select(p => p.Lines[0].Position!.Y).ToList();
        Assert.NotEqual(tops[0], tops[1]);
        Assert.Equal(tops[0], tops[2]);
    }

    [Fact]
    public void ARow_AppearsEarly_ButNotBeforeItsSlotIsFree()
    {
        var lyrics = TtmlLayout.Lay(Lines((10, 12, "a"), (13, 15, "b"), (14, 16, "c")))!;

        Assert.Equal(10 - TtmlLayout.ShowAheadSeconds, lyrics.Pages[0].ShowFromSeconds, 6);
        // "c" would like to be up at 10, but its slot is "a"'s until a is done.
        Assert.Equal(lyrics.Pages[0].ShowUntilSeconds, lyrics.Pages[2].ShowFromSeconds, 6);
    }

    [Fact]
    public void ARow_StaysABeatAfterItsLastWord()
    {
        var lyrics = TtmlLayout.Lay(Lines((10, 12, "a"), (12.2, 14, "c"), (13, 15, "b")))!;

        Assert.Equal(12 + TtmlLayout.HoldSeconds, lyrics.Pages[0].ShowUntilSeconds, 6);
    }

    [Fact]
    public void TheFirstRow_NeverAppearsBeforeTheSongStarts()
    {
        var lyrics = TtmlLayout.Lay(Lines((1, 2, "a")))!;

        Assert.Equal(0, lyrics.Pages[0].ShowFromSeconds);
    }

    // The words' width depends on the display's fonts, so it is never guessed: the box runs the
    // width of the page inside its margins and the display centres the words in it.
    [Fact]
    public void ARow_IsCentredByAlignment_InAFullWidthBox()
    {
        var lyrics = TtmlLayout.Lay(Lines((1, 2, "hi"), (3, 4, "a much, much longer row of words")))!;

        Assert.Equal(new(0, 0, 640, 360), lyrics.Bounds);
        Assert.All(lyrics.Pages.Select(p => p.Lines[0]), line =>
        {
            Assert.Equal(LyricAlignment.Center, line.Alignment);
            Assert.Equal(20, line.Position!.X, 6);
            Assert.Equal(600, line.Position.Width, 6);
        });
    }

    [Fact]
    public void ALongRow_IsNoWiderThanTheBoundsLessItsMargins()
    {
        var lyrics = TtmlLayout.Lay(Lines((1, 2, new string('w', 400))))!;
        var box = lyrics.Pages[0].Lines[0].Position!;

        Assert.True(box.X >= 20);
        Assert.True(box.X + box.Width <= 620);
    }

    [Fact]
    public void ALongSilence_GetsACountIn_OnlyWhereItIsLongEnough()
    {
        var lyrics = TtmlLayout.Lay(Lines((2, 3, "a"), (4, 5, "b"), (30, 31, "c")))!;

        var bar = Assert.Single(lyrics.CountIns);
        Assert.Equal(27, bar.StartSeconds, 6);
        Assert.Equal(30, bar.EndSeconds, 6);
        Assert.Equal(3, bar.Steps);
    }

    [Fact]
    public void ALongOpening_GetsACountIn()
        => Assert.Single(TtmlLayout.Lay(Lines((20, 21, "a")))!.CountIns);

    [Fact]
    public void ARowWithNoSingingBefore_ButAnOverlap_GetsNoCountIn()
        => Assert.Empty(TtmlLayout.Lay(Lines((2, 40, "long"), (30, 31, "overlaps")))!.CountIns);

    [Fact]
    public void TheDuration_IsAMomentPastTheLastWord()
        => Assert.Equal(32, TtmlLayout.Lay(Lines((2, 3, "a"), (30, 31, "c")))!.DurationSeconds, 6);

    [Fact]
    public void RightToLeftLetters_FlagTheSong()
    {
        Assert.True(TtmlLayout.Lay(Lines((1, 2, "שלום")))!.IsRightToLeft);
        Assert.True(TtmlLayout.Lay(Lines((1, 2, "مرحبا")))!.IsRightToLeft);
        Assert.False(TtmlLayout.Lay(Lines((1, 2, "hello")))!.IsRightToLeft);
    }

    [Fact]
    public void TheSinger_GoesOnThePage()
    {
        var document = new TtmlDocument([new TtmlLine([new LyricSyllable(1, 2, "hi")], "Alice")], false);

        Assert.Equal("Alice", TtmlLayout.Lay(document)!.Pages[0].Voice);
    }

    [Fact]
    public void SyllablesCarryOver_WithTheirOwnSpacing()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="2s"><span begin="0s" end="1s">Hel</span><span begin="1s" end="2s">lo</span> <span begin="2s" end="3s">you</span></p></div>"""));

        var syllables = TtmlLayout.Lay(document)!.Pages[0].Lines[0].Syllables;

        Assert.Equal("Hello you", string.Concat(syllables.Select(s => s.Text)));
        Assert.Equal(3, syllables.Count);
    }

    [Fact]
    public void AnOverlappingDuet_StillGivesEveryRowAPage()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="4s" ttm:agent="v1">lead</p><p begin="1s" end="3s" ttm:agent="v2">echo</p></div>
            """, head: """<metadata><ttm:agent xml:id="v1"/><ttm:agent xml:id="v2"/></metadata>"""));

        var lyrics = TtmlLayout.Lay(document)!;

        Assert.Equal(2, lyrics.Pages.Count);
        Assert.Equal(["v1", "v2"], lyrics.Pages.Select(p => p.Voice));
    }
}
