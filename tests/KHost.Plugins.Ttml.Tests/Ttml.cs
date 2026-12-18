namespace KHost.Plugins.Ttml.Tests;

/// <summary>Builds small TTML documents for the tests.</summary>
internal static class Ttml
{
    public const string Namespaces =
        "xmlns=\"http://www.w3.org/ns/ttml\" xmlns:ttm=\"http://www.w3.org/ns/ttml#metadata\" "
        + "xmlns:ttp=\"http://www.w3.org/ns/ttml#parameter\" xmlns:tts=\"http://www.w3.org/ns/ttml#styling\" "
        + "xmlns:itunes=\"http://music.apple.com/lyric-ttml-internal\"";

    /// <summary>A whole document around <paramref name="body"/>'s content.</summary>
    public static string Doc(string body, string rootAttributes = "", string head = "")
        => $"<?xml version=\"1.0\" encoding=\"utf-8\"?><tt {Namespaces} {rootAttributes}><head>{head}</head><body>{body}</body></tt>";

    public static TtmlDocument Parse(string xml)
        => TtmlParser.Parse(xml) ?? throw new InvalidOperationException("Expected a document.");

    /// <summary>The text of a line as the screen would join it.</summary>
    public static string Text(TtmlLine line) => string.Concat(line.Syllables.Select(s => s.Text));
}
