using KHost.Abstractions.Services;
using Microsoft.Extensions.Logging;

namespace KHost.Plugins.Ttml.Tests;

public sealed class TtmlLyricsProviderTests : IDisposable
{
    private const string Words = "<div><p begin=\"1s\" end=\"3s\">Hello world</p></div>";

    private readonly string _dir = Directory.CreateTempSubdirectory("khost-ttml-test-").FullName;
    private readonly ListLogger _log = new();
    private readonly TtmlLyricsProvider _provider;

    public TtmlLyricsProviderTests() => _provider = new(_log);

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
    public async Task WhenASongHasBoth_TtmlIsPreferred()
    {
        var song = Touch("Song.mp3");
        Touch("Song.dfxp", Ttml.Doc("<div><p begin=\"1s\" end=\"3s\">from dfxp</p></div>"));
        Touch("Song.ttml", Ttml.Doc("<div><p begin=\"1s\" end=\"3s\">from ttml</p></div>"));

        var lyrics = await _provider.GetTimedLyricsAsync(song);

        Assert.Equal("from ttml", string.Concat(lyrics!.Pages[0].Lines[0].Syllables.Select(s => s.Text)));
    }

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
    public async Task ATtmlWithNothingToSing_GivesNull_AndAWarning()
    {
        var song = Touch("Song.mp3");
        Touch("Song.ttml", Ttml.Doc("<div><p>just text</p></div>"));

        Assert.Null(await _provider.GetTimedLyricsAsync(song));
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("Song.ttml"));
    }

    [Fact]
    public async Task ABrokenTtml_GivesNull_AndAWarning_NotAThrow()
    {
        var song = Touch("Song.mp3");
        Touch("Song.ttml", "<tt><body><p begin=");

        Assert.Null(await _provider.GetTimedLyricsAsync(song));
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task AnEmptyTtml_GivesNull_AndAWarning()
    {
        var song = Touch("Song.mp3");
        Touch("Song.ttml");

        Assert.Null(await _provider.GetTimedLyricsAsync(song));
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warning);
    }

    // Windows refuses to open a file another handle holds without sharing; the read fails with an
    // IOException, which is the file's trouble, not the host's.
    [Fact]
    public async Task AFileThatCannotBeOpened_GivesNull_AndAWarning()
    {
        if (!OperatingSystem.IsWindows()) return;

        var song = Touch("Song.mp3");
        var sidecar = Touch("Song.ttml", Ttml.Doc(Words));

        using (new FileStream(sidecar, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Null(await _provider.GetTimedLyricsAsync(song));

        var entry = Assert.Single(_log.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.IsAssignableFrom<IOException>(entry.Exception);
    }

    [Fact]
    public async Task ACancellation_IsPassedOn_NotSwallowed()
    {
        var song = Touch("Song.mp3");
        Touch("Song.ttml", Ttml.Doc(Words));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _provider.GetTimedLyricsAsync(song, new CancellationToken(canceled: true)));
        Assert.Empty(_log.Entries);
    }

    [Fact]
    public async Task AGoodFile_LogsNothing()
    {
        var song = Touch("Song.mp3");
        Touch("Song.ttml", Ttml.Doc(Words));

        Assert.NotNull(await _provider.GetTimedLyricsAsync(song));
        Assert.Empty(_log.Entries);
    }

    [Fact]
    public async Task ASongWithNoSidecar_GivesNull()
        => Assert.Null(await _provider.GetTimedLyricsAsync(Touch("Song.mp3")));

    [Fact]
    public void ThePublicConstructor_TakesTheContextAndALogger()
    {
        var constructor = Assert.Single(typeof(TtmlLyricsProvider).GetConstructors());

        Assert.Equal([typeof(IPluginContext), typeof(ILogger<TtmlLyricsProvider>)], constructor.GetParameters().Select(p => p.ParameterType));
    }

    private sealed record LogEntry(LogLevel Level, string Message, Exception? Exception);

    private sealed class ListLogger : ILogger<TtmlLyricsProvider>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add(new LogEntry(logLevel, formatter(state, exception), exception));
    }
}
