using System.IO.Compression;
using System.Text;
using System.Xml;

namespace SPWrite;

/// <summary>
/// Writes a Word .docx straight from the model: named paragraph and character styles,
/// real footnotes, bulleted and numbered lists, tables and XE index fields.
/// </summary>
public sealed class DocxWriter
{
    const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    readonly Manuscript _doc;
    readonly Settings _s;
    readonly Dictionary<string, string> _paraIds = new();
    readonly Dictionary<string, string> _charIds = new();
    readonly List<List<Inline>> _footnotes = new();
    int _numGroups;   // numbered-list groups; each restarts at 1

    public DocxWriter(Manuscript doc, Settings s) { _doc = doc; _s = s; }

    static XmlWriterSettings XmlSettings => new() { Encoding = new UTF8Encoding(false), Indent = false };

    public void Write(string path)
    {
        _footnotes.Clear(); _numGroups = 0;
        AssignStyleIds();
        PrepareLinks();

        // The body is written first because it discovers footnotes and list groups.
        var body = new MemoryStream();
        using (var w = XmlWriter.Create(body, XmlSettings)) WriteDocument(w);

        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Text(zip, "[Content_Types].xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
            <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
            <Default Extension="xml" ContentType="application/xml"/>
            <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
            <Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/>
            <Override PartName="/word/footnotes.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml"/>
            <Override PartName="/word/numbering.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml"/>
            <Override PartName="/word/settings.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml"/>
            </Types>
            """);
        Text(zip, "_rels/.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
            <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
            </Relationships>
            """);
        Text(zip, "word/_rels/document.xml.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
            <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
            <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/footnotes" Target="footnotes.xml"/>
            <Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering" Target="numbering.xml"/>
            <Relationship Id="rId4" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings" Target="settings.xml"/>
            """ + "\n" + LinkRels(_docRels) + "</Relationships>");
        Text(zip, "word/settings.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:settings xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
            <w:footnotePr><w:footnote w:id="-1"/><w:footnote w:id="0"/></w:footnotePr>
            </w:settings>
            """);
        var de = zip.CreateEntry("word/document.xml");
        using (var st = de.Open()) { body.Position = 0; body.CopyTo(st); }
        Part(zip, "word/styles.xml", WriteStyles);
        _curRels = _fnRels;
        Part(zip, "word/footnotes.xml", WriteFootnotes);
        if (_fnRels.Count > 0)
            Text(zip, "word/_rels/footnotes.xml.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">\n" +
                LinkRels(_fnRels) + "</Relationships>");
        Part(zip, "word/numbering.xml", WriteNumbering);
    }

    // ------------------------------------------------------------------- links
    //
    // {anchor:PEN 230.010} becomes the bookmark PEN_230_010 (Word names allow no spaces
    // or dots). A link to an anchor in this manuscript is <w:hyperlink w:anchor>; one to
    // an anchor in another manuscript of the folder points at Other.docx with the
    // bookmark, the way Word itself writes such a link, or at the @linkurl address.

    readonly Dictionary<string, string> _bookmarks = new(StringComparer.Ordinal);   // anchor -> bookmark
    readonly List<(string Id, string Target)> _docRels = new(), _fnRels = new();
    List<(string Id, string Target)> _curRels = null!;
    readonly Dictionary<string, string> _relIds = new(StringComparer.Ordinal);
    int _bookmarkId;

    void PrepareLinks()
    {
        _bookmarks.Clear(); _docRels.Clear(); _fnRels.Clear(); _relIds.Clear(); _bookmarkId = 0;
        _curRels = _docRels;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in _doc.Anchors())
        {
            if (_bookmarks.ContainsKey(a.Name)) continue;
            var b = LinkUrls.Bookmark(a.Name);
            var bb = b; int n = 2;
            while (!used.Add(bb)) bb = (b.Length > 36 ? b[..36] : b) + "_" + n++;
            _bookmarks[a.Name] = bb;
        }
    }

    static string LinkRels(List<(string Id, string Target)> rels)
    {
        var sb = new StringBuilder();
        foreach (var (id, target) in rels)
            sb.Append("<Relationship Id=\"").Append(id)
              .Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink\" Target=\"")
              .Append(System.Security.SecurityElement.Escape(target))
              .Append("\" TargetMode=\"External\"/>\n");
        return sb.ToString();
    }

    /// <summary>(relationship target or null for this document, bookmark or fragment); null = not a link.</summary>
    (string? Target, string? Anchor)? LinkFor(string target)
    {
        if (_bookmarks.TryGetValue(target, out var bm)) return (null, bm);
        if (!_doc.ForeignAnchors.TryGetValue(target, out var file)) return null;
        if (_s.DocxLinksUseUrl)
        {
            var url = LinkUrls.Build(_s.LinkUrlPattern, target, file);
            int hash = url.IndexOf('#');
            return hash < 0 ? (url, null) : (url[..hash], url[(hash + 1)..]);
        }
        var docx = Path.GetFileNameWithoutExtension(file) + ".docx";
        return (Uri.EscapeDataString(docx), LinkUrls.Bookmark(target));
    }

    string RelFor(string target)
    {
        var key = (_curRels == _fnRels ? "F" : "L") + target;
        if (_relIds.TryGetValue(key, out var id)) return id;
        id = "rId" + key[0] + (_curRels.Count + 1);
        _curRels.Add((id, target));
        _relIds[key] = id;
        return id;
    }

    static void Text(ZipArchive zip, string name, string content)
    {
        var e = zip.CreateEntry(name);
        using var sw = new StreamWriter(e.Open(), new UTF8Encoding(false));
        sw.Write(content.Trim());
    }

    static void Part(ZipArchive zip, string name, Action<XmlWriter> body)
    {
        var e = zip.CreateEntry(name);
        using var st = e.Open();
        using var w = XmlWriter.Create(st, XmlSettings);
        w.WriteStartDocument(true);
        body(w);
        w.WriteEndDocument();
    }

    // ------------------------------------------------------------------ styles

    void AssignStyleIds()
    {
        _paraIds.Clear(); _charIds.Clear();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string Id(string name)
        {
            var id = new string(name.Where(char.IsLetterOrDigit).ToArray());
            if (id.Length == 0) id = "Style";
            var baseId = id; int n = 2;
            while (!used.Add(id)) id = baseId + n++;
            return id;
        }
        foreach (var (style, _) in _doc.ParagraphStyles()) _paraIds[style] = Id(style);
        foreach (var cs in _doc.CharacterStyles()) _charIds[cs] = Id(cs + "Char");
    }

    void WriteStyles(XmlWriter w)
    {
        w.WriteStartElement("w", "styles", W);
        w.WriteStartElement("w", "docDefaults", W);
        w.WriteStartElement("w", "rPrDefault", W);
        w.WriteStartElement("w", "rPr", W);
        w.WriteStartElement("w", "rFonts", W);
        w.WriteAttributeString("w", "ascii", W, "Calibri");
        w.WriteAttributeString("w", "hAnsi", W, "Calibri");
        w.WriteAttributeString("w", "cs", W, "Calibri");
        w.WriteEndElement();
        Val(w, "sz", "22"); Val(w, "szCs", "22");
        w.WriteEndElement(); w.WriteEndElement();
        w.WriteStartElement("w", "pPrDefault", W);
        w.WriteStartElement("w", "pPr", W);
        w.WriteStartElement("w", "spacing", W);
        w.WriteAttributeString("w", "after", W, "120");
        w.WriteAttributeString("w", "line", W, "264");
        w.WriteAttributeString("w", "lineRule", W, "auto");
        w.WriteEndElement();
        w.WriteEndElement(); w.WriteEndElement();
        w.WriteEndElement();

        foreach (var (style, cmd) in _doc.ParagraphStyles())
        {
            var k = StyleLook.For(cmd);
            w.WriteStartElement("w", "style", W);
            w.WriteAttributeString("w", "type", W, "paragraph");
            // no customStyle flag: a name Word already has (such as quote) then means
            // Word's own style instead of colliding with it and becoming Quote1
            w.WriteAttributeString("w", "styleId", W, _paraIds[style]);
            Val(w, "name", style);
            w.WriteElementString("w", "qFormat", W, "");
            w.WriteStartElement("w", "pPr", W);
            if (k.KeepWithNext) w.WriteElementString("w", "keepNext", W, "");
            if (k.List == "Bullet")
            {
                w.WriteStartElement("w", "numPr", W);
                Val(w, "ilvl", "0"); Val(w, "numId", "1");
                w.WriteEndElement();
            }
            w.WriteStartElement("w", "spacing", W);
            w.WriteAttributeString("w", "before", W, Tw(k.SpaceBefore));
            w.WriteAttributeString("w", "after", W, Tw(k.SpaceAfter));
            w.WriteEndElement();
            if (k.LeftIndent != 0 || k.RightIndent != 0 || k.FirstIndent != 0)
            {
                w.WriteStartElement("w", "ind", W);
                w.WriteAttributeString("w", "left", W, Tw(k.LeftIndent));
                w.WriteAttributeString("w", "right", W, Tw(k.RightIndent));
                if (k.FirstIndent > 0) w.WriteAttributeString("w", "firstLine", W, Tw(k.FirstIndent));
                if (k.FirstIndent < 0) w.WriteAttributeString("w", "hanging", W, Tw(-k.FirstIndent));
                w.WriteEndElement();
            }
            if (k.Align == "Center") Val(w, "jc", "center");
            w.WriteEndElement();
            WriteRPr(w, k.Bold, k.Italic, k.Mono, k.Size);
            w.WriteEndElement();
        }

        foreach (var cs in _doc.CharacterStyles())
        {
            var (b, i, m, rgb) = StyleLook.CharLook(cs, _s);
            w.WriteStartElement("w", "style", W);
            w.WriteAttributeString("w", "type", W, "character");
            w.WriteAttributeString("w", "styleId", W, _charIds[cs]);
            Val(w, "name", cs);
            WriteRPr(w, b, i, m, 0, rgb == null ? null : StyleLook.Hex(rgb));
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    static void WriteRPr(XmlWriter w, bool bold, bool italic, bool mono, double size, string? color = null)
    {
        w.WriteStartElement("w", "rPr", W);
        if (mono)
        {
            w.WriteStartElement("w", "rFonts", W);
            w.WriteAttributeString("w", "ascii", W, StyleLook.MonoFont);
            w.WriteAttributeString("w", "hAnsi", W, StyleLook.MonoFont);
            w.WriteAttributeString("w", "cs", W, StyleLook.MonoFont);
            w.WriteEndElement();
        }
        if (bold) w.WriteElementString("w", "b", W, "");
        if (italic) w.WriteElementString("w", "i", W, "");
        if (color != null) Val(w, "color", color);
        if (size > 0) { Val(w, "sz", ((int)(size * 2)).ToString()); Val(w, "szCs", ((int)(size * 2)).ToString()); }
        w.WriteEndElement();
    }

    static string Tw(double pt) => ((int)Math.Round(pt * 20)).ToString();

    static void Val(XmlWriter w, string el, string val)
    {
        w.WriteStartElement("w", el, W);
        w.WriteAttributeString("w", "val", W, val);
        w.WriteEndElement();
    }

    // ---------------------------------------------------------------- document

    void WriteDocument(XmlWriter w)
    {
        w.WriteStartDocument(true);
        w.WriteStartElement("w", "document", W);
        w.WriteAttributeString("xmlns", "r", null, R);
        w.WriteStartElement("w", "body", W);

        Block? prev = null;
        foreach (var b in _doc.Blocks)
        {
            if (b is Paragraph p)
            {
                var look = StyleLook.For(p.Command);
                bool numbered = look.List == "Number";
                // .NL1 starts a new list at 1; .NL continues the current one, as in InDesign
                if (numbered && (look.RestartNumbering || _numGroups == 0)) _numGroups++;
                WriteParagraph(w, p.Style, p.Runs, p.PageBreakBefore, numbered ? 1 + _numGroups : 0,
                    spaceBefore: prev is Table || (prev is Paragraph pp && pp.Command == ".CODE" && p.Command != ".CODE") ? 9 : -1);
            }
            else if (b is Table t)
            {
                WriteTable(w, t);
            }
            prev = b;
        }
        if (prev is Table || prev == null) WriteParagraph(w, _s.BodyStyle, new List<Inline>(), false, 0);

        w.WriteStartElement("w", "sectPr", W);
        w.WriteStartElement("w", "pgSz", W);
        w.WriteAttributeString("w", "w", W, "12240");
        w.WriteAttributeString("w", "h", W, "15840");
        w.WriteEndElement();
        w.WriteStartElement("w", "pgMar", W);
        foreach (var side in new[] { "top", "bottom", "left", "right" })
            w.WriteAttributeString("w", side, W, "1080");
        w.WriteAttributeString("w", "header", W, "720");
        w.WriteAttributeString("w", "footer", W, "720");
        w.WriteAttributeString("w", "gutter", W, "0");
        w.WriteEndElement();
        w.WriteEndElement();

        w.WriteEndElement(); w.WriteEndElement();
        w.WriteEndDocument();
    }

    void WriteParagraph(XmlWriter w, string style, List<Inline> runs, bool pageBreak, int numId, double spaceBefore = -1)
    {
        w.WriteStartElement("w", "p", W);
        w.WriteStartElement("w", "pPr", W);
        Val(w, "pStyle", _paraIds.TryGetValue(style, out var id) ? id : style);
        if (pageBreak) w.WriteElementString("w", "pageBreakBefore", W, "");
        if (numId > 0)
        {
            w.WriteStartElement("w", "numPr", W);
            Val(w, "ilvl", "0"); Val(w, "numId", numId.ToString());
            w.WriteEndElement();
        }
        if (spaceBefore >= 0)
        {
            w.WriteStartElement("w", "spacing", W);
            w.WriteAttributeString("w", "before", W, Tw(spaceBefore));
            w.WriteEndElement();
        }
        w.WriteEndElement();
        WriteRuns(w, runs);
        w.WriteEndElement();
    }

    void WriteRuns(XmlWriter w, List<Inline> runs)
    {
        foreach (var r in runs)
        {
            switch (r)
            {
                case TextRun t:
                    WriteTextRun(w, t);
                    break;

                case AnchorRun a:
                    if (_bookmarks.TryGetValue(a.Name, out var bm))
                    {
                        var bid = (_bookmarkId++).ToString();
                        w.WriteStartElement("w", "bookmarkStart", W);
                        w.WriteAttributeString("w", "id", W, bid);
                        w.WriteAttributeString("w", "name", W, bm);
                        w.WriteEndElement();
                        w.WriteStartElement("w", "bookmarkEnd", W);
                        w.WriteAttributeString("w", "id", W, bid);
                        w.WriteEndElement();
                    }
                    break;

                case LinkRun l:
                    var link = LinkFor(l.Target);
                    if (link is { } lk)
                    {
                        w.WriteStartElement("w", "hyperlink", W);
                        if (lk.Target != null) w.WriteAttributeString("r", "id", R, RelFor(lk.Target));
                        if (lk.Anchor != null) w.WriteAttributeString("w", "anchor", W, lk.Anchor);
                        w.WriteAttributeString("w", "history", W, "1");
                    }
                    foreach (var x in l.Content.OfType<TextRun>()) WriteTextRun(w, x);
                    if (link != null) w.WriteEndElement();
                    break;

                case FootnoteRun f:
                    _footnotes.Add(f.Content);
                    w.WriteStartElement("w", "r", W);
                    w.WriteStartElement("w", "rPr", W);
                    Val(w, "vertAlign", "superscript");
                    w.WriteEndElement();
                    w.WriteStartElement("w", "footnoteReference", W);
                    w.WriteAttributeString("w", "id", W, _footnotes.Count.ToString());
                    w.WriteEndElement();
                    w.WriteEndElement();
                    break;

                case IndexRun ix:
                    var entry = string.Join(":", ix.Levels.Select(x => x.Replace("\"", "").Replace(":", "")));
                    Fld(w, "begin");
                    w.WriteStartElement("w", "r", W);
                    w.WriteStartElement("w", "instrText", W);
                    w.WriteAttributeString("xml", "space", null, "preserve");
                    w.WriteString($" XE \"{entry}\" ");
                    w.WriteEndElement();
                    w.WriteEndElement();
                    Fld(w, "end");
                    break;
            }
        }
    }

    void WriteTextRun(XmlWriter w, TextRun t)
    {
        w.WriteStartElement("w", "r", W);
        if (t.CharStyle != null)
        {
            w.WriteStartElement("w", "rPr", W);
            Val(w, "rStyle", _charIds[t.CharStyle]);
            w.WriteEndElement();
        }
        var parts = t.Text.Split('\t');
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0) w.WriteElementString("w", "tab", W, "");
            if (parts[i].Length == 0) continue;
            w.WriteStartElement("w", "t", W);
            w.WriteAttributeString("xml", "space", null, "preserve");
            w.WriteString(Clean(parts[i]));
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    static void Fld(XmlWriter w, string type)
    {
        w.WriteStartElement("w", "r", W);
        w.WriteStartElement("w", "fldChar", W);
        w.WriteAttributeString("w", "fldCharType", W, type);
        w.WriteEndElement();
        w.WriteEndElement();
    }

    void WriteTable(XmlWriter w, Table t)
    {
        int cols = Math.Max(1, t.ColumnCount);
        var widths = t.ColumnShares().Select(s => (int)(10080 * s)).ToArray();   // 7 in = 10080 twips
        if (t.PageBreakBefore)
            WriteParagraph(w, _s.BodyStyle, new List<Inline>(), true, 0);

        w.WriteStartElement("w", "tbl", W);
        w.WriteStartElement("w", "tblPr", W);
        // children in schema order: tblW, tblBorders, tblLayout, tblCellMar
        w.WriteStartElement("w", "tblW", W);
        w.WriteAttributeString("w", "w", W, widths.Sum().ToString());
        w.WriteAttributeString("w", "type", W, "dxa");
        w.WriteEndElement();
        w.WriteStartElement("w", "tblBorders", W);
        foreach (var side in new[] { "top", "left", "bottom", "right", "insideH", "insideV" })
        {
            w.WriteStartElement("w", side, W);
            w.WriteAttributeString("w", "val", W, "single");
            w.WriteAttributeString("w", "sz", W, "4");
            w.WriteAttributeString("w", "space", W, "0");
            w.WriteAttributeString("w", "color", W, "808080");
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteStartElement("w", "tblLayout", W);
        w.WriteAttributeString("w", "type", W, "fixed");
        w.WriteEndElement();
        w.WriteStartElement("w", "tblCellMar", W);
        foreach (var (side, tw) in new[] { ("top", "40"), ("left", "80"), ("bottom", "40"), ("right", "80") })
        {
            w.WriteStartElement("w", side, W);
            w.WriteAttributeString("w", "w", W, tw);
            w.WriteAttributeString("w", "type", W, "dxa");
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteEndElement();   // tblPr
        w.WriteStartElement("w", "tblGrid", W);
        for (int c = 0; c < cols; c++)
        {
            w.WriteStartElement("w", "gridCol", W);
            w.WriteAttributeString("w", "w", W, widths[c].ToString());
            w.WriteEndElement();
        }
        w.WriteEndElement();

        for (int r = 0; r < t.Rows.Count; r++)
        {
            bool head = t.HasHeader && r == 0;
            w.WriteStartElement("w", "tr", W);
            if (head)
            {
                w.WriteStartElement("w", "trPr", W);
                w.WriteElementString("w", "tblHeader", W, "");
                w.WriteEndElement();
            }
            for (int c = 0; c < cols; c++)
            {
                w.WriteStartElement("w", "tc", W);
                w.WriteStartElement("w", "tcPr", W);
                w.WriteStartElement("w", "tcW", W);
                w.WriteAttributeString("w", "w", W, widths[c].ToString());
                w.WriteAttributeString("w", "type", W, "dxa");
                w.WriteEndElement();
                w.WriteEndElement();
                var runs = c < t.Rows[r].Count ? t.Rows[r][c] : new List<Inline>();
                WriteParagraph(w, head ? t.HeadStyle : t.BodyStyle, runs, false, 0);
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    // --------------------------------------------------------------- footnotes

    void WriteFootnotes(XmlWriter w)
    {
        w.WriteStartElement("w", "footnotes", W);
        foreach (var (id, kind) in new[] { ("-1", "separator"), ("0", "continuationSeparator") })
        {
            w.WriteStartElement("w", "footnote", W);
            w.WriteAttributeString("w", "type", W, kind);
            w.WriteAttributeString("w", "id", W, id);
            w.WriteStartElement("w", "p", W);
            w.WriteStartElement("w", "pPr", W);
            w.WriteStartElement("w", "spacing", W);
            w.WriteAttributeString("w", "after", W, "0");
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteStartElement("w", "r", W);
            w.WriteElementString("w", kind, W, "");
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();
        }
        for (int i = 0; i < _footnotes.Count; i++)
        {
            w.WriteStartElement("w", "footnote", W);
            w.WriteAttributeString("w", "id", W, (i + 1).ToString());
            w.WriteStartElement("w", "p", W);
            w.WriteStartElement("w", "pPr", W);
            Val(w, "pStyle", _paraIds.TryGetValue(_doc.FootnoteStyle, out var id) ? id : "Footnote");
            w.WriteEndElement();
            w.WriteStartElement("w", "r", W);
            w.WriteStartElement("w", "rPr", W);
            Val(w, "vertAlign", "superscript");
            w.WriteEndElement();
            w.WriteElementString("w", "footnoteRef", W, "");
            w.WriteEndElement();
            w.WriteStartElement("w", "r", W);
            w.WriteStartElement("w", "t", W);
            w.WriteAttributeString("xml", "space", null, "preserve");
            w.WriteString(" ");
            w.WriteEndElement();
            w.WriteEndElement();
            WriteRuns(w, _footnotes[i]);
            w.WriteEndElement();
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    // --------------------------------------------------------------- numbering

    void WriteNumbering(XmlWriter w)
    {
        w.WriteStartElement("w", "numbering", W);
        AbstractNum(w, 0, "bullet", "•");
        AbstractNum(w, 1, "decimal", "%1.");
        Num(w, 1, 0, false);
        for (int g = 1; g <= _numGroups; g++) Num(w, 1 + g, 1, true);
        w.WriteEndElement();
    }

    static void AbstractNum(XmlWriter w, int id, string fmt, string text)
    {
        w.WriteStartElement("w", "abstractNum", W);
        w.WriteAttributeString("w", "abstractNumId", W, id.ToString());
        w.WriteStartElement("w", "lvl", W);
        w.WriteAttributeString("w", "ilvl", W, "0");
        Val(w, "start", "1");
        Val(w, "numFmt", fmt);
        Val(w, "lvlText", text);
        Val(w, "lvlJc", "left");
        w.WriteStartElement("w", "pPr", W);
        w.WriteStartElement("w", "ind", W);
        w.WriteAttributeString("w", "left", W, "360");
        w.WriteAttributeString("w", "hanging", W, "360");
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    }

    static void Num(XmlWriter w, int numId, int abs, bool restart)
    {
        w.WriteStartElement("w", "num", W);
        w.WriteAttributeString("w", "numId", W, numId.ToString());
        Val(w, "abstractNumId", abs.ToString());
        if (restart)
        {
            w.WriteStartElement("w", "lvlOverride", W);
            w.WriteAttributeString("w", "ilvl", W, "0");
            Val(w, "startOverride", "1");
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    static string Clean(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s) if (ch >= 0x20) sb.Append(ch);
        return sb.ToString();
    }
}
