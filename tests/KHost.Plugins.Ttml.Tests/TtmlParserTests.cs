using System.Text;
using static KHost.Plugins.Ttml.Tests.Ttml;

namespace KHost.Plugins.Ttml.Tests;

public sealed class TtmlParserTests
{
    // ---- word and line timing ----

    [Fact]
    public void WordTiming_GivesOneSyllablePerSpan_WithSpacesBetweenWords()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="3.0s"><span begin="1.0s" end="1.5s">Hello</span> <span begin="1.5s" end="2.5s">big</span> <span begin="2.5s" end="3.0s">world</span></p></div>
            """));

        var line = Assert.Single(document.Lines);
        Assert.True(document.HasWordTiming);
        Assert.Equal(["Hello", " big", " world"], line.Syllables.Select(s => s.Text));
        Assert.Equal([1.0, 1.5, 2.5], line.Syllables.Select(s => s.StartSeconds));
        Assert.Equal([1.5, 2.5, 3.0], line.Syllables.Select(s => s.EndSeconds));
    }

    [Fact]
    public void SpansThatTouch_AreSyllablesOfOneWord()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="2s"><span begin="0s" end="0.5s">Hel</span><span begin="0.5s" end="1s">lo</span> <span begin="1s" end="2s">there</span></p></div>
            """));

        Assert.Equal(["Hel", "lo", " there"], document.Lines[0].Syllables.Select(s => s.Text));
    }

    [Fact]
    public void SpansSeparatedByANewlineAndIndent_AreSeparateWords()
    {
        var document = Parse(Doc("<div><p begin=\"0s\" end=\"2s\">\r\n  <span begin=\"0s\" end=\"1s\">One</span>\r\n  <span begin=\"1s\" end=\"2s\">two</span>\r\n</p></div>"));

        Assert.Equal(["One", " two"], document.Lines[0].Syllables.Select(s => s.Text));
    }

    [Fact]
    public void XmlSpacePreserve_ReadsTheSameWay()
    {
        var document = Parse(Doc("<div><p xml:space=\"preserve\" begin=\"0s\" end=\"2s\"><span begin=\"0s\" end=\"1s\">One  </span>  <span begin=\"1s\" end=\"2s\">two</span></p></div>"));

        Assert.Equal(["One", " two"], document.Lines[0].Syllables.Select(s => s.Text));
    }

    [Fact]
    public void ASpace_InsideASpan_BelongsToTheNextWord()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="2s"><span begin="0s" end="1s">One </span><span begin="1s" end="2s"> two</span></p></div>
            """));

        Assert.Equal(["One", " two"], document.Lines[0].Syllables.Select(s => s.Text));
    }

    [Fact]
    public void ASpaceLeadingASpan_StartsANewWord()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="2s"><span begin="0s" end="1s">One</span><span begin="1s" end="2s"> two</span></p></div>
            """));

        Assert.Equal(["One", " two"], document.Lines[0].Syllables.Select(s => s.Text));
    }

    [Fact]
    public void LineTiming_SpreadsTheWordsOverTheLine_ByLength()
    {
        var document = Parse(Doc("""<div><p begin="10s" end="14s">aa bbbbbb cc</p></div>"""));

        var line = Assert.Single(document.Lines);
        Assert.False(document.HasWordTiming);
        Assert.Equal(["aa", " bbbbbb", " cc"], line.Syllables.Select(s => s.Text));
        Assert.Equal(10, line.StartSeconds, 6);
        Assert.Equal(14, line.EndSeconds, 6);

        // 2 : 6 : 2 of four seconds.
        Assert.Equal(0.8, line.Syllables[0].EndSeconds - line.Syllables[0].StartSeconds, 6);
        Assert.Equal(2.4, line.Syllables[1].EndSeconds - line.Syllables[1].StartSeconds, 6);
        Assert.Equal(line.Syllables[0].EndSeconds, line.Syllables[1].StartSeconds, 6);
    }

    [Fact]
    public void LineTiming_WithStylingSpansOnly_IsStillSpread()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="4s">one <span tts:color="red">two</span> three</p></div>"""));

        Assert.False(document.HasWordTiming);
        Assert.Equal(["one", " two", " three"], document.Lines[0].Syllables.Select(s => s.Text));
    }

    [Fact]
    public void LineTiming_WithNoEnd_RunsToTheNextLine_ButNoLongerThanTheCap()
    {
        var document = Parse(Doc("""<div><p begin="0s">first line</p><p begin="3s">second line</p><p begin="100s">third</p></div>"""));

        Assert.Equal(3, document.Lines[0].EndSeconds, 6);
        Assert.Equal(3 + TtmlParser.LongestLineSeconds, document.Lines[1].EndSeconds, 6);
        Assert.Equal(100 + TtmlParser.LastLineSeconds, document.Lines[2].EndSeconds, 6);
    }

    [Fact]
    public void LineTiming_WithADur_EndsAtBeginPlusDur()
    {
        var document = Parse(Doc("""<div><p begin="2s" dur="3s">some words</p></div>"""));

        Assert.Equal(5, document.Lines[0].EndSeconds, 6);
    }

    [Fact]
    public void ASpanWithOnlyABegin_RunsToTheNextSpan_AndTheLastToTheEndOfTheLine()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="5s"><span begin="1s">a</span> <span begin="2s">b</span></p></div>
            """));

        var syllables = document.Lines[0].Syllables;
        Assert.Equal(2, syllables[0].EndSeconds, 6);
        Assert.Equal(5, syllables[1].EndSeconds, 6);
    }

    [Fact]
    public void ALastSpanWithNoEndAnywhere_LastsAMoment()
    {
        var document = Parse(Doc("""<div><p begin="0s"><span begin="1s">a</span></p></div>"""));

        Assert.Equal(1 + TtmlParser.LastWordSeconds, document.Lines[0].Syllables[0].EndSeconds, 6);
    }

    [Fact]
    public void PunctuationOutsideASpan_IsSungWithTheWordBefore()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="3s"><span begin="1s" end="2s">Hey</span>, <span begin="2s" end="3s">you</span></p></div>"""));

        var syllables = document.Lines[0].Syllables;
        Assert.Equal(["Hey", ",", " you"], syllables.Select(s => s.Text));
        Assert.Equal(2, syllables[1].StartSeconds, 6);
        Assert.Equal(2, syllables[1].EndSeconds, 6);
    }

    [Fact]
    public void ALineWithNoTimingAtAll_IsSkipped()
    {
        var document = Parse(Doc("""<div><p>no timing</p><p begin="1s" end="2s">timed</p></div>"""));

        Assert.Equal(["timed"], document.Lines.Select(Text));
    }

    [Fact]
    public void LinesAreReturnedInTimeOrder()
    {
        var document = Parse(Doc("""<div><p begin="5s" end="6s">late</p><p begin="1s" end="2s">early</p></div>"""));

        Assert.Equal(["early", "late"], document.Lines.Select(Text));
    }

    [Fact]
    public void WhiteSpaceRuns_AreCollapsed_AndLineEndsTrimmed()
    {
        var document = Parse(Doc("<div><p begin=\"0s\" end=\"2s\">  lots \r\n   of\t\tspace  </p></div>"));

        Assert.Equal("lots of space", Text(document.Lines[0]));
    }

    [Fact]
    public void CDataAndEntities_AreText()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="2s"><![CDATA[a <b>]]> &amp; &#233;</p></div>"""));

        Assert.Equal("a <b> & é", Text(document.Lines[0]));
    }

    [Fact]
    public void ElementsThatAreNotWords_AreLeftOut()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="2s">word<metadata><ttm:desc>ignore me</ttm:desc></metadata><set begin="0s" tts:color="red"/></p></div>"""));

        Assert.Equal("word", Text(document.Lines[0]));
    }

    // ---- br ----

    [Fact]
    public void ABr_StartsANewRow_OfItsOwn()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="4s"><span begin="0s" end="1s">one</span> <span begin="1s" end="2s">two</span><br/><span begin="2s" end="3s">three</span> <span begin="3s" end="4s">four</span></p></div>
            """));

        Assert.Equal(["one two", "three four"], document.Lines.Select(Text));
        Assert.Equal(2, document.Lines[0].EndSeconds, 6);
        Assert.Equal(2, document.Lines[1].StartSeconds, 6);
    }

    [Fact]
    public void ABr_InALineTimedParagraph_SharesTheTimeBetweenRowsByLength()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="8s">abc<br/>abcde</p></div>"""));

        Assert.Equal(["abc", "abcde"], document.Lines.Select(Text));
        Assert.Equal(3, document.Lines[0].EndSeconds, 6);
        Assert.Equal(3, document.Lines[1].StartSeconds, 6);
        Assert.Equal(8, document.Lines[1].EndSeconds, 6);
    }

    [Fact]
    public void ABrAtTheEdges_MakesNoEmptyRow()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="2s"><br/>word<br/></p></div>"""));

        Assert.Equal(["word"], document.Lines.Select(Text));
    }

    [Fact]
    public void ARowStartsWithoutASpace_EvenAfterABrWithSpacesAroundIt()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="2s"><span begin="0s" end="1s">a</span> <br/> <span begin="1s" end="2s">b</span></p></div>"""));

        Assert.Equal("b", document.Lines[1].Syllables[0].Text);
    }

    // ---- nesting, par and seq ----

    [Fact]
    public void ChildTimes_AreRelativeToTheirParentsBegin()
    {
        var document = Parse(Doc("""
            <div begin="10s"><p begin="5s" end="9s"><span begin="1s" end="2s">a</span> <span begin="2s" end="4s">b</span></p></div>
            """));

        var line = document.Lines[0];
        Assert.Equal([16.0, 17.0], line.Syllables.Select(s => s.StartSeconds));
        Assert.Equal([17.0, 19.0], line.Syllables.Select(s => s.EndSeconds));
    }

    [Fact]
    public void BodyAndDivOffsets_Stack()
    {
        var document = Parse(Doc("""<div begin="100s"><div begin="20s"><p begin="3s" end="4s">x</p></div></div>""").Replace("<body>", "<body begin=\"1000s\">"));

        Assert.Equal(1123, document.Lines[0].StartSeconds, 6);
    }

    [Fact]
    public void ASpanNestedInASpan_IsRelativeToTheOuterSpan()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="10s"><span begin="4s" end="8s"><span begin="1s" end="2s">in</span></span></p></div>
            """));

        Assert.Equal(5, document.Lines[0].Syllables[0].StartSeconds, 6);
        Assert.Equal(6, document.Lines[0].Syllables[0].EndSeconds, 6);
    }

    [Fact]
    public void UntimedSpansInsideATimedSpan_ShareItsTime()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="10s"><span begin="2s" end="4s"><span>Hel</span><span>lo</span></span></p></div>
            """));

        var syllables = document.Lines[0].Syllables;
        Assert.Equal(["Hel", "lo"], syllables.Select(s => s.Text));
        Assert.All(syllables, s => Assert.Equal((2.0, 4.0), (s.StartSeconds, s.EndSeconds)));
    }

    [Fact]
    public void ASeqParagraph_RunsItsSpansBackToBack()
    {
        var document = Parse(Doc("""
            <div><p begin="10s" timeContainer="seq"><span dur="1s">a</span> <span dur="2s">b</span> <span begin="0.5s" dur="1s">c</span></p></div>
            """));

        var syllables = document.Lines[0].Syllables;
        Assert.Equal([10.0, 11.0, 13.5], syllables.Select(s => s.StartSeconds));
        Assert.Equal([11.0, 13.0, 14.5], syllables.Select(s => s.EndSeconds));
    }

    [Fact]
    public void ASeqBody_RunsItsLinesBackToBack()
    {
        var document = Parse(Doc("""
            <p dur="2s">first</p><p dur="3s">second</p><p begin="1s" dur="1s">third</p>
            """).Replace("<body>", "<body timeContainer=\"seq\">"));

        Assert.Equal(["first", "second", "third"], document.Lines.Select(Text));
        Assert.Equal([0.0, 2.0, 6.0], document.Lines.Select(l => l.StartSeconds));
    }

    [Fact]
    public void AParentWithNoEnd_EndsWithItsLastChild_ForASeqSibling()
    {
        var document = Parse(Doc("""
            <div timeContainer="seq">
              <div><p begin="0s" end="4s">one</p><p begin="1s" end="6s">two</p></div>
              <div><p begin="1s" end="2s">three</p></div>
            </div>
            """));

        // The first div runs to its latest child (6 s); the second starts there, plus its own 1 s.
        Assert.Equal(7, document.Lines.Single(l => Text(l) == "three").StartSeconds, 6);
    }

    [Fact]
    public void AChild_NeverOutlastsAParentThatStatesAnEnd()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="3s"><span begin="1s" end="9s">long</span></p></div>"""));

        Assert.Equal(3, document.Lines[0].Syllables[0].EndSeconds, 6);
    }

    [Fact]
    public void WhenBothEndAndDurAreGiven_TheEarlierWins()
    {
        var document = Parse(Doc("""<div><p begin="1s" end="9s" dur="2s">words</p></div>"""));

        Assert.Equal(3, document.Lines[0].EndSeconds, 6);
    }

    [Fact]
    public void AnEndBeforeTheBegin_IsLiftedToTheBegin()
    {
        var document = Parse(Doc("""<div><p begin="5s" end="2s"><span begin="5s" end="2s">odd</span></p></div>"""));

        Assert.True(document.Lines[0].Syllables[0].EndSeconds >= document.Lines[0].Syllables[0].StartSeconds);
    }

    [Fact]
    public void AnUnreadableTime_IsTreatedAsAbsent()
    {
        var document = Parse(Doc("""<div><p begin="soon" end="4s">words</p></div>"""));

        Assert.Equal(0, document.Lines[0].StartSeconds, 6);
        Assert.Equal(4, document.Lines[0].EndSeconds, 6);
    }

    [Fact]
    public void ElementsNestedFarTooDeep_AreIgnored_NotAStackOverflow()
    {
        var deep = new StringBuilder("<div><p begin=\"0s\" end=\"2s\">top ");
        for (var i = 0; i < 20000; i++) deep.Append("<span>");
        deep.Append("buried");
        for (var i = 0; i < 20000; i++) deep.Append("</span>");
        deep.Append("</p></div>");

        var document = TtmlParser.Parse(Doc(deep.ToString()));

        Assert.NotNull(document);
        Assert.StartsWith("top", Text(document.Lines[0]));
    }

    // ---- agents ----

    private const string TwoSingers = """
        <metadata>
          <ttm:agent type="person" xml:id="v1"><ttm:name type="full">Alice</ttm:name></ttm:agent>
          <ttm:agent type="person" xml:id="v2"><ttm:name type="full">Bob</ttm:name></ttm:agent>
        </metadata>
        """;

    [Fact]
    public void AnAgentOnAParagraph_IsItsSinger_ByTheNameTheHeadGives()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="1s" ttm:agent="v1">a</p><p begin="2s" end="3s" ttm:agent="v2">b</p></div>
            """, head: TwoSingers));

        Assert.Equal(["Alice", "Bob"], document.Lines.Select(l => l.Voice));
    }

    [Fact]
    public void AnAgentOnADiv_IsInheritedByItsParagraphs_UnlessTheyNameTheirOwn()
    {
        var document = Parse(Doc("""
            <div ttm:agent="v1"><p begin="0s" end="1s">a</p><p begin="2s" end="3s" ttm:agent="v2">b</p></div>
            """, head: TwoSingers));

        Assert.Equal(["Alice", "Bob"], document.Lines.Select(l => l.Voice));
    }

    [Fact]
    public void AnAgentOnTheBody_IsInheritedByEverything()
    {
        var document = Parse(Doc("<div><p begin=\"0s\" end=\"1s\">a</p></div>", head: TwoSingers).Replace("<body>", "<body ttm:agent=\"v2\">"));

        Assert.Equal("Bob", document.Lines[0].Voice);
    }

    [Fact]
    public void AgentsWithNoNames_AreKnownByTheirIds_WhenThereIsMoreThanOne()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="1s" ttm:agent="v1">a</p><p begin="2s" end="3s" ttm:agent="v2">b</p></div>
            """, head: """<metadata><ttm:agent type="person" xml:id="v1"/><ttm:agent type="person" xml:id="v2"/></metadata>"""));

        Assert.Equal(["v1", "v2"], document.Lines.Select(l => l.Voice));
    }

    [Fact]
    public void ALoneUnnamedAgent_SaysNothing()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="1s" ttm:agent="v1">a</p><p begin="2s" end="3s" ttm:agent="v1">b</p></div>
            """, head: """<metadata><ttm:agent type="person" xml:id="v1"/></metadata>"""));

        Assert.All(document.Lines, l => Assert.Null(l.Voice));
    }

    [Fact]
    public void ALoneNamedAgent_IsKept()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="1s" ttm:agent="v1">a</p></div>""", head: TwoSingers));

        Assert.Equal("Alice", document.Lines[0].Voice);
    }

    [Fact]
    public void SeveralAgentsOnOneParagraph_AreJoined()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="1s" ttm:agent="v1 v2">together</p></div>""", head: TwoSingers));

        Assert.Equal("Alice & Bob", document.Lines[0].Voice);
    }

    [Fact]
    public void AnAgentTheHeadNeverDefined_IsKnownByItsId()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="1s" ttm:agent="Chorus">a</p><p begin="2s" end="3s" ttm:agent="Solo">b</p><p begin="4s" end="5s">c</p></div>"""));

        Assert.Equal(["Chorus", "Solo", null], document.Lines.Select(l => l.Voice));
    }

    [Fact]
    public void AParagraphWithNoAgent_HasNoVoice()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="1s">a</p></div>""", head: TwoSingers));

        Assert.Null(document.Lines[0].Voice);
    }

    // ---- roles ----

    // Background vocals overlap the lead in time; sung in the same line they would light out of
    // order and glue onto its last word, so they are a line of their own.
    [Fact]
    public void BackgroundVocals_AreALineOfTheirOwn_InBrackets()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="4s"><span begin="0s" end="1s">Lead</span> <span begin="1s" end="3s">words</span><span ttm:role="x-bg"><span begin="1.5s" end="2.5s">ooh</span> <span begin="2.5s" end="4s">aah</span></span></p></div>
            """));

        var line = Assert.Single(document.Lines);
        Assert.Equal("Lead words", Text(line));
        Assert.Equal(["(ooh", " aah)"], line.Background!.Select(s => s.Text));
        Assert.Equal([1.5, 2.5], line.Background!.Select(s => s.StartSeconds));
        Assert.Equal(0, line.StartSeconds, 6);
        Assert.Equal(4, line.EndSeconds, 6);
    }

    [Fact]
    public void BackgroundVocals_AlreadyInBrackets_AreNotBracketedTwice()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="4s"><span begin="0s" end="1s">Lead</span> <span ttm:role="x-bg" begin="1s" end="4s"><span begin="1s" end="2s">(ooh</span> <span begin="2s" end="4s">aah)</span></span></p></div>
            """));

        Assert.Equal("Lead", Text(document.Lines[0]));
        Assert.Equal("(ooh aah)", string.Concat(document.Lines[0].Background!.Select(s => s.Text)));
    }

    [Fact]
    public void ABackgroundSpan_RightBesideAMainOne_StillStartsItsOwnLine()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="2s"><span begin="0s" end="1s">Hey</span><span ttm:role="x-bg" begin="1s" end="2s">ho</span></p></div>
            """));

        Assert.Equal(["Hey"], document.Lines[0].Syllables.Select(s => s.Text));
        Assert.Equal(["(ho)"], document.Lines[0].Background!.Select(s => s.Text));
    }

    [Fact]
    public void ALineOfNothingButBackgroundVocals_IsSungAsTheLine()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="2s"><span ttm:role="x-bg"><span begin="0s" end="1s">ooh</span> <span begin="1s" end="2s">yeah</span></span></p></div>
            """));

        Assert.Equal("(ooh yeah)", Text(document.Lines[0]));
        Assert.Null(document.Lines[0].Background);
    }

    // Timed only as a whole, the line's words are spread in reading order anyway; there is no
    // timing to say where the background sits, so it stays in place in brackets.
    [Fact]
    public void BackgroundVocals_InALineTimedOnlyAsAWhole_StayInTheLine()
    {
        var document = Parse(Doc("""<div><p begin="0s" end="4s">lead words <span ttm:role="x-bg">ooh</span></p></div>"""));

        Assert.Equal("lead words (ooh)", Text(Assert.Single(document.Lines)));
        Assert.Null(document.Lines[0].Background);
    }

    [Fact]
    public void AnAmllStyleDuet_SplitsBackgroundVocals_AndKeepsEachLineInTimeOrder()
    {
        var document = Fixture("duet-overlap-background.ttml");

        Assert.Equal(["Row, row, row your boat", "Gently down the stream", "Merrily, merrily", "Life is", "but a dream", "but a dream"], document.Lines.Select(Text));
        Assert.Equal("(merrily, merrily)", string.Concat(document.Lines[2].Background!.Select(s => s.Text)));
        Assert.Equal(23, document.Lines[2].EndSeconds, 6);
        Assert.Equal(["v1", "v2", "v1", "v2", "v1", "v2"], document.Lines.Select(l => l.Voice));

        foreach (var syllables in document.Lines.SelectMany(l => new[] { l.Syllables, l.Background ?? [] }))
            Assert.True(syllables.Zip(syllables.Skip(1)).All(z => z.Second.StartSeconds >= z.First.StartSeconds), string.Concat(syllables.Select(s => s.Text)));
    }

    [Fact]
    public void TranslationsAndRomanisations_AreDropped()
    {
        var document = Parse(Doc("""
            <div><p begin="0s" end="2s"><span begin="0s" end="2s">こんにちは</span> <span ttm:role="x-translation">Hello</span> <span ttm:role="x-roman">konnichiwa</span></p></div>
            """));

        Assert.Equal("こんにちは", Text(document.Lines[0]));
    }

    [Fact]
    public void AppleTimingAttributes_DoNotChangeWhatIsRead()
    {
        // itunes:timing says what the file's author intended; the spans themselves say what is there.
        var word = Parse(Doc("""<div><p begin="0s" end="2s" itunes:timing="Word"><span begin="0s" end="1s">a</span> <span begin="1s" end="2s">b</span></p></div>""", AppleNamespace));
        var line = Parse(Doc("""<div><p begin="0s" end="2s" itunes:timing="Line">a b</p></div>""", AppleNamespace));

        Assert.True(word.HasWordTiming);
        Assert.False(line.HasWordTiming);
    }

    [Fact]
    public void AnAppleStyleDocument_ReadsWholeAndDuets()
    {
        var document = Parse("""
            <?xml version="1.0" encoding="UTF-8"?>
            <tt xmlns="http://www.w3.org/ns/ttml" xmlns:itunes="http://music.apple.com/lyric-ttml-internal" xmlns:ttm="http://www.w3.org/ns/ttml#metadata" itunes:timing="Word" xml:lang="en">
              <head><metadata>
                <ttm:agent type="person" xml:id="v1"/><ttm:agent type="person" xml:id="v2"/>
                <iTunesMetadata xmlns="http://music.apple.com/lyric-ttml-internal"><translations/></iTunesMetadata>
              </metadata></head>
              <body dur="3:20.000">
                <div begin="0.500" end="1:05.250" itunes:song-part="Verse">
                  <p begin="0.500" end="2.250" itunes:key="L1" ttm:agent="v1"><span begin="0.500" end="1.000">Yes</span> <span begin="1.000" end="2.250">sir</span></p>
                  <p begin="2.500" end="4.000" itunes:key="L2" ttm:agent="v2"><span begin="2.500" end="3.000">I</span> <span begin="3.000" end="4.000">can</span></p>
                </div>
              </body>
            </tt>
            """);

        Assert.Equal(["Yes sir", "I can"], document.Lines.Select(Text));
        Assert.Equal(["v1", "v2"], document.Lines.Select(l => l.Voice));
        Assert.Equal([0.5, 2.5], document.Lines.Select(l => l.StartSeconds));
        Assert.Equal([0.5, 1.0], document.Lines[0].Syllables.Select(x => x.StartSeconds));
        Assert.Equal(4.0, document.Lines[1].EndSeconds);
    }

    [Fact]
    public void AppleFiles_AreReadOnTheSongsOwnClock_NotParentRelative()
    {
        var apple = "<tt xmlns=\"http://www.w3.org/ns/ttml\" xmlns:itunes=\"http://music.apple.com/lyric-ttml-internal\" itunes:timing=\"Word\"><body><div begin=\"10s\" end=\"20s\"><p begin=\"12s\" end=\"14s\"><span begin=\"12s\" end=\"13s\">a</span></p></div></body></tt>";

        Assert.Equal(12, Parse(apple).Lines[0].StartSeconds, 6);
    }

    // ---- absolute or parent-relative ----

    // AMLL's database writes Apple's absolute times without Apple's itunes:timing mark. Read to the
    // specification every span would land past its p's end and be cut to nothing.
    [Fact]
    public void AbsoluteTimesWithoutAMark_AreReadAbsolute_WhenOnlyThatReadingFits()
    {
        var document = Fixture("absolute-times-no-marker.ttml");

        Assert.Equal(["Twinkle, twinkle, little star", "How I wonder what you are", "Up above the world so high"], document.Lines.Select(Text));
        Assert.Equal([26.65, 33.02, 39.464], document.Lines.Select(l => Math.Round(l.StartSeconds, 3)));
        Assert.Equal([26.65, 27.025, 27.396], document.Lines[0].Syllables.Take(3).Select(s => s.StartSeconds));
        Assert.Equal(30.976, document.Lines[0].EndSeconds, 6);
        Assert.All(document.Lines.SelectMany(l => l.Syllables), s => Assert.True(s.EndSeconds > s.StartSeconds, $"'{s.Text}' has no length"));
    }

    [Fact]
    public void RelativeTimes_StayRelative_WhenOnlyThatReadingFits()
    {
        var document = Fixture("relative-times.ttml");

        Assert.Equal(["Twinkle, twinkle", "little star", "How I wonder what you are"], document.Lines.Select(Text));
        Assert.Equal([21.0, 25.0, 30.0], document.Lines.Select(l => l.StartSeconds));
        Assert.Equal([21.0, 22.0, 23.0, 24.0], document.Lines[0].Syllables.Select(s => s.StartSeconds));
        Assert.Equal(34, document.Lines[2].EndSeconds, 6);
    }

    [Fact]
    public void AbsoluteTimes_InAFileWithNoAppleOrAmllNamespace_AreDetectedToo()
    {
        var document = Parse("""<tt xmlns="http://www.w3.org/ns/ttml"><body><div begin="10s" end="20s"><p begin="12s" end="14s"><span begin="12s" end="13s">a</span> <span begin="13s" end="14s">b</span></p></div></body></tt>""");

        Assert.Equal([12.0, 13.0], document.Lines[0].Syllables.Select(s => s.StartSeconds));
        Assert.Equal([13.0, 14.0], document.Lines[0].Syllables.Select(s => s.EndSeconds));
    }

    // Apple-style files end a p with its lead words; background vocals often run on past it, and on
    // the song's own clock nothing says a child stops with its parent.
    [Fact]
    public void InAbsoluteTimes_AChildMayRunPastItsParentsEnd()
    {
        var document = Parse("""<tt xmlns="http://www.w3.org/ns/ttml" xmlns:amll="http://www.example.com/ns/amll"><body><div begin="50s" end="60s"><p begin="51s" end="55s"><span begin="51s" end="55s">lead</span> <span begin="55.5s" end="58.5s">echo</span></p></div></body></tt>""");

        Assert.Equal([55.0, 58.5], document.Lines[0].Syllables.Select(s => s.EndSeconds));
    }

    // div at 10 s and a p at 12 s fit either way; the times alone cannot say which is meant.
    private const string EitherWay = """<div begin="10s"><p begin="12s" end="14s">words</p></div>""";

    [Fact]
    public void WhenBothReadingsFit_ThePlainSpecificationReadingWins()
        => Assert.Equal(22, Parse($"""<tt xmlns="http://www.w3.org/ns/ttml"><body>{EitherWay}</body></tt>""").Lines[0].StartSeconds, 6);

    [Theory]
    [InlineData("xmlns:amll=\"http://www.example.com/ns/amll\"")]
    [InlineData("xmlns:itunes=\"http://music.apple.com/lyric-ttml-internal\"")]
    public void WhenBothReadingsFit_AnAmllOrAppleNamespace_MeansAbsolute(string declaration)
        => Assert.Equal(12, Parse($"""<tt xmlns="http://www.w3.org/ns/ttml" {declaration}><body>{EitherWay}</body></tt>""").Lines[0].StartSeconds, 6);

    // A sequence counts from the sibling before, which only the relative reading has.
    [Fact]
    public void ASeqContainer_MeansRelative_EvenWithAppleNamespace()
    {
        var document = Parse(Doc("""<div timeContainer="seq"><p dur="2s">first</p><p begin="1s" dur="1s">second</p></div>""", AppleNamespace));

        Assert.Equal([0.0, 3.0], document.Lines.Select(l => l.StartSeconds));
    }

    // AMLL's own tool writes only absolute times, so its namespace settles it even against the times.
    [Fact]
    public void AnAmllNamespace_MeansAbsolute_EvenWhereRelativeWouldFitBetter()
    {
        var document = Parse("""<tt xmlns="http://www.w3.org/ns/ttml" xmlns:amll="http://www.example.com/ns/amll"><body><div begin="10s" end="20s"><p begin="1s" end="3s">words</p></div></body></tt>""");

        Assert.Equal(1, document.Lines[0].StartSeconds, 6);
    }

    // ---- unusable input ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not xml at all")]
    [InlineData("<tt")]
    [InlineData("<html><body><p begin=\"0s\" end=\"1s\">hi</p></body></html>")]
    [InlineData("<tt xmlns=\"http://www.w3.org/ns/ttml\"/>")]
    [InlineData("<tt xmlns=\"http://www.w3.org/ns/ttml\"><body/></tt>")]
    [InlineData("<tt xmlns=\"http://www.w3.org/ns/ttml\"><body><div><p begin=\"0s\" end=\"1s\"/></div></body></tt>")]
    [InlineData("<tt xmlns=\"http://www.w3.org/ns/ttml\"><body><div><p>untimed</p></div></body></tt>")]
    [InlineData("<tt xmlns=\"http://www.w3.org/ns/ttml\"><body><div><p begin=\"0s\" end=\"1s\">   </p></div></body></tt>")]
    [InlineData("<tt xmlns=\"http://www.w3.org/ns/ttml\"><body><div><p begin=\"0s\" end=\"1s\">cut off</div></body></tt>")]
    public void NothingUsable_GivesNull_AndNeverThrows(string xml)
        => Assert.Null(TtmlParser.Parse(xml));

    [Fact]
    public void BinaryJunk_GivesNull()
    {
        var junk = new byte[4096];
        new Random(7).NextBytes(junk);

        Assert.Null(TtmlParser.Parse(junk));
        Assert.Null(TtmlParser.Parse([]));
    }

    [Fact]
    public void ADocumentCutOffMidWay_GivesNull_NotAHalfReadSong()
        => Assert.Null(TtmlParser.Parse(Doc("""<div><p begin="0s" end="1s">one</p><p begin="1s" end="2s">tw""")));

    // ---- hostile input ----

    [Fact]
    public void ADoctype_IsRefused()
    {
        var xml = "<?xml version=\"1.0\"?><!DOCTYPE tt [<!ENTITY x \"boom\">]>" + Doc("<div><p begin=\"0s\" end=\"1s\">&x;</p></div>").Replace("<?xml version=\"1.0\" encoding=\"utf-8\"?>", "");

        Assert.Null(TtmlParser.Parse(xml));
    }

    [Fact]
    public void AnExternalEntity_IsNeverRead()
    {
        var secret = Path.Combine(Directory.CreateTempSubdirectory("khost-ttml-xxe-").FullName, "secret.txt");
        File.WriteAllText(secret, "TOP-SECRET");

        try
        {
            var uri = new Uri(secret).AbsoluteUri;
            var xml = $"<?xml version=\"1.0\"?><!DOCTYPE tt [<!ENTITY xxe SYSTEM \"{uri}\">]><tt xmlns=\"http://www.w3.org/ns/ttml\"><body><div><p begin=\"0s\" end=\"1s\">&xxe;</p></div></body></tt>";

            Assert.Null(TtmlParser.Parse(xml));
            Assert.Null(TtmlParser.Parse(Encoding.UTF8.GetBytes(xml)));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(secret)!, recursive: true);
        }
    }

    [Fact]
    public void AnExternalDtd_IsNeverFetched()
    {
        var xml = "<?xml version=\"1.0\"?><!DOCTYPE tt SYSTEM \"http://127.0.0.1:9/never.dtd\"><tt xmlns=\"http://www.w3.org/ns/ttml\"><body><div><p begin=\"0s\" end=\"1s\">hi</p></div></body></tt>";

        Assert.Null(TtmlParser.Parse(xml));
    }

    [Fact]
    public void AnEntityBomb_IsRefused()
    {
        var xml = "<?xml version=\"1.0\"?><!DOCTYPE tt [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\"><!ENTITY c \"&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;\">]>"
            + "<tt xmlns=\"http://www.w3.org/ns/ttml\"><body><div><p begin=\"0s\" end=\"1s\">&c;</p></div></body></tt>";

        Assert.Null(TtmlParser.Parse(xml));
    }

    // ---- encodings ----

    private static string Sample(string encodingDeclaration)
        => $"<?xml version=\"1.0\" {encodingDeclaration}?><tt xmlns=\"http://www.w3.org/ns/ttml\"><body><div><p begin=\"0s\" end=\"2s\">Café ñ 日本</p></div></body></tt>";

    [Fact]
    public void Utf8_WithAndWithoutABom_IsRead()
    {
        var xml = Sample("encoding=\"UTF-8\"");

        Assert.Equal("Café ñ 日本", Text(TtmlParser.Parse(Encoding.UTF8.GetBytes(xml))!.Lines[0]));
        Assert.Equal("Café ñ 日本", Text(TtmlParser.Parse([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(xml)])!.Lines[0]));
    }

    [Fact]
    public void ADocumentWithNoDeclaration_IsUtf8()
    {
        var xml = Sample("").Replace("<?xml version=\"1.0\" ?>", "");

        Assert.Equal("Café ñ 日本", Text(TtmlParser.Parse(Encoding.UTF8.GetBytes(xml))!.Lines[0]));
    }

    [Fact]
    public void Utf16_WithABom_IsRead_InEitherOrder()
    {
        var xml = Sample("encoding=\"UTF-16\"");

        Assert.Equal("Café ñ 日本", Text(TtmlParser.Parse([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(xml)])!.Lines[0]));
        Assert.Equal("Café ñ 日本", Text(TtmlParser.Parse([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(xml)])!.Lines[0]));
    }

    [Fact]
    public void Latin1Bytes_WithNoDeclaration_AreReadAsLatin1()
    {
        var xml = Sample("").Replace("<?xml version=\"1.0\" ?>", "").Replace(" 日本", "");

        Assert.Equal("Café ñ", Text(TtmlParser.Parse(Encoding.Latin1.GetBytes(xml))!.Lines[0]));
    }

    [Fact]
    public void TheDeclaredEncoding_IsHonoured()
    {
        var xml = Sample("encoding=\"ISO-8859-1\"").Replace(" 日本", "");

        Assert.Equal("Café ñ", Text(TtmlParser.Parse(Encoding.Latin1.GetBytes(xml))!.Lines[0]));
    }

    [Fact]
    public void ABom_WinsOverAWrongDeclaration()
    {
        var xml = Sample("encoding=\"ISO-8859-1\"");

        Assert.Equal("Café ñ 日本", Text(TtmlParser.Parse([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(xml)])!.Lines[0]));
    }
}
