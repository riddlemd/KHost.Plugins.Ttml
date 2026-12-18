using KHost.Abstractions.Models;
using KHost.Abstractions.Services;
using KHost.Common.Lyrics;

namespace KHost.Plugins.Ttml;

/// <summary>Hands KHost the words from a TTML file sitting beside a song (<c>song.mp3</c> +
/// <c>song.ttml</c>).</summary>
/// <remarks>The file is found by <see cref="LyricSidecar.Find(string, IReadOnlyList{string})"/>: only
/// beside a plain audio or video file, never beside a CD+G, a <c>.ttml</c> before a <c>.dfxp</c>.
/// <c>.xml</c> is not claimed: <see cref="CanProvide"/> answers from the path alone, so it cannot
/// tell a TTML file from any other XML, and a song's <c>.xml</c> is as likely to be something
/// else's.</remarks>
public sealed class TtmlLyricsProvider : ITimedLyricsProvider
{
    /// <summary>The sidecar names, in the order they are preferred when a song has both.</summary>
    internal static readonly string[] SidecarExtensions = [".ttml", ".dfxp"];

    /// <param name="plugin">Unused. Taken so an older host, which always hands an extension its
    /// plugin's context, can build this; a current host hands it only to a constructor that asks.</param>
    public TtmlLyricsProvider(IPluginContext plugin)
    {
    }

    /// <summary>For tests: the context is never read.</summary>
    internal TtmlLyricsProvider()
    {
    }

    /// <inheritdoc />
    public bool CanProvide(string filePath) => LyricSidecar.Find(filePath, SidecarExtensions) is not null;

    /// <inheritdoc />
    public async Task<TimedLyrics?> GetTimedLyricsAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (LyricSidecar.Find(filePath, SidecarExtensions) is not { } sidecar) return null;

        // The XML says what encoding it is in, so the bytes go to the parser as they are.
        if (await LyricSidecar.ReadAsync(sidecar, cancellationToken: cancellationToken).ConfigureAwait(false) is not { } bytes)
            return null;

        return TtmlParser.Parse(bytes) is { } document ? TtmlLayout.Lay(document) : null;
    }
}
