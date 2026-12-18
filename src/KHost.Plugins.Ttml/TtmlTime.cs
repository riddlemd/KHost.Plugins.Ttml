using System.Globalization;
using System.Text.RegularExpressions;

namespace KHost.Plugins.Ttml;

/// <summary>The rates a document's frame and tick counts are measured in (<c>ttp:frameRate</c> and
/// friends on the root <c>tt</c> element).</summary>
/// <param name="FrameRate">Frames per second, after <c>ttp:frameRateMultiplier</c>.</param>
/// <param name="SubFrameRate">Sub-frames per frame.</param>
/// <param name="TickRate">Ticks per second.</param>
internal readonly record struct TtmlClock(double FrameRate, double SubFrameRate, double TickRate)
{
    /// <summary>What the specification says a document without those attributes uses.</summary>
    public static readonly TtmlClock Default = new(30, 1, 1);
}

/// <summary>Reads a TTML time expression into seconds.</summary>
/// <remarks>
/// <list type="bullet">
/// <item>Clock time: <c>hh:mm:ss</c>, <c>hh:mm:ss.fraction</c>, <c>hh:mm:ss:frames</c> and
/// <c>hh:mm:ss:frames.subframes</c>.</item>
/// <item>Offset time: a number and a metric, <c>h m s ms f t</c> (<c>12.3s</c>, <c>450ms</c>,
/// <c>1.5m</c>, <c>30f</c>, <c>9000t</c>). Frames use the frame rate, ticks the tick rate.</item>
/// <item>Two forms the specification does not allow but Apple Music's files use, taken as what
/// they plainly mean: <c>m:ss.fff</c> (<c>1:12.350</c>) and a bare number of seconds
/// (<c>12.350</c>).</item>
/// </list>
/// Anything else (<c>wallclock(...)</c>, negatives, junk) is refused, and the caller treats the
/// attribute as absent.
/// </remarks>
internal static partial class TtmlTime
{
    /// <summary>No song is this long; a bigger number is a typo, and would only upset the layout.</summary>
    private const double Largest = 1e6;

    [GeneratedRegex(@"^(\d+):(\d{1,2}):(\d{1,2})(?:\.(\d+)|:(\d+)(?:\.(\d+))?)?$")]
    private static partial Regex ClockTime();

    [GeneratedRegex(@"^(\d+):(\d{1,2})(?:\.(\d+))?$")]
    private static partial Regex MinutesSeconds();

    [GeneratedRegex(@"^(\d+(?:\.\d*)?|\.\d+)(ms|h|m|s|f|t)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Offset();

    public static bool TryParse(string? expression, TtmlClock clock, out double seconds)
    {
        seconds = 0;
        if (expression is null) return false;

        var text = expression.Trim();
        if (text.Length == 0) return false;

        double value;

        if (ClockTime().Match(text) is { Success: true } clockTime)
        {
            var g = clockTime.Groups;
            var minutes = Number(g[2].Value);
            var secs = Number(g[3].Value);
            if (minutes >= 60 || secs > 60) return false;

            value = Number(g[1].Value) * 3600 + minutes * 60 + secs;

            if (g[4].Success)
                value += Fraction(g[4].Value);
            else if (g[5].Success)
            {
                value += Number(g[5].Value) / clock.FrameRate;
                if (g[6].Success) value += Fraction(g[6].Value) * (1 / clock.FrameRate);
            }
        }
        else if (MinutesSeconds().Match(text) is { Success: true } minSec)
        {
            var g = minSec.Groups;
            var secs = Number(g[2].Value);
            if (secs > 60) return false;

            value = Number(g[1].Value) * 60 + secs + (g[3].Success ? Fraction(g[3].Value) : 0);
        }
        else if (Offset().Match(text) is { Success: true } offset)
        {
            var count = double.Parse(offset.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

            value = offset.Groups[2].Value.ToLowerInvariant() switch
            {
                "h" => count * 3600,
                "m" => count * 60,
                "ms" => count / 1000,
                "f" => count / clock.FrameRate,
                "t" => count / clock.TickRate,
                _ => count, // "s", or no metric at all
            };
        }
        else
        {
            return false;
        }

        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0 || value > Largest) return false;

        seconds = value;
        return true;
    }

    private static double Number(string digits)
        => double.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);

    /// <summary>"5" after a point is a half; "250" a quarter.</summary>
    private static double Fraction(string digits)
        => double.Parse("0." + digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    /// <summary>The clock a document's root element describes.</summary>
    public static TtmlClock ClockOf(System.Xml.Linq.XElement root)
    {
        var frameRate = Positive(Attribute(root, "frameRate")) ?? 30;
        var subFrameRate = Positive(Attribute(root, "subFrameRate")) ?? 1;

        // "1000 1001" is the 29.97 of NTSC: the rate is scaled by the first over the second.
        var multiplier = 1.0;
        if (Attribute(root, "frameRateMultiplier") is { } m)
        {
            var parts = m.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && Positive(parts[0]) is { } n && Positive(parts[1]) is { } d)
                multiplier = n / d;
        }

        // Ticks default to the frame and sub-frame rates multiplied when the document sets a
        // frame rate, and to one a second when it does not.
        var tickRate = Positive(Attribute(root, "tickRate"))
            ?? (Positive(Attribute(root, "frameRate")) is null ? 1 : frameRate * subFrameRate);

        return new TtmlClock(frameRate * multiplier, subFrameRate, tickRate);
    }

    private static string? Attribute(System.Xml.Linq.XElement element, string localName)
        => element.Attributes().FirstOrDefault(a => a.Name.LocalName == localName && a.Name.Namespace != System.Xml.Linq.XNamespace.Xmlns)?.Value;

    private static double? Positive(string? text)
        => text is not null
            && double.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
            && v > 0 && v < 1e9
                ? v
                : null;
}
