using System.Text;

namespace KHost.Plugins.Ttml.Tests;

public sealed class TtmlLyricsProviderTests : IDisposable
{
    private const string Words = "<div><p begin=\"1s\" end=\"3s\">Hello world</p></div>";

    private readonly string _dir = Directory.CreateTempSubdirectory("khost-ttml-test-").FullName;
    private readonly TtmlLyricsProvider _provider = new();

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Touch(string name, string content = "")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Theory]
    [InlineData(".ttml")]
    [InlineData(".dfxp")]
    [InlineData(".TTML")]
    public void ASongWithATtmlOrDfxpBesideIt_IsClaimed(string extension)
    {
        var song = Touch("Song.mp3");
        Touch("Song" + extension, Ttml.Doc(Words));

        Assert.True(_provider.CanProvide(song));
    }

    [Fact]
    public void AVideoSong_IsClaimedToo()
    {
        var song = Touch("Song.mp4");
        Touch("Song.ttml", Ttml.Doc(Words));

        Assert.True(_provider.CanProvide(song));
    }

    [Fact]
    public void ASongWithNoSidecar_IsNotClaimed()
        => Assert.False(_provider.CanProvide(Touch("Song.mp3")));

    // The answer comes from the path alone, so an .xml (which could be anything) is left alone.
    [Fact]
    public void AnXmlBesideASong_IsNotClaimed_EvenWhenItIsTtml()
    {
        var song = Touch("Song.mp3");
        Touch("Song.xml", Ttml.Doc(Words));

        Assert.False(_provider.CanProvide(song));
    }

    [Fact]
    public void ASidecarForAnotherSong_IsNotClaimed()
    {
        var song = Touch("Song.mp3");
        Touch("Other.ttml", Ttml.Doc(Words));

        Assert.False(_provider.CanProvide(song));
    }

    [Fact]
    public void ACaseDifferentSidecar_IsFoundWhereTheDiskIsCaseInsensitive()
    {
        var song = Touch("Song.mp3");
        Touch("SONG.TtMl", Ttml.Doc(Words));

        // Windows and macOS match the name; Linux lists the folder. Either way it is found.
        Assert.True(_provider.CanProvide(song));
    }

    [Fact]
    public void WhenASongHasBoth_TtmlIsPreferred()
    {
        var song = Touch("Song.mp3");
        Touch("Song.dfxp", Ttml.Doc("<div><p begin=\"1s\" end=\"3s\">from dfxp</p></div>"));
        Touch("Song.ttml", Ttml.Doc("<div><p begin=\"1s\" end=\"3s\">from ttml</p></div>"));

        Assert.EndsWith("Song.ttml", TtmlLyricsProvider.FindSidecar(song));
    }

    // A CD+G song's words are its picture; drawing a TTML over it would show them twice.
    [Fact]
    public void TheAudioHalfOfAnMp3PlusG_IsNotClaimed()
    {
        var song = Touch("Song.mp3");
        Touch("Song.cdg");
        Touch("Song.ttml", Ttml.Doc(Words));

        Assert.False(_provider.CanProvide(song));
    }

    [Fact]
    public void ACdgOrZip_IsNotClaimed()
    {
        Touch("Song.ttml", Ttml.Doc(Words));

        Assert.False(_provider.CanProvide(Touch("Song.cdg")));
        Assert.False(_provider.CanProvide(Touch("Song.zip")));
    }

    [Fact]
    public void AnotherPluginsContainer_IsNotClaimed()
    {
        Touch("Song.ttml", Ttml.Doc(Words));

        Assert.False(_provider.CanProvide(Touch("Song.kfn")));
    }

    [Fact]
    public void TheSidecarItself_IsNotASong()
    {
        Touch("Song.mp3");

        Assert.False(_provider.CanProvide(Touch("Song.ttml", Ttml.Doc(Words))));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NoPath_IsNotClaimed(string? path)
        => Assert.False(_provider.CanProvide(path!));

    [Fact]
    public async Task TheWordsComeFromTheTtml()
    {
        var song = Touch("Song.mp3");
        Touch("Song.ttml", Ttml.Doc("<div><p begin=\"1s\" end=\"3s\"><span begin=\"1s\" end=\"2s\">Hello</span> <span begin=\"2s\" end=\"3s\">world</span></p></div>"));

        var lyrics = await _provider.GetTimedLyricsAsync(song);

        Assert.NotNull(lyrics);
        Assert.Equal("Hello world", string.Concat(lyrics.Pages[0].Lines[0].Syllables.Select(s => s.Text)));
    }

    [Fact]
    public async Task ADfxpIsReadToo()
    {
        var song = Touch("Song.mp3");
        Touch("Song.dfxp", "<tt xmlns=\"http://www.w3.org/2006/04/ttaf1\"><body><div><p begin=\"00:00:01.00\" end=\"00:00:02.50\">Old name</p></div></body></tt>");

        var lyrics = await _provider.GetTimedLyricsAsync(song);

        Assert.Equal("Old name", string.Concat(lyrics!.Pages[0].Lines[0].Syllables.Select(s => s.Text)));
    }

    [Fact]
    public async Task ATtmlWithNothingToSing_GivesNull()
    {
        var song = Touch("Song.mp3");
        Touch("Song.ttml", Ttml.Doc("<div><p>just text</p></div>"));

        Assert.Null(await _provider.GetTimedLyricsAsync(song));
    }

    [Fact]
    public async Task ABrokenTtml_GivesNull_NotAThrow()
    {
        var song = Touch("Song.mp3");
        Touch("Song.ttml", "<tt><body><p begin=");

        Assert.Null(await _provider.GetTimedLyricsAsync(song));
    }

    [Fact]
    public async Task ADoctypeTtml_GivesNull()
    {
        var song = Touch("Song.mp3");
        Touch("Song.ttml", "<?xml version=\"1.0\"?><!DOCTYPE tt [<!ENTITY a \"b\">]><tt xmlns=\"http://www.w3.org/ns/ttml\"><body><div><p begin=\"0s\" end=\"1s\">&a;</p></div></body></tt>");

        Assert.Null(await _provider.GetTimedLyricsAsync(song));
    }

    [Fact]
    public async Task AnEmptyTtml_GivesNull()
    {
        var song = Touch("Song.mp3");
        Touch("Song.ttml");

        Assert.Null(await _provider.GetTimedLyricsAsync(song));
    }

    [Fact]
    public async Task ASongWithNoSidecar_GivesNull()
        => Assert.Null(await _provider.GetTimedLyricsAsync(Touch("Song.mp3")));

    [Fact]
    public async Task AFileOverTheSizeCap_GivesNull()
    {
        var song = Touch("Song.mp3");
        var padding = new string(' ', (int)TtmlLyricsProvider.LargestFile);
        Touch("Song.ttml", Ttml.Doc(Words) + padding);

        Assert.Null(await _provider.GetTimedLyricsAsync(song));
    }

    [Fact]
    public async Task AUtf16FileWithABom_IsRead()
    {
        var song = Touch("Song.mp3");
        var xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?><tt xmlns=\"http://www.w3.org/ns/ttml\"><body><div><p begin=\"1s\" end=\"2s\">Café</p></div></body></tt>";
        File.WriteAllBytes(Path.Combine(_dir, "Song.ttml"), [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(xml)]);

        var lyrics = await _provider.GetTimedLyricsAsync(song);

        Assert.Equal("Café", lyrics!.Pages[0].Lines[0].Syllables[0].Text);
    }

    [Fact]
    public async Task AUtf8FileWithABom_IsRead()
    {
        var song = Touch("Song.mp3");
        File.WriteAllBytes(Path.Combine(_dir, "Song.ttml"), [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Ttml.Doc("<div><p begin=\"1s\" end=\"2s\">Café</p></div>"))]);

        var lyrics = await _provider.GetTimedLyricsAsync(song);

        Assert.Equal("Café", lyrics!.Pages[0].Lines[0].Syllables[0].Text);
    }

    [Fact]
    public void TheContextConstructor_IsThereForOlderHosts()
        => Assert.NotNull(typeof(TtmlLyricsProvider).GetConstructor([typeof(KHost.Abstractions.Services.IPluginContext)]));
}
