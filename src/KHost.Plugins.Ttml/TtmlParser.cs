using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using KHost.Abstractions.Models;
using KHost.Common.Lyrics;

namespace KHost.Plugins.Ttml;

/// <summary>One row of words on the screen: a whole <c>p</c>, or the part of one between
/// <c>br</c>s.</summary>
/// <param name="Syllables">The lead words, in reading order, never empty.</param>
/// <param name="Voice">Who sings it, when the file says.</param>
/// <param name="Background">The background vocals sung with it (<c>ttm:role="x-bg"</c>), in
/// brackets, as a line of their own; null when there are none.</param>
internal sealed record TtmlLine(IReadOnlyList<LyricSyllable> Syllables, string? Voice, IReadOnlyList<LyricSyllable>? Background = null)
{
    /// <summary>When its first word is sung, lead or background.</summary>
    public double StartSeconds => Syllables.Concat(Background ?? []).Min(s => s.StartSeconds);

    /// <summary>When its last word is done, lead or background.</summary>
    public double EndSeconds => Syllables.Concat(Background ?? []).Max(s => s.EndSeconds);
}

/// <summary>What a TTML file says: its sung rows, in time order.</summary>
internal sealed record TtmlDocument(IReadOnlyList<TtmlLine> Lines, bool HasWordTiming);

/// <summary>Reads W3C TTML (and its older DFXP name), including Apple Music's word-timed files.</summary>
/// <remarks>
/// <list type="bullet">
/// <item>Timing follows the specification's containers: a child's <c>begin</c> and <c>end</c> are
/// relative to its parent's begin (<c>par</c>, the default) or to the end of the sibling before it
/// (<c>timeContainer="seq"</c>); <c>dur</c> gives an end from a begin; an element with no end
/// ends with its last child; a child never outlasts a parent that states an end. Apple Music's
/// files, and the AMLL database's built like them, write absolute times at every level instead,
/// each element's standing on its own (a child may run past its parent's end);
/// <see cref="ReadsAbsolute"/> says how a document is told apart.</item>
/// <item>A <c>p</c> with timed spans is sung word by word (or syllable by syllable); one without
/// has its words spread across its own time by length. Spans separated by white space are
/// separate words, spans touching each other are parts of one word.</item>
/// <item><c>br</c> ends a row; each row is shown as a line of its own.</item>
/// <item><c>ttm:agent</c> on a <c>p</c> (or the <c>div</c>/<c>body</c> around it) names the
/// singer, through the <c>ttm:agent</c> elements in the head when they carry a name.</item>
/// <item>Spans with <c>ttm:role="x-bg"</c> (Apple's background vocals) are a line of their own
/// beside the lead's, in brackets: they overlap the lead in time, so in the same line they would
/// light out of order. A line timed only as a whole keeps them in place, in brackets.
/// <c>x-translation</c> and <c>x-roman</c> spans are not sung words and are dropped.</item>
/// </list>
/// Nothing here throws on a bad file: DOCTYPEs are refused, nothing external is fetched, and
/// anything unreadable gives null.
/// </remarks>
internal static partial class TtmlParser
{
    /// <summary>How long the last word holds when nothing after it says when it ends.</summary>
    internal const double LastWordSeconds = 1.0;

    /// <summary>How long the last line holds when nothing after it says when it ends.</summary>
    internal const double LastLineSeconds = 5;

    /// <summary>The longest an end-less plain line is swept over, so a line before a long break
    /// doesn't crawl through the whole break.</summary>
    internal const double LongestLineSeconds = 8;

    /// <summary>Deeper than any real file nests; what lies beyond is ignored rather than risk the
    /// stack.</summary>
    private const int MaxDepth = 64;

    private static readonly XmlReaderSettings ReaderSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        MaxCharactersInDocument = 16 * 1024 * 1024,
    };

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();

    /// <summary>The document in <paramref name="bytes"/>, in the encoding its byte-order mark or XML
    /// declaration names (UTF-8 when it names none); null when there is nothing to sing.</summary>
    /// <remarks>A byte-order mark wins over a declaration that disagrees, as the XML specification
    /// says. A file that is not in the encoding it claims (Latin-1 bytes under a UTF-8 default, the
    /// usual case) is read once more as Latin-1, which is what older Western tools wrote.</remarks>
    public static TtmlDocument? Parse(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        if (BomEncoding(bytes) is { } bom)
            return Parse(bom.GetString(bytes, bom.GetPreamble().Length, bytes.Length - bom.GetPreamble().Length));

        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = XmlReader.Create(stream, ReaderSettings);
            return Read(reader);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return Parse(Encoding.Latin1.GetString(bytes));
        }
    }

    private static Encoding? BomEncoding(byte[] bytes) => bytes switch
    {
        [0xEF, 0xBB, 0xBF, ..] => Encoding.UTF8,
        [0xFF, 0xFE, ..] => Encoding.Unicode,
        [0xFE, 0xFF, ..] => Encoding.BigEndianUnicode,
        _ => null,
    };

    /// <summary>The document in <paramref name="xml"/>; null when there is nothing to sing.</summary>
    public static TtmlDocument? Parse(string xml)
    {
        ArgumentNullException.ThrowIfNull(xml);

        try
        {
            using var text = new StringReader(xml);
            using var reader = XmlReader.Create(text, ReaderSettings);
            return Read(reader);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static TtmlDocument? Read(XmlReader reader)
    {
        // White space between spans is what separates words, so none of it may be dropped here.
        var document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        if (document.Root is not { } root || root.Name.LocalName != "tt") return null;

        var clock = TtmlTime.ClockOf(root);
        var agents = AgentNames(root);

        var paragraphs = new List<Paragraph>();
        if (root.Elements().FirstOrDefault(e => e.Name.LocalName == "body") is { } body)
            Collect(ResolveBody(root, body, clock), null, agents, paragraphs);

        return Finish(paragraphs);
    }

    // ---- Absolute or parent-relative ----------------------------------------------------

    private const string AppleNamespace = "music.apple.com";

    /// <summary>The AMLL TTML tool's namespace (<c>http://www.example.com/ns/amll</c>).</summary>
    private const string AmllNamespace = "/ns/amll";

    /// <summary>Rounding in the files' millisecond times, never a misfit.</summary>
    private const double FitTolerance = 0.001;

    /// <summary>How many timed elements fall outside their parent when read one way.</summary>
    private sealed class Fit
    {
        public int Misfits { get; set; }
    }

    /// <summary>The body with its times read the way the document means them.</summary>
    private static Node ResolveBody(XElement root, XElement body, TtmlClock clock)
    {
        if (Marked(root)) return Resolve(body, 0, null, null, clock, absolute: true, 0, new Fit());

        var asRelative = new Fit();
        var asAbsolute = new Fit();
        var relative = Resolve(body, 0, null, null, clock, absolute: false, 0, asRelative);
        var absolute = Resolve(body, 0, null, null, clock, absolute: true, 0, asAbsolute);

        return ReadsAbsolute(root, body, asRelative.Misfits, asAbsolute.Misfits) ? absolute : relative;
    }

    /// <summary>Apple's <c>itunes:timing</c> on the root, or the AMLL tool's namespace: writers known
    /// to put every time on the song's own clock.</summary>
    private static bool Marked(XElement root)
        => root.Attributes().Any(a =>
            (a.Name.LocalName == "timing" && a.Name.NamespaceName.Contains(AppleNamespace, StringComparison.OrdinalIgnoreCase))
            || (a.IsNamespaceDeclaration && a.Value.Contains(AmllNamespace, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Whether a document without a mark writes its times on the song's own clock rather than
    /// relative to each parent's begin, as the specification has them.</summary>
    /// <remarks>
    /// The times say which: read the wrong way, children fall outside their parents. Apple-style
    /// times read relative land each span past its <c>p</c>'s end (a span at 26.6 s in a <c>p</c>
    /// from 26.6 s would be at 53.3 s) and are cut to nothing; relative times read absolute put a
    /// child before its parent's begin. So each element that has a time of its own is checked
    /// against its parent both ways (begin before the parent's, or begin or end past an end the
    /// parent states), and the reading with fewer misfits wins.
    /// <list type="bullet">
    /// <item>A tie (nothing nested under a parent with a begin, or every time fits both ways) goes
    /// to the specification, unless the root declares Apple's namespace.</item>
    /// <item>A <c>timeContainer="seq"</c> anywhere means relative: a sequence counts from the
    /// sibling before, which only a relative reading has.</item>
    /// </list>
    /// </remarks>
    private static bool ReadsAbsolute(XElement root, XElement body, int relativeMisfits, int absoluteMisfits)
    {
        if (body.DescendantsAndSelf().Any(e => Plain(e, "timeContainer") == "seq")) return false;
        if (absoluteMisfits != relativeMisfits) return absoluteMisfits < relativeMisfits;

        return root.Attributes().Any(a => a.IsNamespaceDeclaration && a.Value.Contains(AppleNamespace, StringComparison.OrdinalIgnoreCase));
    }

    // ---- Timing -------------------------------------------------------------------------

    /// <summary>An element with its time worked out, absolute, and its content in order: text as
    /// strings, elements as nodes.</summary>
    private sealed class Node(XElement element)
    {
        public XElement Element { get; } = element;
        public string Name { get; } = element.Name.LocalName;
        public double Begin { get; set; }
        public double? End { get; set; }

        /// <summary>Whether the file gives this element a time of its own.</summary>
        public bool Own { get; set; }

        public List<object> Content { get; } = [];
    }

    private static string? Plain(XElement element, string name) => element.Attribute(name)?.Value;

    /// <summary>Resolves <paramref name="element"/> against its parent: <paramref name="parentBegin"/>
    /// and <paramref name="parentEnd"/> are the parent's, and <paramref name="after"/> is where the
    /// element's times count from when the parent is a <c>seq</c> (the previous sibling's end).</summary>
    /// <param name="fit">Counts the elements whose own times fall outside the parent's.</param>
    private static Node Resolve(XElement element, double parentBegin, double? parentEnd, double? after, TtmlClock clock, bool absolute, int depth, Fit fit)
    {
        var node = new Node(element);
        var from = absolute ? 0 : after ?? parentBegin;

        var hasBegin = TtmlTime.TryParse(Plain(element, "begin"), clock, out var begin);
        var hasEnd = TtmlTime.TryParse(Plain(element, "end"), clock, out var end);
        var hasDur = TtmlTime.TryParse(Plain(element, "dur"), clock, out var dur);

        node.Own = hasBegin || hasEnd || hasDur;
        node.Begin = from + (hasBegin ? begin : 0);

        double? explicitEnd = null;
        if (hasEnd) explicitEnd = from + end;
        if (hasDur) explicitEnd = explicitEnd is { } e ? Math.Min(e, node.Begin + dur) : node.Begin + dur;

        if (node.Own && (node.Begin < parentBegin - FitTolerance
                || parentEnd is { } stated && (node.Begin > stated + FitTolerance || explicitEnd > stated + FitTolerance)))
            fit.Misfits++;

        // A child is only on while its parent is, as the specification has it. On the song's own
        // clock each element's times stand alone: Apple-style files end a p with its lead words and
        // let background vocals run on past it.
        if (!absolute && explicitEnd is { } x && parentEnd is { } p) explicitEnd = Math.Min(x, p);
        if (explicitEnd is { } y) explicitEnd = Math.Max(y, node.Begin);

        var seq = Plain(element, "timeContainer") == "seq";
        double? previousEnd = null;
        double? latestEnd = null;

        foreach (var child in element.Nodes())
        {
            if (child is XText text)
            {
                node.Content.Add(text.Value);
                continue;
            }

            if (child is not XElement c || depth >= MaxDepth) continue;

            switch (c.Name.LocalName)
            {
                case "br":
                    node.Content.Add(new Node(c));
                    break;

                case "div" or "p" or "span":
                    var childNode = Resolve(c, node.Begin, explicitEnd, seq ? previousEnd ?? node.Begin : null, clock, absolute, depth + 1, fit);
                    node.Content.Add(childNode);

                    previousEnd = childNode.End ?? childNode.Begin;
                    if (seq)
                        latestEnd = childNode.End;
                    else if (childNode.End is { } ce)
                        latestEnd = latestEnd is { } le ? Math.Max(le, ce) : ce;
                    break;
            }
        }

        // With no end of its own an element runs as long as its children do.
        node.End = explicitEnd ?? latestEnd;
        return node;
    }

    // ---- Paragraphs ---------------------------------------------------------------------

    private sealed class Leaf(string text, double? start, double? end, int row, bool background)
    {
        public string Text { get; set; } = text;
        public double? Start { get; } = start;
        public double? End { get; } = end;
        public int Row { get; } = row;

        /// <summary>Inside a <c>ttm:role="x-bg"</c> span: background vocals.</summary>
        public bool Background { get; } = background;
    }

    private sealed class Paragraph
    {
        public double Begin { get; init; }
        public double? End { get; init; }
        public string? Voice { get; init; }
        public bool VoiceNamed { get; init; }
        public required List<Leaf> Leaves { get; init; }
        public bool WordTimed { get; init; }
        public double Start { get; set; }
    }

    private static void Collect(Node node, string? agentAttribute, IReadOnlyDictionary<string, string> agents, List<Paragraph> into)
    {
        var agent = AgentOf(node.Element) ?? agentAttribute;

        foreach (var child in node.Content.OfType<Node>())
        {
            switch (child.Name)
            {
                case "div":
                    Collect(child, agent, agents, into);
                    break;

                case "p":
                    if (BuildParagraph(child, AgentOf(child.Element) ?? agent, agents) is { } paragraph) into.Add(paragraph);
                    break;
            }
        }
    }

    private static string? AgentOf(XElement element)
        => element.Attributes().FirstOrDefault(a => a.Name.LocalName == "agent" && a.Name.Namespace != XNamespace.None)?.Value;

    private static bool HasRole(XElement element, string role)
        => element.Attributes().Any(a => a.Name.LocalName == "role" && a.Name.Namespace != XNamespace.None
            && a.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains(role, StringComparer.OrdinalIgnoreCase));

    private static Paragraph? BuildParagraph(Node p, string? agent, IReadOnlyDictionary<string, string> agents)
    {
        var leaves = new List<Leaf>();
        var row = 0;
        var backgrounds = new List<(int From, int To)>();

        void Walk(Node node, (double Begin, double? End)? timing, bool background)
        {
            foreach (var item in node.Content)
            {
                if (item is string text)
                {
                    leaves.Add(new Leaf(WhiteSpace().Replace(text, " "), timing?.Begin, timing?.End, row, background));
                }
                else if (item is Node child)
                {
                    if (child.Name == "br") { row++; continue; }

                    // Translations and romanisations repeat the words in other letters.
                    if (HasRole(child.Element, "x-translation") || HasRole(child.Element, "x-roman")) continue;

                    var from = leaves.Count;
                    var isBackground = HasRole(child.Element, "x-bg");
                    Walk(child, child.Own ? (child.Begin, child.End) : timing, background || isBackground);
                    if (isBackground) backgrounds.Add((from, leaves.Count));
                }
            }
        }

        Walk(p, null, false);

        foreach (var (from, to) in backgrounds) Bracket(leaves, from, to);

        var wordTimed = leaves.Any(l => l.Start is not null && l.Text.AsSpan().Trim().Length > 0);
        if (!p.Own && !wordTimed) return null;
        if (!leaves.Any(l => l.Text.AsSpan().Trim().Length > 0)) return null;

        var (voice, named) = VoiceOf(agent, agents);

        return new Paragraph
        {
            Begin = p.Begin,
            End = p.End,
            Voice = voice,
            VoiceNamed = named,
            Leaves = leaves,
            WordTimed = wordTimed,
        };
    }

    /// <summary>Puts brackets round a run of leaves, unless the file already did.</summary>
    private static void Bracket(List<Leaf> leaves, int from, int to)
    {
        var filled = Enumerable.Range(from, to - from).Where(i => leaves[i].Text.AsSpan().Trim().Length > 0).ToList();
        if (filled.Count == 0) return;

        var first = leaves[filled[0]];
        var at = first.Text.Length - first.Text.TrimStart().Length;
        if (first.Text[at] is not ('(' or '（')) first.Text = first.Text.Insert(at, "(");

        var last = leaves[filled[^1]];
        var trimmed = last.Text.TrimEnd();
        if (trimmed[^1] is not (')' or '）')) last.Text = trimmed + ")" + last.Text[trimmed.Length..];
    }

    // ---- Singers ------------------------------------------------------------------------

    /// <summary>The names the head gives its agents, by <c>xml:id</c>.</summary>
    private static Dictionary<string, string> AgentNames(XElement root)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);

        var head = root.Elements().FirstOrDefault(e => e.Name.LocalName == "head");
        if (head is null) return names;

        foreach (var agent in head.Descendants().Where(e => e.Name.LocalName == "agent"))
        {
            var id = agent.Attribute(XNamespace.Xml + "id")?.Value ?? agent.Attribute("id")?.Value;
            if (string.IsNullOrWhiteSpace(id)) continue;

            var nameElements = agent.Elements().Where(e => e.Name.LocalName == "name").ToList();
            var name = (nameElements.FirstOrDefault(n => n.Attribute("type")?.Value == "full") ?? nameElements.FirstOrDefault())?.Value;

            if (!string.IsNullOrWhiteSpace(name)) names.TryAdd(id.Trim(), WhiteSpace().Replace(name.Trim(), " "));
        }

        return names;
    }

    /// <summary>The singer(s) an agent attribute names: their names where the head gives them, the
    /// file's own ids where it doesn't.</summary>
    private static (string? Voice, bool Named) VoiceOf(string? attribute, IReadOnlyDictionary<string, string> agents)
    {
        if (string.IsNullOrWhiteSpace(attribute)) return (null, false);

        var ids = attribute.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(i => i.TrimStart('#')).Distinct().ToList();
        var named = ids.Any(agents.ContainsKey);

        return (string.Join(" & ", ids.Select(i => agents.GetValueOrDefault(i, i))), named);
    }

    // ---- Words --------------------------------------------------------------------------

    private static TtmlDocument? Finish(List<Paragraph> paragraphs)
    {
        foreach (var paragraph in paragraphs)
        {
            paragraph.Start = paragraph.WordTimed
                ? paragraph.Leaves.Where(l => l.Start is not null && l.Text.AsSpan().Trim().Length > 0).Min(l => l.Start!.Value)
                : paragraph.Begin;
        }

        var ordered = paragraphs.OrderBy(p => p.Start).ToList();
        var lines = new List<TtmlLine>();

        for (var i = 0; i < ordered.Count; i++)
        {
            var paragraph = ordered[i];
            var next = ordered.Skip(i + 1).Select(p => (double?)p.Start).FirstOrDefault(s => s > paragraph.Start);

            var rows = paragraph.WordTimed
                ? TimedRows(paragraph)
                : [.. SpreadRows(paragraph, next).Select(r => (Lead: r, Background: (List<LyricSyllable>?)null))];
            lines.AddRange(rows.Where(r => r.Lead.Count > 0).Select(r => new TtmlLine(r.Lead, paragraph.Voice, r.Background)));
        }

        if (lines.Count == 0) return null;

        // A voice that is only the file's own id for the one singer there is tells nobody anything.
        var voices = lines.Select(l => l.Voice).Where(v => v is not null).Distinct().ToList();
        var anyNamed = ordered.Any(p => p.VoiceNamed);
        if (voices.Count < 2 && !anyNamed) lines = [.. lines.Select(l => l with { Voice = null })];

        return new TtmlDocument(
            [.. lines.OrderBy(l => l.StartSeconds)],
            ordered.Any(p => p.WordTimed));
    }

    /// <summary>Syllables in a row of leaves, with the spacing the text carries: a space goes before
    /// the first syllable of each word but the row's first, so touching spans stay one word.</summary>
    private static List<(string Text, Leaf Leaf)> Pieces(IEnumerable<Leaf> leaves)
    {
        var pieces = new List<(string, Leaf)>();
        var space = false;

        foreach (var leaf in leaves)
        {
            var text = leaf.Text;
            if (text.Length == 0) continue;

            if (text[0] == ' ') space = true;

            var core = text.Trim(' ');
            if (core.Length == 0)
            {
                space = true;
                continue;
            }

            pieces.Add(((space && pieces.Count > 0 ? " " : "") + core, leaf));
            space = text[^1] == ' ';
        }

        return pieces;
    }

    /// <summary>A word-timed paragraph's rows, each split into its lead words and its background
    /// vocals; a row with nothing but background vocals sings them as its lead.</summary>
    private static List<(List<LyricSyllable> Lead, List<LyricSyllable>? Background)> TimedRows(Paragraph paragraph)
    {
        var rows = new List<(List<LyricSyllable>, List<LyricSyllable>?)>();

        foreach (var group in paragraph.Leaves.GroupBy(l => l.Row).OrderBy(g => g.Key))
        {
            var lead = TimedSyllables(group.Where(l => !l.Background), paragraph);
            var background = TimedSyllables(group.Where(l => l.Background), paragraph);

            rows.Add(lead.Count > 0 ? (lead, background.Count > 0 ? background : null) : (background, null));
        }

        return rows;
    }

    private static List<LyricSyllable> TimedSyllables(IEnumerable<Leaf> leaves, Paragraph paragraph)
    {
        var pieces = Pieces(leaves);
        var starts = new double?[pieces.Count];
        var ends = new double?[pieces.Count];

        for (var i = 0; i < pieces.Count; i++)
        {
            starts[i] = pieces[i].Leaf.Start;
            ends[i] = pieces[i].Leaf.End;
        }

        // Text outside any timed span (a comma after a word) is sung with the word before it.
        for (var i = 0; i < pieces.Count; i++)
        {
            if (starts[i] is not null) continue;

            starts[i] = i > 0 ? ends[i - 1] ?? starts[i - 1] : starts.Skip(i).FirstOrDefault(s => s is not null) ?? paragraph.Start;
            starts[i] ??= paragraph.Start;
            ends[i] = starts[i];
        }

        var syllables = new List<LyricSyllable>(pieces.Count);
        for (var i = 0; i < pieces.Count; i++)
        {
            var start = starts[i]!.Value;
            var end = ends[i]
                ?? Enumerable.Range(i + 1, pieces.Count - i - 1).Select(j => starts[j]).FirstOrDefault(s => s > start)
                ?? (paragraph.End > start ? paragraph.End : start + LastWordSeconds);

            syllables.Add(new LyricSyllable(start, Math.Max(end!.Value, start), pieces[i].Text));
        }

        return syllables;
    }

    /// <summary>Plain lines: the paragraph's words share its time in proportion to their length,
    /// and a paragraph of several rows shares it between them the same way.</summary>
    private static List<List<LyricSyllable>> SpreadRows(Paragraph paragraph, double? nextStart)
    {
        var start = paragraph.Begin;
        double end;

        if (paragraph.End is { } stated && stated > start)
            end = stated;
        else
            end = Math.Min(nextStart ?? start + LastLineSeconds, start + LongestLineSeconds);

        if (end <= start) end = start + 0.5;

        var rowTexts = paragraph.Leaves
            .GroupBy(l => l.Row).OrderBy(g => g.Key)
            .Select(g => WhiteSpace().Replace(string.Concat(g.Select(l => l.Text)), " ").Trim())
            .Where(t => t.Length > 0)
            .ToList();

        var rowWeights = rowTexts.Select(t => (double)t.Length).ToList();
        var rowTotal = rowWeights.Sum();

        var rows = new List<List<LyricSyllable>>();
        var at = start;

        foreach (var (text, weight) in rowTexts.Zip(rowWeights))
        {
            var rowEnd = at + (end - start) * weight / rowTotal;
            rows.Add([.. LyricSyllables.SpreadByLength(at, rowEnd, text)]);
            at = rowEnd;
        }

        return rows;
    }
}
