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
/// <item>A row's background vocals are on the same page, as a smaller line in the lane under the
/// lead's (they overlap the lead in time), and the page takes both lanes.</item>
/// <item>A row never leaves before its own last word: a lane is only taken from a row that is done.
/// When both middle lanes are still being sung as a row starts (singers overlapping in a duet), or
/// the free one would show it less than <see cref="LeastAheadSeconds"/> early, it goes into the
/// nearest lane below them or above them that shows it in time. So a third row appears rather than being late or cutting a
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
    private const double BackgroundLineHeight = 36;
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
                Lines = lines[i].Background is { } background
                    ?
                    [
                        new LyricLine { Position = BoxFor(lanes[i][0]), Alignment = LyricAlignment.Center, Syllables = lines[i].Syllables },
                        new LyricLine { Position = BackgroundBoxFor(lanes[i][1]), Alignment = LyricAlignment.Center, Syllables = background },
                    ]
                    : [new LyricLine { Position = BoxFor(lanes[i][0]), Alignment = LyricAlignment.Center, Syllables = lines[i].Syllables }],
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
            IsRightToLeft = lines.Any(l => l.Syllables.Concat(l.Background ?? []).Any(s => RightToLeftLetter().IsMatch(s.Text))),
        };
    }

    /// <summary>When each row shows and the lanes it takes, top to bottom; rows are in time order. A
    /// row with background vocals takes two, the lane under its own when that is free.</summary>
    private static (double[] From, double[] Until, int[][] Lanes) Schedule(IReadOnlyList<TtmlLine> lines)
    {
        var from = new double[lines.Count];
        var until = new double[lines.Count];
        var lanes = new int[lines.Count][];

        // The row last given each lane, or -1.
        var occupant = Enumerable.Repeat(-1, LaneTops.Length).ToArray();

        for (var i = 0; i < lines.Count; i++)
        {
            var start = lines[i].StartSeconds;
            var height = lines[i].Background is null ? 1 : 2;

            // A lane is free once its row's last word is done; the row then goes when this one is
            // due, or a beat after its last word, whichever is first.
            bool Free(int[] set) => set.All(l => occupant[l] < 0 || lines[occupant[l]].EndSeconds <= start);
            double FromIn(int[] set) => set.Max(l => Math.Max(Math.Max(0, start - ShowAheadSeconds),
                occupant[l] < 0 ? 0 : Math.Min(lines[occupant[l]].EndSeconds + HoldSeconds, start)));
            double DoneAt(int[] set) => set.Max(l => occupant[l] < 0 ? 0 : lines[occupant[l]].EndSeconds);

            // Lanes side by side, from the top of each: the middle pair's first, then the outer ones.
            var together = MiddleLanes.Concat(OuterLanes)
                .Where(top => top + height <= LaneTops.Length)
                .Select(top => Enumerable.Range(top, height).ToArray())
                .ToList();

            // The middle pair when it shows the row in time to read; else the nearest outer lanes
            // that do; else whichever shows it soonest.
            bool InTime(int[] set) => start - FromIn(set) >= LeastAheadSeconds;
            var free = together.Where(Free).ToList();
            var chosen = free.Where(s => MiddleLanes.Contains(s[0])).OrderBy(FromIn).ThenBy(s => s[0]).Take(1).FirstOrDefault(InTime)
                ?? free.FirstOrDefault(InTime)
                ?? free.OrderBy(FromIn).FirstOrDefault();

            // Background vocals go in any free lane below or above, apart from their lead, rather
            // than cut a row short.
            if (chosen is null && height == 2)
            {
                var single = Enumerable.Range(0, LaneTops.Length).Where(l => Free([l])).ToList();
                chosen = single.SelectMany(a => single.Where(b => b > a).Select(b => new[] { a, b })).OrderBy(FromIn).FirstOrDefault();
            }

            // More singers at once than lanes: the lanes done soonest are cut short. No real song
            // gets here.
            chosen ??= together.OrderBy(DoneAt).First();

            from[i] = FromIn(chosen);
            foreach (var l in chosen)
            {
                if (occupant[l] >= 0) until[occupant[l]] = Math.Min(until[occupant[l]], from[i]);
                occupant[l] = i;
            }

            lanes[i] = chosen;
            until[i] = lines[i].EndSeconds + HoldSeconds;
        }

        return (from, until, lanes);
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

    /// <summary>Background vocals: the lane under the lead's, at the top of it and smaller, so they
    /// read as the lead's echo.</summary>
    private static LyricBox BackgroundBoxFor(int lane)
        => new(SideMargin, LaneTops[lane], Bounds.Width - 2 * SideMargin, BackgroundLineHeight);
}
