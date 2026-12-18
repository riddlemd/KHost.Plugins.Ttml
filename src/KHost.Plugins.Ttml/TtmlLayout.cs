using System.Text.RegularExpressions;
using KHost.Abstractions.Models;

namespace KHost.Plugins.Ttml;

/// <summary>Lays a TTML file's rows out as two rolling lines, the way a karaoke screen shows them.</summary>
/// <remarks>
/// TTML can place text in regions (<c>tts:origin</c>, <c>tts:extent</c>), but those describe
/// subtitles over video, and a lyrics file's regions are mostly one box at the bottom. Nothing of
/// that is used: every row is a page of its own in a lane, one of a stack of fixed heights.
/// <list type="bullet">
/// <item>Rows take the two middle lanes, top and bottom, in turn: a row goes into the one whose
/// last row has been sung, appears once that row has gone and no more than
/// <see cref="ShowAheadSeconds"/> early, and goes <see cref="HoldSeconds"/> after its last word (or
/// when the next row in its lane is due, whichever is first), so the singer reads the next row
/// while singing this one.</item>
/// <item>A row never leaves before its own last word: a lane is only taken from a row that is done.
/// When both middle lanes are still being sung as a row starts (singers overlapping in a duet), or
/// the free one would show it less than <see cref="LeastAheadSeconds"/> early, it goes into a lane
/// below them or above them instead. So a third row appears rather than being late or cutting a
/// row short; the screen is back to two as soon as the overlap is over.</item>
/// </list>
///
/// Every box runs the page's width inside its margins and asks for <see cref="LyricAlignment.Center"/>:
/// the display sizes the words to the box's height, shrinks them only to fit, and centres them, so
/// nothing here guesses how wide the words will draw in fonts it has never seen.
/// </remarks>
internal static partial class TtmlLayout
{
    /// <summary>The page the boxes are measured in; the screen scales it to fit.</summary>
    internal static readonly LyricBox Bounds = new(0, 0, 640, 360);

    /// <summary>How early a row may appear in its slot.</summary>
    internal const double ShowAheadSeconds = 4;

    /// <summary>How long a row stays after its last word.</summary>
    internal const double HoldSeconds = 0.5;

    /// <summary>Less warning than this in a middle lane, and a free outer lane is used instead.</summary>
    internal const double LeastAheadSeconds = 1;

    /// <summary>A silence this long before a row gets a count-in bar.</summary>
    internal const double CountInGapSeconds = 8;

    private const double LineHeight = 48;
    private const double LaneGap = 8;
    private const double SideMargin = 20;

    /// <summary>The lanes' tops, top to bottom. The rolling two are the middle pair; the rest are
    /// there for overlaps.</summary>
    private static readonly double[] LaneTops = [16, 72, 128, 184, 240, 296];

    /// <summary>The middle pair, which rows take in turn.</summary>
    private static readonly int[] MiddleLanes = [2, 3];

    /// <summary>The overlap lanes, nearest the middle pair first: below it, then above.</summary>
    private static readonly int[] OuterLanes = [4, 5, 1, 0];

    private static readonly double TopSlotY = LaneTops[MiddleLanes[0]];

    [GeneratedRegex(@"[\p{IsHebrew}\p{IsArabic}]")]
    private static partial Regex RightToLeftLetter();

    public static TimedLyrics? Lay(TtmlDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var lines = document.Lines;
        if (lines.Count == 0) return null;

        var (from, until, lanes) = Schedule(lines);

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
                        Position = BoxFor(lanes[i]),
                        Alignment = LyricAlignment.Center,
                        Syllables = lines[i].Syllables,
                    },
                ],
            });
        }

        // A row moved to an outer lane can appear before one sung ahead of it.
        pages = [.. pages.OrderBy(p => p.ShowFromSeconds)];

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

    /// <summary>When each row shows and in which lane; rows are in time order.</summary>
    private static (double[] From, double[] Until, int[] Lane) Schedule(IReadOnlyList<TtmlLine> lines)
    {
        var from = new double[lines.Count];
        var until = new double[lines.Count];
        var lane = new int[lines.Count];

        // The row last given each lane, or -1.
        var occupant = Enumerable.Repeat(-1, LaneTops.Length).ToArray();

        for (var i = 0; i < lines.Count; i++)
        {
            var start = lines[i].StartSeconds;

            // A lane is free once its row's last word is done; the row then goes when this one is
            // due, or a beat after its last word, whichever is first.
            bool Free(int l) => occupant[l] < 0 || lines[occupant[l]].EndSeconds <= start;
            double FromIn(int l) => Math.Max(Math.Max(0, start - ShowAheadSeconds),
                occupant[l] < 0 ? 0 : Math.Min(lines[occupant[l]].EndSeconds + HoldSeconds, start));

            var middle = MiddleLanes.Where(Free).OrderBy(FromIn).ThenBy(l => l).Cast<int?>().FirstOrDefault();
            var chosen = middle is { } m && start - FromIn(m) >= LeastAheadSeconds
                ? m
                : MiddleLanes.Concat(OuterLanes).Where(Free).OrderBy(FromIn).Cast<int?>().FirstOrDefault();

            // Six singers at once: the lane done soonest is cut short. No real song gets here.
            chosen ??= Enumerable.Range(0, LaneTops.Length).OrderBy(l => lines[occupant[l]].EndSeconds).First();

            var c = chosen.Value;
            from[i] = FromIn(c);
            if (occupant[c] >= 0) until[occupant[c]] = Math.Min(until[occupant[c]], from[i]);

            lane[i] = c;
            until[i] = lines[i].EndSeconds + HoldSeconds;
            occupant[c] = i;
        }

        return (from, until, lane);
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

    /// <summary>The page's width inside its margins, in the lane.</summary>
    private static LyricBox BoxFor(int lane)
        => new(SideMargin, LaneTops[lane], Bounds.Width - 2 * SideMargin, LineHeight);
}
