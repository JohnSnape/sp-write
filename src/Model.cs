namespace SPWrite;

// ---------------------------------------------------------------------------
// The document model every exporter works from. The parser turns the plain-text
// manuscript into a list of blocks; each block holds inline runs.
// ---------------------------------------------------------------------------

public abstract class Inline { }

/// <summary>A run of text with an optional character style (null = none).</summary>
public sealed class TextRun : Inline
{
    public string Text;
    public string? CharStyle;
    public TextRun(string text, string? charStyle) { Text = text; CharStyle = charStyle; }
}

/// <summary>A footnote anchored at this point; its content is one paragraph.</summary>
public sealed class FootnoteRun : Inline
{
    public List<Inline> Content;
    public FootnoteRun(List<Inline> content) { Content = content; }
}

/// <summary>An index marker. Levels = ["Topic"] or ["Topic", "subtopic"].</summary>
public sealed class IndexRun : Inline
{
    public string[] Levels;
    public IndexRun(string[] levels) { Levels = levels; }
}

public abstract class Block
{
    public int SourceLine;          // 1-based line in the manuscript
    public bool PageBreakBefore;
}

public sealed class Paragraph : Block
{
    public string Style;
    public List<Inline> Runs;
    /// <summary>Which command produced it (".H1", ".CODE" ...), used to pick default looks.</summary>
    public string Command;
    public Paragraph(string style, List<Inline> runs, string command)
    {
        Style = style; Runs = runs; Command = command;
    }
}

public sealed class Table : Block
{
    public List<List<List<Inline>>> Rows = new();   // row -> cell -> runs
    public bool HasHeader = true;
    public string BodyStyle = "Table Body";
    public string HeadStyle = "Table Head";
    public int ColumnCount => Rows.Count == 0 ? 0 : Rows.Max(r => r.Count);

    /// <summary>
    /// Share of the width for each column, from the longest text in it (damped so one
    /// long cell doesn't starve the others), at least 8% each.
    /// </summary>
    public double[] ColumnShares()
    {
        int cols = Math.Max(1, ColumnCount);
        var w = new double[cols];
        for (int c = 0; c < cols; c++)
        {
            int longest = 1;
            foreach (var row in Rows)
                if (c < row.Count)
                    longest = Math.Max(longest, row[c].OfType<TextRun>().Sum(t => t.Text.Length));
            w[c] = Math.Pow(longest + 4, 0.8);
        }
        double sum = w.Sum();
        for (int c = 0; c < cols; c++) w[c] = Math.Max(0.08, w[c] / sum);
        sum = w.Sum();
        return w.Select(x => x / sum).ToArray();
    }
}

public sealed class Manuscript
{
    public List<Block> Blocks = new();

    /// <summary>Every paragraph style used, with the command that first used it.</summary>
    public IEnumerable<(string Style, string Command)> ParagraphStyles()
    {
        var seen = new HashSet<string>();
        foreach (var b in Blocks)
        {
            if (b is Paragraph p)
            {
                if (seen.Add(p.Style)) yield return (p.Style, p.Command);
                foreach (var fn in Footnotes(p.Runs))
                    if (seen.Add(fn.Style)) yield return (fn.Style, "@footnote");
            }
            else if (b is Table t)
            {
                if (t.HasHeader && seen.Add(t.HeadStyle)) yield return (t.HeadStyle, "@tablehead");
                if (seen.Add(t.BodyStyle)) yield return (t.BodyStyle, ".TABLE");
            }
        }
    }

    public string FootnoteStyle = "Footnote";

    IEnumerable<(string Style, int _)> Footnotes(List<Inline> runs)
    {
        foreach (var r in runs)
            if (r is FootnoteRun) yield return (FootnoteStyle, 0);
    }

    /// <summary>Every character style used anywhere, in first-use order.</summary>
    public IEnumerable<string> CharacterStyles()
    {
        var seen = new HashSet<string>();
        foreach (var runs in AllRunLists())
            foreach (var s in Walk(runs))
                if (s is TextRun t && t.CharStyle != null && seen.Add(t.CharStyle))
                    yield return t.CharStyle;
    }

    public IEnumerable<IndexRun> IndexMarkers()
    {
        foreach (var runs in AllRunLists())
            foreach (var s in Walk(runs))
                if (s is IndexRun ix) yield return ix;
    }

    IEnumerable<List<Inline>> AllRunLists()
    {
        foreach (var b in Blocks)
        {
            if (b is Paragraph p) yield return p.Runs;
            else if (b is Table t)
                foreach (var row in t.Rows)
                    foreach (var cell in row) yield return cell;
        }
    }

    static IEnumerable<Inline> Walk(List<Inline> runs)
    {
        foreach (var r in runs)
        {
            yield return r;
            if (r is FootnoteRun f)
                foreach (var x in Walk(f.Content)) yield return x;
        }
    }
}
