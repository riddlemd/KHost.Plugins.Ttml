using static KHost.Plugins.Ttml.Tests.Ttml;

namespace KHost.Plugins.Ttml.Tests;

/// <summary>Files from the W3C TTML1 test suite (see <c>Fixtures/README.md</c>), read as a song's sidecar would be.</summary>
public sealed class W3cSampleTests
{
    [Fact]
    public void ABr_InALineTimedParagraph_GivesTwoRows_SharingItsTenSeconds()
    {
        var document = Fixture("w3c-ttml1-prstn-break.ttml");

        Assert.Equal(["This text must be on the first line.", "This text on a second line."], document.Lines.Select(Text));
        Assert.Equal(0, document.Lines[0].StartSeconds, 6);
        Assert.Equal(document.Lines[0].EndSeconds, document.Lines[1].StartSeconds, 6);
        Assert.Equal(10, document.Lines[1].EndSeconds, 6);
        Assert.False(document.HasWordTiming);
    }

    [Fact]
    public void ADurOnlyParagraph_InASeqDiv_RunsItsTenSeconds_AndTheSetIsIgnored()
    {
        var document = Fixture("w3c-ttml1-prstn-animation.ttml");

        var line = Assert.Single(document.Lines);
        Assert.Equal("This background of this sentence should change from red to blue at 5s", Text(line));
        Assert.Equal(0, line.StartSeconds, 6);
        Assert.Equal(10, line.EndSeconds, 6);
    }

    [Theory]
    [InlineData("w3c-ttml1-prstn-break.ttml")]
    [InlineData("w3c-ttml1-prstn-animation.ttml")]
    public void EachSample_LaysOut_WithEveryRowCentredAndUpWhileItIsSung(string name)
    {
        var lyrics = TtmlLayout.Lay(Fixture(name))!;

        Assert.All(lyrics.Pages, page =>
        {
            Assert.All(page.Lines, l => Assert.Equal(KHost.Abstractions.Models.LyricAlignment.Center, l.Alignment));
            Assert.True(page.ShowFromSeconds <= page.Lines.SelectMany(l => l.Syllables).Min(s => s.StartSeconds));
            Assert.True(page.ShowUntilSeconds >= page.Lines.SelectMany(l => l.Syllables).Max(s => s.EndSeconds));
        });
    }
}
