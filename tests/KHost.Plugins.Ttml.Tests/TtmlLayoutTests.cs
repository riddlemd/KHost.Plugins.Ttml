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

    private static void AssertEveryRowStaysUntilItIsSung(TimedLyrics lyrics)
    {
        foreach (var page in lyrics.Pages)
        {
            var syllables = page.Lines.SelectMany(l => l.Syllables).ToList();
            var text = string.Concat(page.Lines[0].Syllables.Select(s => s.Text));

            Assert.True(page.ShowUntilSeconds >= syllables.Max(s => s.EndSeconds), $"'{text}' goes at {page.ShowUntilSeconds} before its last word ends at {syllables.Max(s => s.EndSeconds)}");
            Assert.True(page.ShowFromSeconds <= syllables.Min(s => s.StartSeconds), $"'{text}' appears at {page.ShowFromSeconds}, after its first word at {syllables.Min(s => s.StartSeconds)}");
        }

        AssertNoTwoPagesShareABox(lyrics);
    }

    private static void AssertNoTwoPagesShareABox(TimedLyrics lyrics)
    {
        foreach (var (a, i) in lyrics.Pages.Select((p, i) => (p, i)))
        foreach (var b in lyrics.Pages.Skip(i + 1))
        {
            if (a.ShowUntilSeconds <= b.ShowFromSeconds || b.ShowUntilSeconds <= a.ShowFromSeconds) continue;

            foreach (var boxA in a.Lines.Select(l => l.Position!))
            foreach (var boxB in b.Lines.Select(l => l.Position!))
                Assert.True(boxA.Y + boxA.Height <= boxB.Y || boxB.Y + boxB.Height <= boxA.Y, $"Pages at {a.ShowFromSeconds} and {b.ShowFromSeconds} overlap on screen");
        }

        Assert.All(lyrics.Pages.SelectMany(p => p.Lines).Select(l => l.Position!), box =>
            Assert.True(box.X >= 0 && box.Y >= 0 && box.X + box.Width <= lyrics.Bounds.Width && box.Y + box.Height <= lyrics.Bounds.Height));
    }

    // The row two before is still being sung when this one starts: the old layout took its slot
    // anyway and hid it mid-word.
    [Fact]
    public void InAnOverlappingDuet_NoRowGoesBeforeItsLastWord()
    {
        var lyrics = TtmlLayout.Lay(Lines((10, 17, "lead holds on"), (12, 14, "answer"), (15, 18, "next")))!;

        AssertEveryRowStaysUntilItIsSung(lyrics);
        Assert.Equal(3, lyrics.Pages.Count);
    }

    [Fact]
    public void ThreeSingersAtOnce_GetAThirdLane_AndTheScreenGoesBackToTwo()
    {
        var lyrics = TtmlLayout.Lay(Lines((10, 16, "one"), (11, 16, "two"), (12, 16, "three"), (20, 22, "four"), (23, 25, "five")))!;

        AssertEveryRowStaysUntilItIsSung(lyrics);
        var lanes = lyrics.Pages.Select(p => p.Lines[0].Position!.Y).ToList();
        Assert.Equal(3, lanes.Take(3).Distinct().Count());
        Assert.Equal([128.0, 184.0], lanes.Skip(3).Order());
    }

    // "c" could have "a"'s lane only as it starts to be sung; a lane below shows it in time to read.
    [Fact]
    public void ARowThatWouldAppearTooLate_TakesALaneBelow_InsteadOfAppearingAsItIsSung()
    {
        var lyrics = TtmlLayout.Lay(Lines((10, 14, "a"), (12, 16, "b"), (14.2, 17, "c")))!;

        var c = lyrics.Pages.Single(p => p.Lines[0].Syllables[0].Text == "c");
        Assert.Equal(240, c.Lines[0].Position!.Y);
        Assert.Equal(14.2 - TtmlLayout.ShowAheadSeconds, c.ShowFromSeconds, 6);
        AssertEveryRowStaysUntilItIsSung(lyrics);
    }

    // A lane further out could show "d" two seconds sooner, but the nearest one shows it in time to
    // read, and keeps the words together in the middle of the screen.
    [Fact]
    public void AnOverlap_TakesTheNearestOuterLaneThatShowsTheRowInTime()
    {
        var lyrics = TtmlLayout.Lay(Lines((10, 30, "a"), (10, 30, "b"), (10, 13.5, "c"), (16, 18, "d")))!;

        Assert.Equal(240, lyrics.Pages.Single(p => p.Lines[0].Syllables[0].Text == "d").Lines[0].Position!.Y);
        AssertEveryRowStaysUntilItIsSung(lyrics);
    }

    // Every outer lane has only just been sung, so it would show "g" no earlier than a middle lane
    // still being sung would: a lane in use is still never the one taken.
    [Fact]
    public void ALaneStillBeingSung_IsNeverTaken_EvenWhenItWouldShowTheRowAsSoon()
    {
        var lyrics = TtmlLayout.Lay(Lines((0, 12, "a"), (0, 12, "b"), (0, 10, "c"), (0, 10, "d"), (0, 10, "e"), (0, 10, "f"), (10.2, 11, "g")))!;

        AssertEveryRowStaysUntilItIsSung(lyrics);
    }

    // Past six singers at once there is no lane left: the row done soonest makes way, and still no
    // two rows are drawn in one place.
    [Fact]
    public void SevenSingersAtOnce_TheRowDoneSoonestMakesWay()
    {
        var lyrics = TtmlLayout.Lay(Lines((0, 10, "a"), (0, 11, "b"), (0, 12, "c"), (0, 13, "d"), (0, 14, "e"), (0, 15, "f"), (5, 16, "g")))!;

        Assert.Equal(7, lyrics.Pages.Count);
        Assert.Equal(5, lyrics.Pages.Single(p => p.Lines[0].Syllables[0].Text == "a").ShowUntilSeconds, 6);
        AssertNoTwoPagesShareABox(lyrics);
    }

    // A third lane is not taken just because it would show a row sooner: the classic two-line roll
    // stays two lines while each row has a moment's warning.
    [Fact]
    public void ADenseButSoloSong_StaysInTheTwoMiddleLanes()
    {
        var rows = Enumerable.Range(0, 20).Select(i => (Start: 10 + i * 2.0, End: 10 + i * 2.0 + 1.9, Text: $"row {i}")).ToArray();

        var lyrics = TtmlLayout.Lay(Lines(rows))!;

        AssertEveryRowStaysUntilItIsSung(lyrics);
        Assert.All(lyrics.Pages, p => Assert.Contains(p.Lines[0].Position!.Y, new[] { 128.0, 184.0 }));
    }

    [Fact]
    public void RandomOverlappingRows_AreAllShownWhileTheyAreSung()
    {
        var random = new Random(1234);
        var rows = Enumerable.Range(0, 200).Select(i =>
        {
            var start = i * 1.5 + random.NextDouble() * 3;
            return (Start: start, End: start + 0.5 + random.NextDouble() * 4, Text: $"row {i}");
        }).OrderBy(r => r.Start).ToArray();

        AssertEveryRowStaysUntilItIsSung(TtmlLayout.Lay(Lines(rows))!);
    }

    [Fact]
    public void RandomOverlappingRows_WithBackgroundVocals_AreAllShownWhileTheyAreSung()
    {
        var random = new Random(4321);
        var rows = Enumerable.Range(0, 200).Select(i =>
        {
            var start = i * 2.0 + random.NextDouble() * 2;
            var end = start + 0.5 + random.NextDouble() * 3;
            IReadOnlyList<LyricSyllable>? background = random.NextDouble() < 0.4 ? [new(start + 1, end + random.NextDouble() * 2, "(ooh)")] : null;
            return new TtmlLine([new LyricSyllable(start, end, $"row {i}")], null, background);
        }).OrderBy(r => r.StartSeconds).ToList();

        AssertEveryRowStaysUntilItIsSung(TtmlLayout.Lay(new TtmlDocument(rows, true))!);
    }

    [Fact]
    public void BackgroundVocals_AreDrawnUnderTheirLead_OnTheSamePage_Smaller()
    {
        var document = new TtmlDocument(
        [
            new TtmlLine([new LyricSyllable(10, 12, "lead")], null, [new LyricSyllable(11, 13, "(ooh)")]),
            new TtmlLine([new LyricSyllable(14, 16, "next")], null),
        ], true);

        var lyrics = TtmlLayout.Lay(document)!;

        var page = lyrics.Pages[0];
        Assert.Equal(2, page.Lines.Count);
        var (lead, background) = (page.Lines[0], page.Lines[1]);
        Assert.Equal(["lead"], lead.Syllables.Select(s => s.Text));
        Assert.Equal(["(ooh)"], background.Syllables.Select(s => s.Text));
        Assert.Equal(lead.Position!.Y + lead.Position.Height + 8, background.Position!.Y, 6);
        Assert.True(background.Position.Height < lead.Position.Height);
        Assert.Equal(LyricAlignment.Center, background.Alignment);
        Assert.Equal(13 + TtmlLayout.HoldSeconds, page.ShowUntilSeconds, 6);
        AssertEveryRowStaysUntilItIsSung(lyrics);
    }

    [Fact]
    public void AnAmllStyleDuet_KeepsEveryRowUpUntilItIsSung()
        => AssertEveryRowStaysUntilItIsSung(TtmlLayout.Lay(Fixture("duet-overlap-background.ttml"))!);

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
