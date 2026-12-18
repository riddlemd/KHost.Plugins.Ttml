using KHost.Abstractions.Models;
using KHost.Abstractions.Services;
using KHost.Common.Lyrics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace KHost.Plugins.Ttml;

/// <summary>Hands KHost the words from a TTML file sitting beside a song (<c>song.mp3</c> +
/// <c>song.ttml</c>).</summary>
/// <remarks>The file is found by <see cref="LyricSidecar.Find(string, IReadOnlyList{string})"/>: only
/// beside a plain audio or video file, never beside a CD+G, a <c>.ttml</c> before a <c>.dfxp</c>.
/// <c>.xml</c> is not claimed: <see cref="CanProvide"/> answers from the path alone, so it cannot
/// tell a TTML file from any other XML, and a song's <c>.xml</c> is as likely to be something
/// else's.
///
/// Nothing in a file makes this throw: a file that cannot be read, or reads as nothing to sing, is
/// logged as a warning and gives null, and the song plays without words. Only a cancellation is
/// passed on.</remarks>
public sealed class TtmlLyricsProvider : ITimedLyricsProvider
{
    /// <summary>The sidecar names, in the order they are preferred when a song has both.</summary>
    internal static readonly string[] SidecarExtensions = [".ttml", ".dfxp"];

    private readonly ILogger<TtmlLyricsProvider> _logger;

    /// <param name="plugin">Unused. Taken so an older host, which always hands an extension its
    /// plugin's context, can build this; a current host hands it only to a constructor that asks.</param>
    /// <param name="logger">Where a file that gives no words is reported.</param>
    public TtmlLyricsProvider(IPluginContext plugin, ILogger<TtmlLyricsProvider> logger)
    {
        _logger = logger;
    }

    /// <summary>For tests: the context is never read, and nothing is logged unless a logger is given.</summary>
    internal TtmlLyricsProvider(ILogger<TtmlLyricsProvider>? logger = null)
    {
        _logger = logger ?? NullLogger<TtmlLyricsProvider>.Instance;
    }

    /// <inheritdoc />
    public bool CanProvide(string filePath) => LyricSidecar.Find(filePath, SidecarExtensions) is not null;

    /// <inheritdoc />
    public async Task<TimedLyrics?> GetTimedLyricsAsync(string filePath, CancellationToken cancellationToken = default)
    {
        string? sidecar = null;

        try
        {
            sidecar = LyricSidecar.Find(filePath, SidecarExtensions);
            if (sidecar is null) return null;

            // The XML says what encoding it is in, so the bytes go to the parser as they are.
            if (await LyricSidecar.ReadAsync(sidecar, cancellationToken: cancellationToken).ConfigureAwait(false) is not { } bytes)
            {
                _logger.LogWarning("Ignored the TTML file '{Sidecar}': it is empty or larger than {LargestBytes} bytes", sidecar, LyricSidecar.DefaultLargestBytes);
                return null;
            }

            if (TtmlParser.Parse(bytes) is { } document && TtmlLayout.Lay(document) is { } lyrics) return lyrics;

            _logger.LogWarning("No lyrics in the TTML file '{Sidecar}': it is not TTML, is cut off or has a DOCTYPE, or has nothing timed to sing", sidecar);
            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Could not read the TTML file for '{FilePath}' ({Sidecar})", filePath, sidecar);
            return null;
        }
    }
}
