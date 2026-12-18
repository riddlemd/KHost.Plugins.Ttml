using KHost.Abstractions.Models;
using KHost.Abstractions.Services;
using KHost.Common.Media;

namespace KHost.Plugins.Ttml;

/// <summary>Hands KHost the words from a TTML file sitting beside a song (<c>song.mp3</c> +
/// <c>song.ttml</c>).</summary>
/// <remarks>Only plain audio and video files are claimed, and only for a <c>.ttml</c> or
/// <c>.dfxp</c> sidecar. <c>.xml</c> is not claimed: <see cref="CanProvide"/> answers from the path
/// alone, so it cannot tell a TTML file from any other XML, and a song's <c>.xml</c> is as likely
/// to be something else's. A CD+G song's words are its picture, so a sidecar beside one (or beside
/// the audio half of an MP3+G pair) is left alone rather than drawn over it.</remarks>
public sealed class TtmlLyricsProvider : ITimedLyricsProvider
{
    /// <summary>A lyrics file is some tens of kilobytes at most; anything past this is not one.</summary>
    internal const long LargestFile = 1024 * 1024;

    /// <summary>The sidecar names, in the order they are preferred when a song has both.</summary>
    internal static readonly string[] SidecarExtensions = [".ttml", ".dfxp"];

    private static readonly HashSet<string> PlainMedia = new(
        MediaFormats.AudioExtensions.Concat(MediaFormats.VideoExtensions),
        StringComparer.OrdinalIgnoreCase);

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
    public bool CanProvide(string filePath)
    {
        if (string.IsNullOrEmpty(filePath) || !PlainMedia.Contains(Path.GetExtension(filePath)))
            return false;

        if (MediaFormats.FindKaraokeGraphics(filePath) is not null)
            return false;

        return FindSidecar(filePath) is not null;
    }

    /// <inheritdoc />
    public async Task<TimedLyrics?> GetTimedLyricsAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (FindSidecar(filePath) is not { } sidecar) return null;

        var info = new FileInfo(sidecar);
        if (info.Length is 0 or > LargestFile) return null;

        var bytes = await File.ReadAllBytesAsync(sidecar, cancellationToken).ConfigureAwait(false);

        // The XML says what encoding it is in, so the bytes go to the parser as they are.
        return TtmlParser.Parse(bytes) is { } document ? TtmlLayout.Lay(document) : null;
    }

    /// <summary>The .ttml (or else .dfxp) beside <paramref name="mediaPath"/>, matching its name in
    /// any case.</summary>
    internal static string? FindSidecar(string mediaPath)
    {
        foreach (var extension in SidecarExtensions)
        {
            var exact = Path.ChangeExtension(mediaPath, extension);
            if (File.Exists(exact)) return exact;
        }

        // Windows and macOS disks already match names in any case. Only a case-sensitive one
        // (Linux) can hold Song.TTML beside Song.mp3, and only there is the folder listed.
        if (!OperatingSystem.IsLinux()) return null;

        var directory = Path.GetDirectoryName(mediaPath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return null;

        var stem = Path.GetFileNameWithoutExtension(mediaPath);
        var siblings = Directory.EnumerateFiles(directory, stem + ".*", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).ToList();

        foreach (var extension in SidecarExtensions)
        {
            var found = siblings.FirstOrDefault(f => string.Equals(Path.GetExtension(f), extension, StringComparison.OrdinalIgnoreCase));
            if (found is not null) return found;
        }

        return null;
    }
}
