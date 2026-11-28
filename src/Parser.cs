using System.Text;

namespace SPWrite;

public enum LineKind { Blank, Text, Command, Code, TableRow, Comment, Error }
public enum HlKind { Command, Marker, Note, InlineCode }

/// <summary>What the editor shows for one manuscript line: gutter label, color, problems.</summary>
public sealed class LineInfo
{
    public LineKind Kind;
    public bool Heading;            // shown bold in the editor
    public string Label = "";
    public string? Error;
    public List<(int Start, int Length, HlKind Kind)> Highlights = new();
    public bool HasAnchor;          // the line holds an {anchor:}; the style column marks it
}

public sealed class ParseResult
{
    public Manuscript Doc = new();
    public LineInfo[] Lines = Array.Empty<LineInfo>();
    /// <summary>Every {link:} with the 0-based line it is on, for LinkCheck.</summary>
    public List<(int Line, string Target)> LinkSites = new();
    public IEnumerable<(int Line, string Message)> Errors =>
        Lines.Select((l, i) => (i + 1, l.Error)).Where(x => x.Error != null).Select(x => (x.Item1, x.Error!));
}

/// <summary>
/// Turns SP-Write markup into a Manuscript.
///
///   .CMD text      a paragraph in the command's style
///   .CMD           (alone) the next text line takes that style
///   plain line     a Body paragraph (or the enclosing .BOX style)
///   .CODE ... .END listing lines, kept as typed; only **typed code** is marked
///   .TABLE ... .END  rows with cells split by |
///   **b** *i* ***bi*** `code` [^footnote] [#index; sub]   inline markup
///   \x             a literal x for any of  \ * ` [ ] | .  (a leading \. starts a line with a dot)
/// </summary>
public sealed class Parser
{
    readonly Settings _s;
    public Parser(Settings s) { _s = s; }

    sealed class Frame
    {
        public CommandDef Def = null!;
        public int OpenLine;          // 0-based
        public Table? Table;
    }

    ParseResult _res = null!;
    int _line;                                   // 0-based line being parsed
    readonly Dictionary<string, int> _anchorLines = new(StringComparer.Ordinal);

    public ParseResult Parse(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var res = _res = new ParseResult { Lines = new LineInfo[lines.Length] };
        _anchorLines.Clear();
        var doc = res.Doc;
        doc.FootnoteStyle = _s.StyleOf("@footnote", "footnote");
        var stack = new Stack<Frame>();
        CommandDef? pending = null;     // a para command given alone on its line
        bool pendingBreak = false;
        int sheetLine = Settings.FirstContentLine(lines);   // where .STYLESHEET may go

        void Add(Block b)
        {
            if (pendingBreak) { b.PageBreakBefore = true; pendingBreak = false; }
            doc.Blocks.Add(b);
        }

        for (int i = 0; i < lines.Length; i++)
        {
            var raw = lines[i];
            var info = res.Lines[i] = new LineInfo();
            var top = stack.Count > 0 ? stack.Peek() : null;

            // ---- inside a listing: everything is text until .END
            if (top?.Def.Kind == CmdKind.Code)
            {
                if (IsEnd(raw))
                {
                    stack.Pop();
                    info.Kind = LineKind.Command; info.Label = "end " + top.Def.Name.TrimStart('.').ToLowerInvariant();
                    info.Highlights.Add((raw.IndexOf('.'), 4, HlKind.Command));
                    continue;
                }
                // \.END inside a listing prints .END without closing the block
                if (raw.TrimStart().StartsWith("\\.END", StringComparison.OrdinalIgnoreCase) && raw.Trim().Length == 5)
                {
                    int bs = raw.IndexOf('\\');
                    info.Highlights.Add((bs, 1, HlKind.Marker));
                    Add(new Paragraph(top.Def.Style, new List<Inline> { new TextRun(raw.Remove(bs, 1), null) }, top.Def.Name) { SourceLine = i + 1 });
                    info.Kind = LineKind.Code; info.Label = top.Def.Style;
                    continue;
                }
                var runs = Inlines(raw, 0, raw.Length, true, i, info);
                Add(new Paragraph(top.Def.Style, runs, top.Def.Name) { SourceLine = i + 1 });
                info.Kind = LineKind.Code; info.Label = top.Def.Style;
                continue;
            }

            // ---- inside a table: rows until .END
            if (top?.Def.Kind == CmdKind.Table)
            {
                var t = top.Table!;
                if (IsEnd(raw))
                {
                    stack.Pop();
                    info.Kind = LineKind.Command; info.Label = "end table";
                    info.Highlights.Add((raw.IndexOf('.'), 4, HlKind.Command));
                    if (t.Rows.Count == 0) res.Lines[top.OpenLine].Error = "table has no rows";
                    else Add(t);
                    continue;
                }
                if (string.IsNullOrWhiteSpace(raw)) { info.Kind = LineKind.Blank; continue; }
                if (raw.TrimStart().StartsWith(".#")) { info.Kind = LineKind.Comment; info.Label = "comment"; continue; }
                var row = new List<List<Inline>>();
                foreach (var (a, b) in SplitCells(raw))
                {
                    row.Add(Inlines(raw, a, b, false, i, info));
                    if (b < raw.Length && raw[b] == '|') info.Highlights.Add((b, 1, HlKind.Marker));
                }
                if (raw.TrimStart().StartsWith('|'))
                    info.Highlights.Add((raw.IndexOf('|'), 1, HlKind.Marker));
                t.Rows.Add(row);
                info.Kind = LineKind.TableRow;
                info.Label = t.HasHeader && t.Rows.Count == 1 ? t.HeadStyle : t.BodyStyle;
                continue;
            }

            if (string.IsNullOrWhiteSpace(raw)) { info.Kind = LineKind.Blank; continue; }

            // ---- a dot command?
            if (raw.Length > 1 && raw[0] == '.' && (char.IsLetter(raw[1]) || raw[1] == '#'))
            {
                int sp = 1;
                while (sp < raw.Length && !char.IsWhiteSpace(raw[sp])) sp++;
                var token = raw[..sp];
                int restStart = sp < raw.Length ? sp + 1 : sp;
                var rest = raw[restStart..];
                info.Highlights.Add((0, sp, HlKind.Command));

                if (token.StartsWith(".#"))
                {
                    info.Kind = LineKind.Comment; info.Label = "comment";
                    info.Highlights.Clear();
                    continue;
                }

                if (Settings.IsStylesheetCommand(token))
                {
                    info.Kind = LineKind.Command;
                    info.Label = "stylesheet";
                    info.Heading = true;
                    if (i != sheetLine) info.Error = $"{token} must be the first line of the manuscript";
                    else if (rest.Trim().Length == 0) info.Error = $"{token} needs a file name, such as {token} CA.ss";
                    else if (_s.StylesheetError != null) info.Error = _s.StylesheetError;
                    if (info.Error != null) info.Kind = LineKind.Error;
                    continue;
                }

                var def = _s.Find(token.ToUpperInvariant());
                if (def == null || def.Kind == CmdKind.Role)
                {
                    info.Kind = LineKind.Error;
                    info.Error = $"unknown command {token} (exported as plain text)";
                    info.Label = "?";
                    var runsU = Inlines(raw, 0, raw.Length, false, i, info);
                    Add(new Paragraph(StyleFor(stack, ref pending), runsU, ".P") { SourceLine = i + 1 });
                    continue;
                }

                info.Kind = LineKind.Command;
                switch (def.Kind)
                {
                    case CmdKind.Para:
                        if (rest.Trim().Length == 0)
                        {
                            pending = def;
                            info.Label = def.Style + " ↓";   // applies to the next line
                        }
                        else
                        {
                            var runs = Inlines(raw, restStart, raw.Length, false, i, info);
                            Add(new Paragraph(def.Style, runs, def.Name) { SourceLine = i + 1 });
                            info.Label = def.Style;
                            info.Heading = IsHeading(def.Name);
                            pending = null;
                        }
                        break;

                    case CmdKind.Code:
                    case CmdKind.Block:
                        if (rest.Trim().Length > 0) info.Error = $"text after {def.Name} is ignored";
                        stack.Push(new Frame { Def = def, OpenLine = i });
                        info.Label = def.Kind == CmdKind.Code ? "begin " + def.Style : "begin " + def.Style;
                        break;

                    case CmdKind.Table:
                        var tb = new Table
                        {
                            SourceLine = i + 1,
                            BodyStyle = def.Style.Length > 0 ? def.Style : "table text",
                            HeadStyle = _s.StyleOf("@tablehead", "table header"),
                            HasHeader = !rest.Trim().Equals("nohead", StringComparison.OrdinalIgnoreCase),
                        };
                        if (rest.Trim().Length > 0 && tb.HasHeader) info.Error = "the only option for .TABLE is nohead";
                        stack.Push(new Frame { Def = def, OpenLine = i, Table = tb });
                        info.Label = "begin table";
                        break;

                    case CmdKind.Special:
                        switch (def.Name)
                        {
                            case ".END":
                                if (top == null) { info.Error = ".END without a block to end"; info.Kind = LineKind.Error; }
                                else stack.Pop();
                                info.Label = "end" + (top == null ? "" : " " + top.Def.Style);
                                break;
                            case ".PB":
                                pendingBreak = true;
                                info.Label = "page break";
                                break;
                            case ".FIG":
                                var r = rest.Trim();
                                if (r.Length == 0) { info.Error = ".FIG needs a file name"; info.Kind = LineKind.Error; break; }
                                int cut = r.IndexOfAny(new[] { ' ', '\t' });
                                var file = cut < 0 ? r : r[..cut];
                                var caption = cut < 0 ? "" : r[(cut + 1)..].Trim();
                                var headStyle = def.Style.Length > 0 ? def.Style : "figure header";
                                if (caption.Length > 0)
                                {
                                    int cs = raw.IndexOf(caption, restStart, StringComparison.Ordinal);
                                    var capRuns = Inlines(raw, cs, cs + caption.Length, false, i, info);
                                    Add(new Paragraph(headStyle, capRuns, ".FH") { SourceLine = i + 1 });
                                }
                                // the picture itself: a placeholder line to replace in InDesign
                                Add(new Paragraph(_s.BodyStyle,
                                    new List<Inline> { new TextRun($"[Figure: {file}]", null) }, ".FIG") { SourceLine = i + 1 });
                                info.Label = headStyle;
                                info.Heading = true;
                                break;
                            default:
                                info.Error = $"{def.Name} is not a built-in command; use kind para";
                                info.Kind = LineKind.Error;
                                break;
                        }
                        break;
                }
                continue;
            }

            // ---- plain text line
            {
                var style = StyleFor(stack, ref pending, out var cmd);
                var runs = Inlines(raw, 0, raw.Length, false, i, info);
                Add(new Paragraph(style, runs, cmd) { SourceLine = i + 1 });
                info.Kind = LineKind.Text;
                info.Label = style;
                info.Heading = IsHeading(cmd);
            }
        }

        foreach (var f in stack)
        {
            var li = res.Lines[f.OpenLine];
            li.Error = $"{f.Def.Name} has no .END";
            li.Kind = LineKind.Error;
            if (f.Table != null && f.Table.Rows.Count > 0) doc.Blocks.Add(f.Table);
        }
        if (pending != null)
        {
            int last = Array.FindLastIndex(res.Lines, l => l.Label.EndsWith('↓'));
            if (last >= 0) res.Lines[last].Error = $"{pending.Name} has no text after it";
        }
        foreach (var li in res.Lines)
            if (li.HasAnchor) li.Label = "⚓ " + li.Label;
        doc.LocalAnchors.UnionWith(_anchorLines.Keys);
        return res;
    }

    string StyleFor(Stack<Frame> stack, ref CommandDef? pending) => StyleFor(stack, ref pending, out _);

    string StyleFor(Stack<Frame> stack, ref CommandDef? pending, out string command)
    {
        if (pending != null)
        {
            var p = pending; pending = null;
            command = p.Name; return p.Style;
        }
        var blk = stack.FirstOrDefault(f => f.Def.Kind == CmdKind.Block);
        if (blk != null) { command = blk.Def.Name; return blk.Def.Style; }
        command = ".P";
        return _s.BodyStyle;
    }

    static bool IsHeading(string cmd) =>
        cmd is ".FH" or ".CH" || (cmd.Length == 3 && cmd.StartsWith(".H") && char.IsDigit(cmd[2]));

    static bool IsEnd(string raw) => raw.Trim().Equals(".END", StringComparison.OrdinalIgnoreCase);

    /// <summary>Cell ranges in a table row; a leading and trailing | are optional.</summary>
    static List<(int, int)> SplitCells(string raw)
    {
        // a | inside {name:...} (a link's |target, say) does not split the row
        var cuts = new List<int>();
        int depth = 0;
        for (int k = 0; k < raw.Length; k++)
        {
            if (raw[k] == '\\') { k++; continue; }
            if (raw[k] == '{' && CharOpen.Match(raw, k).Success) depth++;
            else if (raw[k] == '}' && depth > 0) depth--;
            else if (raw[k] == '|' && depth == 0) cuts.Add(k);
        }
        int start = 0, end = raw.Length;
        var trimmedStart = raw.Length - raw.TrimStart().Length;
        var trimmedEnd = raw.TrimEnd().Length;
        if (cuts.Count > 0 && cuts[0] == trimmedStart) { start = cuts[0] + 1; cuts.RemoveAt(0); }
        if (cuts.Count > 0 && cuts[^1] == trimmedEnd - 1) { end = cuts[^1]; cuts.RemoveAt(cuts.Count - 1); }
        var cells = new List<(int, int)>();
        int a = start;
        foreach (var c in cuts) { cells.Add(Trim(raw, a, c)); a = c + 1; }
        cells.Add(Trim(raw, a, end));
        return cells;
    }

    static (int, int) Trim(string s, int a, int b)
    {
        while (a < b && char.IsWhiteSpace(s[a])) a++;
        while (b > a && char.IsWhiteSpace(s[b - 1])) b--;
        return (a, b);
    }

    // ------------------------------------------------------------------ inline

    [Flags] enum F { None = 0, Bold = 1, Italic = 2 }

    const string Escapable = "\\*`[]|.#^{}";

    List<Inline> Inlines(string s, int a, int b, bool code, int line, LineInfo info)
    {
        _line = line;
        var outp = new List<Inline>();
        Span(s, a, b, F.None, code, outp, info);
        return Merge(outp);
    }

    /// <summary>Joins neighbouring text runs with the same style (escapes split runs).</summary>
    static List<Inline> Merge(List<Inline> outp)
    {
        var merged = new List<Inline>();
        foreach (var r in outp)
        {
            if (r is TextRun t && merged.Count > 0 && merged[^1] is TextRun p && p.CharStyle == t.CharStyle)
                merged[^1] = new TextRun(p.Text + t.Text, p.CharStyle);
            else merged.Add(r);
        }
        return merged;
    }

    string? StyleOf(F f) => f switch
    {
        F.Bold | F.Italic => _s.StyleOf("@bolditalic", "bold italic"),
        F.Bold => _s.StyleOf("@bold", "bold"),
        F.Italic => _s.StyleOf("@italic", "italic"),
        _ => null,
    };

    static readonly System.Text.RegularExpressions.Regex CharOpen =
        new(@"\G\{([A-Za-z][A-Za-z0-9_-]*):", System.Text.RegularExpressions.RegexOptions.Compiled);

    // A named character style ({red:...}) wins over bold/italic inside it: InDesign
    // gives a run of text only one character style.
    void Span(string s, int a, int b, F f, bool code, List<Inline> outp, LineInfo info, string? named = null)
    {
        var sb = new StringBuilder();
        void Flush()
        {
            if (sb.Length > 0) { outp.Add(new TextRun(sb.ToString(), named ?? StyleOf(f))); sb.Clear(); }
        }

        int i = a;
        while (i < b)
        {
            char c = s[i];

            if (!code && c == '\\' && i + 1 < b && Escapable.IndexOf(s[i + 1]) >= 0)
            {
                sb.Append(s[i + 1]);
                info.Highlights.Add((i, 1, HlKind.Marker));
                i += 2; continue;
            }

            // ``code with a ` in it``: one space just inside the doubled ticks is dropped
            if (!code && c == '`' && i + 1 < b && s[i + 1] == '`')
            {
                int j = s.IndexOf("``", i + 2, StringComparison.Ordinal);
                if (j > i && j + 2 <= b)
                {
                    Flush();
                    var inner = s[(i + 2)..j];
                    if (inner.Length >= 2 && inner[0] == ' ' && inner[^1] == ' ') inner = inner[1..^1];
                    outp.Add(new TextRun(inner, _s.StyleOf("@code", "inline code")));
                    info.Highlights.Add((i, 2, HlKind.Marker));
                    info.Highlights.Add((i + 2, j - i - 2, HlKind.InlineCode));
                    info.Highlights.Add((j, 2, HlKind.Marker));
                    i = j + 2; continue;
                }
            }

            if (!code && c == '`')
            {
                int j = s.IndexOf('`', i + 1);
                if (j > i && j < b)
                {
                    Flush();
                    outp.Add(new TextRun(s[(i + 1)..j], _s.StyleOf("@code", "inline code")));
                    info.Highlights.Add((i, 1, HlKind.Marker));
                    info.Highlights.Add((i + 1, j - i - 1, HlKind.InlineCode));
                    info.Highlights.Add((j, 1, HlKind.Marker));
                    i = j + 1; continue;
                }
            }

            if (c == '*')
            {
                int n = 0;
                while (i + n < b && s[i + n] == '*') n++;
                bool usable = code ? n == 2 : n <= 3;
                if (usable && i + n < b && !char.IsWhiteSpace(s[i + n]))
                {
                    int j = FindCloser(s, i + n, b, n, code);
                    if (j >= 0)
                    {
                        Flush();
                        var add = n == 1 ? F.Italic : n == 2 ? F.Bold : F.Bold | F.Italic;
                        info.Highlights.Add((i, n, HlKind.Marker));
                        info.Highlights.Add((j, n, HlKind.Marker));
                        Span(s, i + n, j, f | add, code, outp, info, named);
                        i = j + n; continue;
                    }
                }
                sb.Append(s, i, n);
                i += n; continue;
            }

            if (!code && c == '{')
            {
                var m = CharOpen.Match(s, i);
                var key = m.Success ? m.Groups[1].Value.ToLowerInvariant() : "";
                if (m.Success && m.Index + m.Length <= b && key is "anchor" or "link")
                {
                    if (LinkMarker(s, i, m.Length, b, key, f, outp, info, named, Flush, out int next))
                    { i = next; continue; }
                }
                else if (m.Success && m.Index + m.Length <= b)
                {
                    var def = _s.Find("@" + key);
                    int j = FindBrace(s, i + m.Length, b);
                    if (def == null || def.Kind != CmdKind.Char)
                        info.Error ??= $"unknown character style {{{m.Groups[1].Value}:";
                    else if (j < 0)
                        info.Error ??= $"{{{m.Groups[1].Value}: has no closing }}";
                    else
                    {
                        Flush();
                        info.Highlights.Add((i, m.Length, HlKind.Marker));
                        info.Highlights.Add((j, 1, HlKind.Marker));
                        Span(s, i + m.Length, j, f, code, outp, info, def.Style);
                        i = j + 1; continue;
                    }
                }
            }

            if (!code && c == '[' && i + 1 < b && (s[i + 1] == '^' || s[i + 1] == '#'))
            {
                int j = FindBracket(s, i + 2, b);
                if (j < 0)
                {
                    info.Error ??= s[i + 1] == '^' ? "footnote [^ has no closing ]" : "index entry [# has no closing ]";
                }
                else
                {
                    Flush();
                    if (s[i + 1] == '^')
                    {
                        var inner = new List<Inline>();
                        // footnote text carries no paragraph-level formatting from here
                        Span(s, i + 2, j, F.None, false, inner, info);
                        outp.Add(new FootnoteRun(inner));
                        info.Highlights.Add((i, 2, HlKind.Note));
                        info.Highlights.Add((j, 1, HlKind.Note));
                    }
                    else
                    {
                        var levels = Unescape(s[(i + 2)..j]).Split(';')
                            .Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                        if (levels.Length == 0) info.Error ??= "empty index entry";
                        else outp.Add(new IndexRun(levels));
                        info.Highlights.Add((i, j - i + 1, HlKind.Note));
                    }
                    i = j + 1; continue;
                }
            }

            sb.Append(c);
            i++;
        }
        Flush();
    }

    /// <summary>
    /// {anchor:NAME} and {link:text|NAME}. Returns false (and reports why) when the marker
    /// is malformed, so its characters are kept as typed.
    /// </summary>
    bool LinkMarker(string s, int i, int openLen, int b, string key, F f, List<Inline> outp,
                    LineInfo info, string? named, Action flush, out int next)
    {
        next = i;
        var tag = s.Substring(i + 1, openLen - 2);       // as typed, for messages
        int j = FindBrace(s, i + openLen, b);
        if (j < 0) { info.Error ??= $"{{{tag}: has no closing }}"; return false; }

        if (key == "anchor")
        {
            var name = Unescape(s[(i + openLen)..j]).Trim();
            if (name.Length == 0) { info.Error ??= "{anchor: needs a name, such as {anchor:PEN 230.010}"; return false; }
            flush();
            if (_anchorLines.TryGetValue(name, out var first))
                info.Error ??= $"anchor {name} is already on line {first + 1}";
            else
            {
                _anchorLines[name] = _line;
                outp.Add(new AnchorRun(name));
            }
            info.HasAnchor = true;
            info.Highlights.Add((i, j - i + 1, HlKind.Note));
            next = j + 1;
            return true;
        }

        int bar = LastBar(s, i + openLen, j);
        if (bar < 0) { info.Error ??= "{link: needs |target after its text, such as {link:230.020|PEN 230.020}"; return false; }
        var target = Unescape(s[(bar + 1)..j]).Trim();
        if (target.Length == 0) { info.Error ??= "{link: has no target after the |"; return false; }
        flush();
        var content = new List<Inline>();
        Span(s, i + openLen, bar, f, false, content, info, named);
        if (content.Any(r => r is not TextRun))
            info.Error ??= "link text can hold only text and text styles";
        var text = Merge(content.OfType<TextRun>().Cast<Inline>().ToList());
        if (text.Count == 0) info.Error ??= "{link: has no text before the |";
        outp.Add(new LinkRun(text, target));
        _res.LinkSites.Add((_line, target));
        info.Highlights.Add((i, openLen, HlKind.Marker));
        info.Highlights.Add((bar, j - bar + 1, HlKind.Note));
        next = j + 1;
        return true;
    }

    /// <summary>The last unescaped | between from and to that is not inside braces.</summary>
    static int LastBar(string s, int from, int to)
    {
        int depth = 0, last = -1;
        for (int k = from; k < to; k++)
        {
            if (s[k] == '\\') { k++; continue; }
            if (s[k] == '{') depth++;
            else if (s[k] == '}') depth--;
            else if (s[k] == '|' && depth == 0) last = k;
        }
        return last;
    }

    internal static string Unescape(string s)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length && Escapable.IndexOf(s[i + 1]) >= 0) { sb.Append(s[++i]); continue; }
            sb.Append(s[i]);
        }
        return sb.ToString();
    }

    /// <summary>Closing run of exactly n stars, preceded by a non-space.</summary>
    static int FindCloser(string s, int from, int b, int n, bool code)
    {
        int k = from;
        while (k < b)
        {
            if (!code && s[k] == '\\') { k += 2; continue; }
            if (!code && s[k] == '`')
            {
                int j = s.IndexOf('`', k + 1);
                if (j > k && j < b) { k = j + 1; continue; }
            }
            if (s[k] == '*')
            {
                int r = 0;
                while (k + r < b && s[k + r] == '*') r++;
                if (r == n && !char.IsWhiteSpace(s[k - 1])) return k;
                // ***x*** closes a bold run inside italic and the like: let a longer run close
                if (r > n && !char.IsWhiteSpace(s[k - 1]) && n < 3) return k + r - n;
                k += r; continue;
            }
            k++;
        }
        return -1;
    }

    static int FindBrace(string s, int from, int b)
    {
        int depth = 0;
        for (int k = from; k < b; k++)
        {
            if (s[k] == '\\') { k++; continue; }
            if (s[k] == '{') depth++;
            else if (s[k] == '}') { if (depth == 0) return k; depth--; }
        }
        return -1;
    }

    static int FindBracket(string s, int from, int b)
    {
        int depth = 0;
        for (int k = from; k < b; k++)
        {
            if (s[k] == '\\') { k++; continue; }
            if (s[k] == '[') depth++;
            else if (s[k] == ']') { if (depth == 0) return k; depth--; }
        }
        return -1;
    }
}
