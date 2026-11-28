using System.IO.Compression;
using System.Text;
using System.Xml;

namespace SPWrite;

/// <summary>
/// Writes InDesign formats. ICML (InCopy Markup Language) is one story in one XML file,
/// placed into an existing InDesign document with File > Place. IDML is a whole
/// document package (ZIP) with pages and threaded text frames. Both share the same
/// Story XML.
/// </summary>
public sealed class InDesignWriter
{
    readonly Manuscript _doc;
    readonly Settings _s;
    int _id;
    readonly Dictionary<string, string> _topicIds = new();   // "A\u0001B" -> Self

    public InDesignWriter(Manuscript doc, Settings s) { _doc = doc; _s = s; }

    /// <summary>Goes into hyperlink names (the manuscript's file name), so the names
    /// stay unique when several stories are placed in one InDesign document.</summary>
    public string LinkTag = "story";

    // ===================================================================== links
    //
    // {anchor:NAME} becomes a HyperlinkTextDestination named NAME inside the story.
    // {link:text|NAME} becomes a HyperlinkTextSource round the text plus a document-level
    // Hyperlink: to the text destination when NAME is in this manuscript, otherwise to a
    // HyperlinkURLDestination built from @linkurl. Each hyperlink is named
    // "NAME [tag n]", which tools\link-anchors.jsx reads to re-point URL links at text
    // destinations once all the stories sit in one InDesign document.

    readonly Dictionary<string, string> _destIds = new(StringComparer.Ordinal);   // anchor -> Self
    readonly Dictionary<string, (string Self, int Key)> _urlDests = new(StringComparer.Ordinal);
    readonly List<(string Self, string Name, string Source, string Dest)> _hyperlinks = new();
    int _destKey;
    readonly Dictionary<string, int> _keys = new(StringComparer.Ordinal);   // destination Self -> DestinationUniqueKey

    void PrepareLinks()
    {
        _destIds.Clear(); _urlDests.Clear(); _hyperlinks.Clear(); _keys.Clear(); _destKey = 0;
        int n = 0;
        foreach (var a in _doc.Anchors())
            if (_destIds.TryAdd(a.Name, "u_hd" + (++n).ToString("x"))) _keys[_destIds[a.Name]] = ++_destKey;
    }

    /// <summary>The Self of the destination a link should go to; null exports plain text.</summary>
    string? DestinationFor(string target)
    {
        if (_destIds.TryGetValue(target, out var self)) return self;
        if (!_doc.ForeignAnchors.TryGetValue(target, out var file)) return null;
        var url = LinkUrls.Build(_s.LinkUrlPattern, target, file);
        if (!_urlDests.TryGetValue(url, out var d))
        {
            _urlDests[url] = d = ("u_hu" + (_urlDests.Count + 1).ToString("x"), ++_destKey);
            _keys[d.Self] = d.Key;
        }
        return d.Self;
    }

    void WriteHyperlinks(XmlWriter w)
    {
        foreach (var (url, (self, key)) in _urlDests)
        {
            w.WriteStartElement("HyperlinkURLDestination");
            w.WriteAttributeString("Self", self);
            w.WriteAttributeString("Name", url);
            w.WriteAttributeString("DestinationURL", url);
            w.WriteAttributeString("Hidden", "false");
            w.WriteAttributeString("DestinationUniqueKey", key.ToString());
            w.WriteEndElement();
        }
        foreach (var (self, name, source, dest) in _hyperlinks)
        {
            w.WriteStartElement("Hyperlink");
            w.WriteAttributeString("Self", self);
            w.WriteAttributeString("Name", name);
            w.WriteAttributeString("Source", source);
            w.WriteAttributeString("Visible", "false");
            w.WriteAttributeString("Highlight", "None");
            w.WriteAttributeString("Width", "Thin");
            w.WriteAttributeString("BorderStyle", "Solid");
            w.WriteAttributeString("Hidden", "false");
            // a hyperlink carries its destination's key; IDML resolves the link by it
            w.WriteAttributeString("DestinationUniqueKey", _keys[dest].ToString());
            w.WriteStartElement("Properties");
            w.WriteStartElement("BorderColor");
            w.WriteAttributeString("type", "enumeration");
            w.WriteString("Black");
            w.WriteEndElement();
            w.WriteStartElement("Destination");
            w.WriteAttributeString("type", "object");
            w.WriteString(dest);
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();
        }
    }

    const string NoCharStyle = "CharacterStyle/$ID/[No character style]";
    const string NoParaStyle = "ParagraphStyle/$ID/[No paragraph style]";
    const string IdPkg = "http://ns.adobe.com/AdobeInDesign/idml/1.0/packaging";

    string NewId(string prefix) => prefix + (++_id).ToString("x");

    static string Esc(string name) => name.Replace("%", "%25").Replace(":", "%3a");
    static string ParaSelf(string name) => "ParagraphStyle/" + Esc(name);
    static string CharSelf(string? name) => name == null ? NoCharStyle : "CharacterStyle/" + Esc(name);

    static XmlWriterSettings XmlSettings => new()
    {
        Encoding = new UTF8Encoding(false),
        // No indenting: InDesign keeps whitespace inside <Content> and <Footnote>
        // as text, so pretty-printing would leak tabs into the story.
        Indent = false,
        NewLineHandling = NewLineHandling.Entitize,
    };

    // ======================================================================= ICML

    public void WriteIcml(string path)
    {
        _id = 0; BuildTopics(); PrepareLinks();
        using var fs = File.Create(path);
        using var w = XmlWriter.Create(fs, XmlSettings);
        w.WriteStartDocument(true);
        w.WriteProcessingInstruction("aid", "style=\"50\" type=\"snippet\" readerVersion=\"6.0\" featureSet=\"513\" product=\"8.0(370)\"");
        w.WriteProcessingInstruction("aid", "SnippetType=\"InCopyInterchange\"");
        w.WriteStartElement("Document");
        w.WriteAttributeString("DOMVersion", "8.0");
        w.WriteAttributeString("Self", "spw_doc");
        WriteColors(w);
        WriteStyleGroups(w);
        WriteIndex(w);
        WriteStory(w, "spw_story");
        WriteHyperlinks(w);
        w.WriteEndElement();
        w.WriteEndDocument();
    }

    // ======================================================================= IDML

    public sealed class PageSetup
    {
        public double Width = 612, Height = 792;          // US Letter, points
        public double Top = 54, Bottom = 54, Inside = 54, Outside = 54;
    }

    public void WriteIdml(string path, PageSetup? page = null)
    {
        page ??= new PageSetup();
        _id = 0; BuildTopics(); PrepareLinks();
        int pages = EstimatePages(page);
        var storyId = "u_story";

        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        // mimetype first and stored, as the package format requires
        var mt = zip.CreateEntry("mimetype", CompressionLevel.NoCompression);
        using (var sw = new StreamWriter(mt.Open(), new UTF8Encoding(false)))
            sw.Write("application/vnd.adobe.indesign-idml-package");

        Entry(zip, "META-INF/container.xml", w =>
        {
            w.WriteStartElement("container", "urn:oasis:names:tc:opendocument:xmlns:container");
            w.WriteAttributeString("version", "1.0");
            w.WriteStartElement("rootfiles", "urn:oasis:names:tc:opendocument:xmlns:container");
            w.WriteStartElement("rootfile", "urn:oasis:names:tc:opendocument:xmlns:container");
            w.WriteAttributeString("full-path", "designmap.xml");
            w.WriteAttributeString("media-type", "text/xml");
            w.WriteEndElement(); w.WriteEndElement(); w.WriteEndElement();
        });

        Entry(zip, "Resources/Graphic.xml", w =>
        {
            w.WriteStartElement("idPkg", "Graphic", IdPkg);
            w.WriteAttributeString("DOMVersion", "8.0");
            WriteColors(w);
            w.WriteEndElement();
        });

        Entry(zip, "Resources/Styles.xml", w =>
        {
            w.WriteStartElement("idPkg", "Styles", IdPkg);
            w.WriteAttributeString("DOMVersion", "8.0");
            WriteStyleGroups(w);
            w.WriteEndElement();
        });

        Entry(zip, "Resources/Preferences.xml", w =>
        {
            w.WriteStartElement("idPkg", "Preferences", IdPkg);
            w.WriteAttributeString("DOMVersion", "8.0");
            w.WriteStartElement("DocumentPreference");
            w.WriteAttributeString("PageWidth", N(page.Width));
            w.WriteAttributeString("PageHeight", N(page.Height));
            // PagesPerDocument is left out: InDesign would make that many pages of its own
            // before adding our spreads.
            w.WriteAttributeString("FacingPages", "false");
            w.WriteAttributeString("DocumentBleedTopOffset", "0");
            w.WriteAttributeString("DocumentBleedBottomOffset", "0");
            w.WriteAttributeString("DocumentBleedInsideOrLeftOffset", "0");
            w.WriteAttributeString("DocumentBleedOutsideOrRightOffset", "0");
            w.WriteEndElement();
            w.WriteStartElement("MarginPreference");
            w.WriteAttributeString("ColumnCount", "1");
            w.WriteAttributeString("Top", N(page.Top));
            w.WriteAttributeString("Bottom", N(page.Bottom));
            w.WriteAttributeString("Left", N(page.Inside));
            w.WriteAttributeString("Right", N(page.Outside));
            w.WriteEndElement();
            w.WriteStartElement("TextPreference");
            w.WriteAttributeString("SmartTextReflow", "true");
            w.WriteAttributeString("AddPages", "EndOfStory");
            w.WriteAttributeString("LimitToMasterTextFrames", "false");
            w.WriteAttributeString("DeleteEmptyPages", "true");
            w.WriteEndElement();
            w.WriteEndElement();
        });

        // One spread per page, one frame per page, all threaded into the story.
        var spreadIds = new List<string>();
        for (int p = 0; p < pages; p++)
        {
            var sid = $"u_spread{p + 1}";
            spreadIds.Add(sid);
            int pp = p;
            Entry(zip, $"Spreads/Spread_{sid}.xml", w =>
            {
                w.WriteStartElement("idPkg", "Spread", IdPkg);
                w.WriteAttributeString("DOMVersion", "8.0");
                w.WriteStartElement("Spread");
                w.WriteAttributeString("Self", sid);
                w.WriteAttributeString("PageCount", "1");
                w.WriteAttributeString("BindingLocation", "0");
                w.WriteAttributeString("ItemTransform", "1 0 0 1 0 0");
                w.WriteAttributeString("ShowMasterItems", "true");

                // The page sits with its top-left at (0, -height/2) in spread space,
                // the way InDesign lays out a single-page spread.
                double oy = -page.Height / 2;
                w.WriteStartElement("Page");
                w.WriteAttributeString("Self", $"u_page{pp + 1}");
                w.WriteAttributeString("Name", (pp + 1).ToString());
                w.WriteAttributeString("AppliedMaster", "n");
                w.WriteAttributeString("GeometricBounds", $"0 0 {N(page.Height)} {N(page.Width)}");
                w.WriteAttributeString("ItemTransform", $"1 0 0 1 0 {N(oy)}");
                w.WriteStartElement("MarginPreference");
                w.WriteAttributeString("ColumnCount", "1");
                w.WriteAttributeString("Top", N(page.Top));
                w.WriteAttributeString("Bottom", N(page.Bottom));
                w.WriteAttributeString("Left", N(page.Inside));
                w.WriteAttributeString("Right", N(page.Outside));
                w.WriteEndElement();
                w.WriteEndElement();   // Page

                double x0 = page.Inside, x1 = page.Width - page.Outside;
                double y0 = oy + page.Top, y1 = oy + page.Height - page.Bottom;
                w.WriteStartElement("TextFrame");
                w.WriteAttributeString("Self", $"u_frame{pp + 1}");
                w.WriteAttributeString("ParentStory", storyId);
                w.WriteAttributeString("PreviousTextFrame", pp == 0 ? "n" : $"u_frame{pp}");
                w.WriteAttributeString("NextTextFrame", pp == pages - 1 ? "n" : $"u_frame{pp + 2}");
                w.WriteAttributeString("ContentType", "TextType");
                w.WriteAttributeString("ItemLayer", "u_layer");
                w.WriteAttributeString("ItemTransform", "1 0 0 1 0 0");
                w.WriteStartElement("Properties");
                w.WriteStartElement("PathGeometry");
                w.WriteStartElement("GeometryPathType");
                w.WriteAttributeString("PathOpen", "false");
                w.WriteStartElement("PathPointArray");
                foreach (var (x, y) in new[] { (x0, y0), (x0, y1), (x1, y1), (x1, y0) })
                {
                    var pt = $"{N(x)} {N(y)}";
                    w.WriteStartElement("PathPointType");
                    w.WriteAttributeString("Anchor", pt);
                    w.WriteAttributeString("LeftDirection", pt);
                    w.WriteAttributeString("RightDirection", pt);
                    w.WriteEndElement();
                }
                w.WriteEndElement(); w.WriteEndElement(); w.WriteEndElement(); w.WriteEndElement();
                w.WriteStartElement("TextFramePreference");
                w.WriteAttributeString("TextColumnCount", "1");
                w.WriteEndElement();
                w.WriteEndElement();   // TextFrame

                w.WriteEndElement();   // Spread
                w.WriteEndElement();
            });
        }

        Entry(zip, $"Stories/Story_{storyId}.xml", w =>
        {
            w.WriteStartElement("idPkg", "Story", IdPkg);
            w.WriteAttributeString("DOMVersion", "8.0");
            WriteStory(w, storyId);
            w.WriteEndElement();
        });

        Entry(zip, "designmap.xml", w =>
        {
            w.WriteProcessingInstruction("aid", "style=\"50\" type=\"document\" readerVersion=\"6.0\" featureSet=\"257\" product=\"8.0(370)\"");
            w.WriteStartElement("Document");
            w.WriteAttributeString("xmlns", "idPkg", null, IdPkg);
            w.WriteAttributeString("DOMVersion", "8.0");
            w.WriteAttributeString("Self", "d");
            w.WriteAttributeString("StoryList", storyId);
            w.WriteAttributeString("ActiveLayer", "u_layer");
            Pkg(w, "Graphic", "Resources/Graphic.xml");
            Pkg(w, "Styles", "Resources/Styles.xml");
            Pkg(w, "Preferences", "Resources/Preferences.xml");
            w.WriteStartElement("Layer");
            w.WriteAttributeString("Self", "u_layer");
            w.WriteAttributeString("Name", "Layer 1");
            w.WriteAttributeString("Visible", "true");
            w.WriteAttributeString("Locked", "false");
            w.WriteAttributeString("Printable", "true");
            w.WriteEndElement();
            WriteIndex(w);   // before the story, whose page references point at topics
            foreach (var sid in spreadIds) Pkg(w, "Spread", $"Spreads/Spread_{sid}.xml");
            Pkg(w, "Story", $"Stories/Story_{storyId}.xml");
            WriteHyperlinks(w);   // the story (written first) collected them
            w.WriteEndElement();
        }, standalone: true);
    }

    static void Pkg(XmlWriter w, string kind, string src)
    {
        w.WriteStartElement("idPkg", kind, IdPkg);
        w.WriteAttributeString("src", src);
        w.WriteEndElement();
    }

    static void Entry(ZipArchive zip, string name, Action<XmlWriter> body, bool standalone = true)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var st = e.Open();
        using var w = XmlWriter.Create(st, XmlSettings);
        w.WriteStartDocument(standalone);
        body(w);
        w.WriteEndDocument();
    }

    static string N(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// A generous page count for IDML: InDesign does not add pages for overset text
    /// when it opens a file, so too many is better than too few. Smart Text Reflow is
    /// switched on in the file, and it removes empty pages once the text is edited.
    /// </summary>
    int EstimatePages(PageSetup page)
    {
        double textW = page.Width - page.Inside - page.Outside;
        double textH = page.Height - page.Top - page.Bottom;
        double charsPerLine = textW / 5.0;        // about 5 pt per character at 11 pt
        double used = 0;
        foreach (var b in _doc.Blocks)
        {
            if (b is Paragraph p)
            {
                var look = StyleLook.For(p.Command);
                int len = InlineText.TextRuns(p.Runs).Sum(r => r.Text.Length);
                double scale = look.Size / 11.0;
                double lines = Math.Max(1, Math.Ceiling(len * scale / charsPerLine));
                used += lines * look.Size * 1.25 + look.SpaceBefore + look.SpaceAfter;
                if (p.PageBreakBefore) used = Math.Ceiling(used / textH) * textH;
            }
            else if (b is Table t)
                used += t.Rows.Count * 10 * 1.25 * 2 + 12;
        }
        return Math.Max(1, (int)Math.Ceiling(used * 1.15 / textH) + 1);
    }

    // ===================================================================== colors

    static string ColorSelf(string charStyle) => "Color/SP-Write " + Esc(charStyle);

    /// <summary>Swatches for colored character styles ("red text" and so on).</summary>
    void WriteColors(XmlWriter w)
    {
        foreach (var cs in _doc.CharacterStyles())
        {
            var rgb = StyleLook.CharLook(cs, _s).Rgb;
            if (rgb == null) continue;
            w.WriteStartElement("Color");
            w.WriteAttributeString("Self", ColorSelf(cs));
            w.WriteAttributeString("Model", "Process");
            w.WriteAttributeString("Space", "RGB");
            w.WriteAttributeString("ColorValue", $"{rgb[0]} {rgb[1]} {rgb[2]}");
            w.WriteAttributeString("Name", "SP-Write " + cs);
            w.WriteAttributeString("ColorEditable", "true");
            w.WriteAttributeString("ColorRemovable", "true");
            w.WriteAttributeString("Visible", "true");
            w.WriteEndElement();
        }
    }

    // ===================================================================== styles

    void WriteStyleGroups(XmlWriter w)
    {
        w.WriteStartElement("RootCharacterStyleGroup");
        w.WriteAttributeString("Self", "u_rcsg");
        w.WriteStartElement("CharacterStyle");
        w.WriteAttributeString("Self", NoCharStyle);
        w.WriteAttributeString("Name", "$ID/[No character style]");
        w.WriteEndElement();
        foreach (var cs in _doc.CharacterStyles())
        {
            var (bold, italic, mono, rgb) = StyleLook.CharLook(cs, _s);
            w.WriteStartElement("CharacterStyle");
            w.WriteAttributeString("Self", CharSelf(cs));
            w.WriteAttributeString("Name", cs);
            if (bold || italic) w.WriteAttributeString("FontStyle", bold && italic ? "Bold Italic" : bold ? "Bold" : "Italic");
            if (rgb != null) w.WriteAttributeString("FillColor", ColorSelf(cs));
            if (mono)
            {
                w.WriteStartElement("Properties");
                w.WriteStartElement("AppliedFont");
                w.WriteAttributeString("type", "string");
                w.WriteString(StyleLook.MonoFont);
                w.WriteEndElement(); w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();

        w.WriteStartElement("RootParagraphStyleGroup");
        w.WriteAttributeString("Self", "u_rpsg");
        w.WriteStartElement("ParagraphStyle");
        w.WriteAttributeString("Self", NoParaStyle);
        w.WriteAttributeString("Name", "$ID/[No paragraph style]");
        w.WriteEndElement();
        foreach (var (style, cmd) in _doc.ParagraphStyles())
        {
            var k = StyleLook.For(cmd);
            w.WriteStartElement("ParagraphStyle");
            w.WriteAttributeString("Self", ParaSelf(style));
            w.WriteAttributeString("Name", style);
            w.WriteAttributeString("PointSize", N(k.Size));
            if (k.Bold || k.Italic) w.WriteAttributeString("FontStyle", k.Bold && k.Italic ? "Bold Italic" : k.Bold ? "Bold" : "Italic");
            w.WriteAttributeString("SpaceBefore", N(k.SpaceBefore));
            w.WriteAttributeString("SpaceAfter", N(k.SpaceAfter));
            if (k.LeftIndent != 0) w.WriteAttributeString("LeftIndent", N(k.LeftIndent));
            if (k.RightIndent != 0) w.WriteAttributeString("RightIndent", N(k.RightIndent));
            if (k.FirstIndent != 0) w.WriteAttributeString("FirstLineIndent", N(k.FirstIndent));
            if (k.KeepWithNext) w.WriteAttributeString("KeepWithNext", "1");
            if (k.Align == "Center") w.WriteAttributeString("Justification", "CenterAlign");
            if (k.List == "Bullet") w.WriteAttributeString("BulletsAndNumberingListType", "BulletList");
            if (k.List == "Number")
            {
                w.WriteAttributeString("BulletsAndNumberingListType", "NumberedList");
                // the first-item style starts over at 1; the ordinary one carries on
                w.WriteAttributeString("NumberingContinue", k.RestartNumbering ? "false" : "true");
                if (k.RestartNumbering) w.WriteAttributeString("NumberingStartAt", "1");
            }
            if (k.Mono)
            {
                w.WriteStartElement("Properties");
                w.WriteStartElement("AppliedFont");
                w.WriteAttributeString("type", "string");
                w.WriteString(StyleLook.MonoFont);
                w.WriteEndElement(); w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();

        w.WriteStartElement("RootTableStyleGroup");
        w.WriteAttributeString("Self", "u_rtsg");
        w.WriteStartElement("TableStyle");
        w.WriteAttributeString("Self", "TableStyle/$ID/[Basic Table]");
        w.WriteAttributeString("Name", "$ID/[Basic Table]");
        w.WriteEndElement();
        w.WriteEndElement();

        w.WriteStartElement("RootCellStyleGroup");
        w.WriteAttributeString("Self", "u_rcellsg");
        w.WriteStartElement("CellStyle");
        w.WriteAttributeString("Self", "CellStyle/$ID/[None]");
        w.WriteAttributeString("Name", "$ID/[None]");
        w.WriteEndElement();
        w.WriteEndElement();
    }

    // ====================================================================== index

    SortedDictionary<string, object>? _topics;

    /// <summary>Builds the sorted topic tree and gives every topic a Self id. Runs
    /// before anything is written, because stories refer to topics by id.</summary>
    void BuildTopics()
    {
        _topicIds.Clear();
        var markers = _doc.IndexMarkers().ToList();
        if (markers.Count == 0) { _topics = null; return; }
        var root = new SortedDictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in markers)
        {
            var level = root;
            foreach (var name in m.Levels)
            {
                if (!level.TryGetValue(name, out var next))
                    level[name] = next = new SortedDictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                level = (SortedDictionary<string, object>)next;
            }
        }
        int n = 0;
        void Assign(SortedDictionary<string, object> level, string path)
        {
            foreach (var (name, child) in level)
            {
                var key = (path.Length == 0 ? name : path + "\u0001" + name).ToLowerInvariant();
                _topicIds[key] = "u_topic" + (++n).ToString("x");
                Assign((SortedDictionary<string, object>)child, key);
            }
        }
        Assign(root, "");
        _topics = root;
    }

    void WriteIndex(XmlWriter w)
    {
        if (_topics == null) return;
        w.WriteStartElement("Index");
        w.WriteAttributeString("Self", "u_index");
        WriteTopics(w, _topics, "");
        w.WriteEndElement();
    }

    void WriteTopics(XmlWriter w, SortedDictionary<string, object> level, string path)
    {
        foreach (var (name, child) in level)
        {
            var key = (path.Length == 0 ? name : path + "\u0001" + name).ToLowerInvariant();
            var self = _topicIds[key];
            w.WriteStartElement("Topic");
            w.WriteAttributeString("Self", self);
            w.WriteAttributeString("SortOrder", "");
            w.WriteAttributeString("Name", name);
            WriteTopics(w, (SortedDictionary<string, object>)child, key);
            w.WriteEndElement();
        }
    }

    // ====================================================================== story

    void WriteStory(XmlWriter w, string self)
    {
        w.WriteStartElement("Story");
        w.WriteAttributeString("Self", self);
        w.WriteAttributeString("AppliedTOCStyle", "n");
        w.WriteAttributeString("TrackChanges", "false");
        w.WriteAttributeString("StoryTitle", "$ID/");
        w.WriteAttributeString("AppliedNamedGrid", "n");
        w.WriteStartElement("StoryPreference");
        w.WriteAttributeString("OpticalMarginAlignment", "false");
        w.WriteAttributeString("OpticalMarginSize", "12");
        w.WriteAttributeString("FrameType", "TextFrameType");
        w.WriteAttributeString("StoryOrientation", "Horizontal");
        w.WriteAttributeString("StoryDirection", "LeftToRightDirection");
        w.WriteEndElement();

        var blocks = _doc.Blocks;
        for (int i = 0; i < blocks.Count; i++)
        {
            bool last = i == blocks.Count - 1;
            if (blocks[i] is Paragraph p) WriteParagraph(w, p.Style, p.Runs, p.PageBreakBefore, last);
            else if (blocks[i] is Table t) WriteTable(w, t, last);
        }
        if (blocks.Count == 0) WriteParagraph(w, _s.BodyStyle, new List<Inline>(), false, true);
        w.WriteEndElement();
    }

    void WriteParagraph(XmlWriter w, string style, List<Inline> runs, bool pageBreak, bool last)
    {
        w.WriteStartElement("ParagraphStyleRange");
        w.WriteAttributeString("AppliedParagraphStyle", ParaSelf(style));
        if (pageBreak) w.WriteAttributeString("StartParagraph", "NextPage");
        WriteRuns(w, runs);
        if (!last || runs.Count == 0)
        {
            w.WriteStartElement("CharacterStyleRange");
            w.WriteAttributeString("AppliedCharacterStyle", NoCharStyle);
            if (!last) w.WriteElementString("Br", "");
            else w.WriteElementString("Content", "");
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    void WriteRuns(XmlWriter w, List<Inline> runs)
    {
        foreach (var r in runs)
        {
            w.WriteStartElement("CharacterStyleRange");
            switch (r)
            {
                case TextRun t:
                    w.WriteAttributeString("AppliedCharacterStyle", CharSelf(t.CharStyle));
                    w.WriteStartElement("Content");
                    w.WriteString(Clean(t.Text));
                    w.WriteEndElement();
                    break;

                case FootnoteRun f:
                    w.WriteAttributeString("AppliedCharacterStyle", NoCharStyle);
                    w.WriteStartElement("Footnote");
                    w.WriteAttributeString("Self", NewId("u_fn"));
                    w.WriteStartElement("ParagraphStyleRange");
                    w.WriteAttributeString("AppliedParagraphStyle", ParaSelf(_doc.FootnoteStyle));
                    w.WriteStartElement("CharacterStyleRange");
                    w.WriteAttributeString("AppliedCharacterStyle", NoCharStyle);
                    w.WriteStartElement("Content");
                    w.WriteProcessingInstruction("ACE", "4");   // the footnote number
                    w.WriteEndElement();
                    w.WriteEndElement();
                    WriteRuns(w, f.Content);
                    w.WriteEndElement();
                    w.WriteEndElement();
                    break;

                case IndexRun ix:
                    w.WriteAttributeString("AppliedCharacterStyle", NoCharStyle);
                    var key = string.Join("\u0001", ix.Levels).ToLowerInvariant();
                    if (_topicIds.TryGetValue(key, out var topic))
                    {
                        w.WriteStartElement("PageReference");
                        w.WriteAttributeString("Self", NewId("u_pref"));
                        w.WriteAttributeString("PageReferenceType", "CurrentPage");
                        w.WriteAttributeString("ReferencedTopic", topic);
                        w.WriteEndElement();
                    }
                    break;

                case AnchorRun a:
                    w.WriteAttributeString("AppliedCharacterStyle", NoCharStyle);
                    if (_destIds.TryGetValue(a.Name, out var did))
                    {
                        w.WriteStartElement("HyperlinkTextDestination");
                        w.WriteAttributeString("Self", did);
                        w.WriteAttributeString("Name", a.Name);
                        w.WriteAttributeString("Hidden", "false");
                        w.WriteAttributeString("DestinationUniqueKey", _keys[did].ToString());
                        w.WriteEndElement();
                    }
                    break;

                case LinkRun l:
                    // one character style per hyperlink source: the first run's
                    w.WriteAttributeString("AppliedCharacterStyle", CharSelf(l.Content.OfType<TextRun>().FirstOrDefault()?.CharStyle));
                    var dest = DestinationFor(l.Target);
                    if (dest != null)
                    {
                        var src = NewId("u_hs");
                        var name = $"{l.Target} [{LinkTag} {_hyperlinks.Count + 1}]";
                        w.WriteStartElement("HyperlinkTextSource");
                        w.WriteAttributeString("Self", src);
                        w.WriteAttributeString("Name", name);
                        w.WriteAttributeString("Hidden", "false");
                        w.WriteAttributeString("AppliedCharacterStyle", "n");
                        w.WriteElementString("Content", Clean(l.Text));
                        w.WriteEndElement();
                        _hyperlinks.Add((NewId("u_hl"), name, src, dest));
                    }
                    else w.WriteElementString("Content", Clean(l.Text));
                    break;
            }
            w.WriteEndElement();
        }
    }

    void WriteTable(XmlWriter w, Table t, bool last)
    {
        int cols = Math.Max(1, t.ColumnCount);
        int rows = t.Rows.Count;
        int head = t.HasHeader ? 1 : 0;
        var tid = NewId("u_tbl");
        var shares = t.ColumnShares();

        w.WriteStartElement("ParagraphStyleRange");
        w.WriteAttributeString("AppliedParagraphStyle", ParaSelf(t.BodyStyle));
        if (t.PageBreakBefore) w.WriteAttributeString("StartParagraph", "NextPage");
        w.WriteStartElement("CharacterStyleRange");
        w.WriteAttributeString("AppliedCharacterStyle", NoCharStyle);

        w.WriteStartElement("Table");
        w.WriteAttributeString("Self", tid);
        w.WriteAttributeString("HeaderRowCount", head.ToString());
        w.WriteAttributeString("FooterRowCount", "0");
        w.WriteAttributeString("BodyRowCount", (rows - head).ToString());
        w.WriteAttributeString("ColumnCount", cols.ToString());
        w.WriteAttributeString("AppliedTableStyle", "TableStyle/$ID/[Basic Table]");
        w.WriteAttributeString("TableDirection", "LeftToRightDirection");
        for (int r = 0; r < rows; r++)
        {
            w.WriteStartElement("Row");
            w.WriteAttributeString("Self", $"{tid}Row{r}");
            w.WriteAttributeString("Name", r.ToString());
            w.WriteAttributeString("AutoGrow", "true");
            w.WriteEndElement();
        }
        for (int c = 0; c < cols; c++)
        {
            w.WriteStartElement("Column");
            w.WriteAttributeString("Self", $"{tid}Column{c}");
            w.WriteAttributeString("Name", c.ToString());
            w.WriteAttributeString("SingleColumnWidth", N(468.0 * shares[c]));
            w.WriteEndElement();
        }
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                w.WriteStartElement("Cell");
                w.WriteAttributeString("Self", $"{tid}i{c}i{r}");
                w.WriteAttributeString("Name", $"{c}:{r}");
                w.WriteAttributeString("RowSpan", "1");
                w.WriteAttributeString("ColumnSpan", "1");
                w.WriteAttributeString("AppliedCellStyle", "CellStyle/$ID/[None]");
                var runs = c < t.Rows[r].Count ? t.Rows[r][c] : new List<Inline>();
                var style = r < head ? t.HeadStyle : t.BodyStyle;
                w.WriteStartElement("ParagraphStyleRange");
                w.WriteAttributeString("AppliedParagraphStyle", ParaSelf(style));
                WriteRuns(w, runs);
                if (runs.Count == 0)
                {
                    w.WriteStartElement("CharacterStyleRange");
                    w.WriteAttributeString("AppliedCharacterStyle", NoCharStyle);
                    w.WriteElementString("Content", "");
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                w.WriteEndElement();
            }
        }
        w.WriteEndElement();   // Table

        if (!last) w.WriteElementString("Br", "");
        w.WriteEndElement();   // CharacterStyleRange
        w.WriteEndElement();   // ParagraphStyleRange
    }

    /// <summary>Drop characters XML 1.0 cannot carry.</summary>
    static string Clean(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
            if (ch == '\t' || ch >= 0x20) sb.Append(ch);
        return sb.ToString();
    }
}
