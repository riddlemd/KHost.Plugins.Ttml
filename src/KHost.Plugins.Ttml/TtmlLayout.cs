using System.Text.RegularExpressions;
using KHost.Abstractions.Models;

namespace KHost.Plugins.Ttml;

/// <summary>Lays a TTML file's rows out as two rolling lines, the way a karaoke screen shows them.</summary>
/// <remarks>
/// TTML can place text in regions (<c>tts:origin</c>, <c>tts:extent</c>), but those describe
/// subtitles over video, and a lyrics file's regions are mostly one box at the bottom. Nothing of
/// that is used: every row is a page of its own with a fixed slot, top or bottom, taken in turn.
/// A row appears once its slot is free (the row two before it has been sung) and no more than
/// <see cref="ShowAheadSeconds"/> early, and goes shortly after its last word, so the singer reads
/// the next row while singing this one.
///
/// The screen draws a row from its box's left edge and only shrinks text to fit, so centring is
/// done here from an estimate of the text's width at the screen's weight of sans-serif.
/// </remarks>
internal static partial class TtmlLayout
{
    /// <summary>The page the boxes are measured in; the screen scales it to fit.</summary>
    internal static readonly LyricBox Bounds = new(0, 0, 640, 360);

    /// <summary>How early a row may appear in its slot.</summary>
    internal const double ShowAheadSeconds = 4;

    /// <summary>How long a row stays after its last word.</summary>
    internal const double HoldSeconds = 0.5;

    /// <summary>A silence this long before a row gets a count-in bar.</summary>
    internal const double CountInGapSeconds = 8;

    private const double LineHeight = 48;
    private const double TopSlotY = 128;
    private const double SlotGap = 8;
    private const double SideMargin = 20;

    // The screen draws at 0.82 of the box's height in a 600-weight sans-serif, whose average
    // character runs a little over half its size.
    private const double CharWidthPerHeight = 0.82 * 0.56;

    [GeneratedRegex(@"[\p{IsHebrew}\p{IsArabic}]")]
    private static partial Regex RightToLeftLetter();

    public static TimedLyrics? Lay(TtmlDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var lines = document.Lines;
        if (lines.Count == 0) return null;

        var from = new double[lines.Count];
        var until = new double[lines.Count];

        for (var i = 0; i < lines.Count; i++)
        {
            var sameSlotBefore = i >= 2 ? until[i - 2] : 0;
            from[i] = Math.Max(sameSlotBefore, Math.Max(0, lines[i].StartSeconds - ShowAheadSeconds));

            var nextSameSlot = i + 2 < lines.Count ? lines[i + 2].StartSeconds : double.MaxValue;
            until[i] = Math.Max(from[i], Math.Min(lines[i].EndSeconds + HoldSeconds, nextSameSlot));
        }

        var pages = new List<LyricPage>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            pages.Add(new LyricPage
            {
                ShowFromSeconds = from[i],
                ShowUntilSeconds = until[i],
                Voice = lines[i].Voice,
                Lines =
                [
                    new LyricLine
                    {
                        Position = BoxFor(lines[i], slot: i % 2),
                        Syllables = [.. lines[i].Syllables.Select(s => new LyricSyllable(s.StartSeconds, s.EndSeconds, s.Text))],
                    },
                ],
            });
        }

        var lastEnd = lines.Max(l => l.EndSeconds);

        return new TimedLyrics
        {
            DurationSeconds = lastEnd + 1,
            Bounds = Bounds,
            Pages = pages,
            CountIns = CountIns(lines),
            IsRightToLeft = lines.Any(l => l.Syllables.Any(s => RightToLeftLetter().IsMatch(s.Text))),
        };
    }

    /// <summary>A bar over the top slot through the last few seconds of every long silence.</summary>
    private static List<LyricCountIn> CountIns(IReadOnlyList<TtmlLine> lines)
    {
        var bars = new List<LyricCountIn>();
        var silenceFrom = 0.0;

        foreach (var line in lines)
        {
            if (line.StartSeconds - silenceFrom >= CountInGapSeconds)
            {
                bars.Add(new LyricCountIn
                {
                    StartSeconds = line.StartSeconds - 3,
                    EndSeconds = line.StartSeconds,
                    Position = new LyricBox(Bounds.Width / 2 - 100, TopSlotY - 28, 200, 12),
                    StepSeconds = 1,
                    Steps = 3,
                });
            }

            silenceFrom = Math.Max(silenceFrom, line.EndSeconds);
        }

        return bars;
    }

    private static LyricBox BoxFor(TtmlLine line, int slot)
    {
        var characters = line.Syllables.Sum(s => s.Text.Length);
        var width = Math.Min(Bounds.Width - 2 * SideMargin, Math.Max(LineHeight, characters * LineHeight * CharWidthPerHeight));
        var y = TopSlotY + slot * (LineHeight + SlotGap);

        return new LyricBox((Bounds.Width - width) / 2, y, width, LineHeight);
    }
}
