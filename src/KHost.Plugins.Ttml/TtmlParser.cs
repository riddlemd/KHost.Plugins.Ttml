using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace KHost.Plugins.Ttml;

/// <summary>One syllable as the file times it.</summary>
/// <param name="StartSeconds">When it is sung.</param>
/// <param name="EndSeconds">When it is done.</param>
/// <param name="Text">The syllable, carrying the space before it when it starts a word.</param>
internal sealed record TtmlSyllable(double StartSeconds, double EndSeconds, string Text);

/// <summary>One row of words on the screen: a whole <c>p</c>, or the part of one between
/// <c>br</c>s.</summary>
/// <param name="Syllables">In reading order, never empty.</param>
/// <param name="Voice">Who sings it, when the file says.</param>
internal sealed record TtmlLine(IReadOnlyList<TtmlSyllable> Syllables, string? Voice)
{
    public double StartSeconds => Syllables.Min(s => s.StartSeconds);

    public double EndSeconds => Syllables.Max(s => s.EndSeconds);
}

/// <summary>What a TTML file says: its sung rows, in time order.</summary>
internal sealed record TtmlDocument(IReadOnlyList<TtmlLine> Lines, bool HasWordTiming);

/// <summary>Reads W3C TTML (and its older DFXP name), including Apple Music's word-timed files.</summary>
/// <remarks>
/// <list type="bullet">
/// <item>Files marked <c>itunes:timing</c> (Apple Music's) carry absolute times throughout and
/// are read that way. Otherwise timing follows the specification's containers: a child's <c>begin</c> and <c>end</c> are
/// relative to its parent's begin (<c>par</c>, the default) or to the end of the sibling before it
/// (<c>timeContainer="seq"</c>); <c>dur</c> gives an end from a begin; an element with no end
/// ends with its last child; a child never outlasts a parent that states an end.</item>
/// <item>A <c>p</c> with timed spans is sung word by word (or syllable by syllable); one without
/// has its words spread across its own time by length. Spans separated by white space are
/// separate words, spans touching each other are parts of one word.</item>
/// <item><c>br</c> ends a row; each row is shown as a line of its own.</item>
/// <item><c>ttm:agent</c> on a <c>p</c> (or the <c>div</c>/<c>body</c> around it) names the
/// singer, through the <c>ttm:agent</c> elements in the head when they carry a name.</item>
/// <item>Spans with <c>ttm:role="x-bg"</c> (Apple's background vocals) are sung in the line, in
/// brackets. <c>x-translation</c> and <c>x-roman</c> spans are not sung words and are dropped.</item>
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

        // Apple Music marks its files with itunes:timing, and writes every time on the song's own
        // clock, even inside a div or p that has a begin: read to the specification those would
        // all land late by their parents' begins.
        var absolute = root.Attributes().Any(a => a.Name.LocalName == "timing" && a.Name.NamespaceName.Contains("music.apple.com", StringComparison.OrdinalIgnoreCase));

        var paragraphs = new List<Paragraph>();
        if (root.Elements().FirstOrDefault(e => e.Name.LocalName == "body") is { } body)
            Collect(Resolve(body, 0, null, null, clock, absolute, 0), null, agents, paragraphs);

        return Finish(paragraphs);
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
    private static Node Resolve(XElement element, double parentBegin, double? parentEnd, double? after, TtmlClock clock, bool absolute, int depth)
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
        // A child is only on while its parent is.
        if (explicitEnd is { } x && parentEnd is { } p) explicitEnd = Math.Min(x, p);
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
                    var childNode = Resolve(c, node.Begin, explicitEnd, seq ? previousEnd ?? node.Begin : null, clock, absolute, depth + 1);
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

    private sealed class Leaf(string text, double? start, double? end, int row)
    {
        public string Text { get; set; } = text;
        public double? Start { get; } = start;
        public double? End { get; } = end;
        public int Row { get; } = row;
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

        void Walk(Node node, (double Begin, double? End)? timing)
        {
            foreach (var item in node.Content)
            {
                if (item is string text)
                {
                    leaves.Add(new Leaf(WhiteSpace().Replace(text, " "), timing?.Begin, timing?.End, row));
                }
                else if (item is Node child)
                {
                    if (child.Name == "br") { row++; continue; }

                    // Translations and romanisations repeat the words in other letters.
                    if (HasRole(child.Element, "x-translation") || HasRole(child.Element, "x-roman")) continue;

                    var from = leaves.Count;
                    Walk(child, child.Own ? (child.Begin, child.End) : timing);
                    if (HasRole(child.Element, "x-bg")) backgrounds.Add((from, leaves.Count));
                }
            }
        }

        Walk(p, null);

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

            var rows = paragraph.WordTimed ? TimedRows(paragraph) : SpreadRows(paragraph, next);
            lines.AddRange(rows.Where(r => r.Count > 0).Select(r => new TtmlLine(r, paragraph.Voice)));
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

    private static List<List<TtmlSyllable>> TimedRows(Paragraph paragraph)
    {
        var rows = new List<List<TtmlSyllable>>();

        foreach (var group in paragraph.Leaves.GroupBy(l => l.Row).OrderBy(g => g.Key))
        {
            var pieces = Pieces(group);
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

            var syllables = new List<TtmlSyllable>(pieces.Count);
            for (var i = 0; i < pieces.Count; i++)
            {
                var start = starts[i]!.Value;
                var end = ends[i]
                    ?? Enumerable.Range(i + 1, pieces.Count - i - 1).Select(j => starts[j]).FirstOrDefault(s => s > start)
                    ?? (paragraph.End > start ? paragraph.End : start + LastWordSeconds);

                syllables.Add(new TtmlSyllable(start, Math.Max(end!.Value, start), pieces[i].Text));
            }

            rows.Add(syllables);
        }

        return rows;
    }

    /// <summary>Plain lines: the paragraph's words share its time in proportion to their length,
    /// and a paragraph of several rows shares it between them the same way.</summary>
    private static List<List<TtmlSyllable>> SpreadRows(Paragraph paragraph, double? nextStart)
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

        var rows = new List<List<TtmlSyllable>>();
        var at = start;

        for (var r = 0; r < rowTexts.Count; r++)
        {
            var rowEnd = at + (end - start) * rowWeights[r] / rowTotal;

            var pieces = Regex.Split(rowTexts[r], @"(?<=\S)(?=\s)").Where(p => p.Length > 0).ToList();
            var weights = pieces.Select(p => Math.Max(1, p.Trim().Length)).ToList();
            var total = (double)weights.Sum();

            var words = new List<TtmlSyllable>(pieces.Count);
            var cursor = at;
            for (var i = 0; i < pieces.Count; i++)
            {
                var span = (rowEnd - at) * weights[i] / total;
                words.Add(new TtmlSyllable(cursor, cursor + span, pieces[i]));
                cursor += span;
            }

            rows.Add(words);
            at = rowEnd;
        }

        return rows;
    }
}
