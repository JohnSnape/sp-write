using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using ScintillaNET;

namespace SPWrite;

public sealed class MainForm : Form
{
    // ------------------------------------------------------------ scintilla styles
    const int StText = 0, StToken = 1, StCmdLine = 2, StCode = 3, StTable = 4, StComment = 5,
              StError = 6, StMarker = 7, StNote = 8, StInlineCode = 9;
    const int StGutter = 50, StGutterCmd = 51, StGutterErr = 52, StGutterDim = 53;
    const int MarkErr = 1;
    const int MarginNum = 0, MarginStyle = 1, MarginErr = 2;

    readonly Scintilla _ed = new();
    readonly MenuStrip _menu = new();
    readonly StatusStrip _status = new();
    readonly ToolStripStatusLabel _stPos = new() { AutoSize = false, Width = 120, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel _stStyle = new() { AutoSize = false, Width = 220, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel _stWords = new() { AutoSize = false, Width = 110, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel _stMsg = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly System.Windows.Forms.Timer _parseTimer = new() { Interval = 250 };

    Settings _settings = Settings.Load();
    ParseResult? _parse;
    string[] _labels = Array.Empty<string>();
    string? _path;
    string? _exportPath;
    ExportFormat _exportFormat = ExportFormat.Icml;
    readonly Prefs _prefs = Prefs.Load();
    ToolStripMenuItem _insertMenu = null!, _miNumbers = null!, _miStyles = null!, _miWrap = null!, _miAssoc = null!;
    FindForm? _find;

    public string? ScreenshotPath;

    public MainForm(string? openPath)
    {
        Text = "SP-Write";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        KeyPreview = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = _prefs.Bounds(Screen.PrimaryScreen!.WorkingArea);
        if (_prefs.Maximized) WindowState = FormWindowState.Maximized;

        SetupEditor();
        BuildMenus();
        _status.Items.AddRange(new ToolStripItem[] { _stPos, _stStyle, _stWords, _stMsg });
        Controls.Add(_ed);
        Controls.Add(_menu);
        Controls.Add(_status);
        MainMenuStrip = _menu;

        _parseTimer.Tick += (_, _) => { _parseTimer.Stop(); Reparse(); };
        _ed.TextChanged += (_, _) => { _parseTimer.Stop(); _parseTimer.Start(); };
        _ed.UpdateUI += (_, e) => { if ((e.Change & UpdateChange.Selection) != 0) UpdateStatus(); };
        _ed.SavePointLeft += (_, _) => UpdateTitle();
        _ed.SavePointReached += (_, _) => UpdateTitle();

        if (_settings.LoadErrors.Count > 0)
            _stMsg.Text = "Command settings: " + _settings.LoadErrors[0];

        if (openPath != null) OpenFile(openPath);
        else NewFile();

        AllowDrop = true;
        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0 && ConfirmDiscard()) OpenFile(f[0]);
        };
    }

    // =================================================================== editor

    void SetupEditor()
    {
        _ed.Dock = DockStyle.Fill;
        _ed.BorderStyle = ScintillaNET.BorderStyle.None;
        _ed.LexerName = "";             // we do our own styling
        _ed.EolMode = Eol.CrLf;
        _ed.WrapMode = _prefs.Wrap ? WrapMode.Word : WrapMode.None;
        _ed.WrapIndentMode = WrapIndentMode.Same;
        _ed.TabWidth = 8;
        _ed.UseTabs = true;
        _ed.Zoom = _prefs.Zoom;
        _ed.CaretLineVisible = true;
        _ed.CaretLineBackColor = Color.FromArgb(0xF3, 0xF6, 0xFB);
        _ed.HScrollBar = !_prefs.Wrap;
        _ed.ScrollWidthTracking = true;
        _ed.ScrollWidth = 1;

        _ed.StyleResetDefault();
        var def = _ed.Styles[Style.Default];
        def.Font = _prefs.Font;
        def.SizeF = _prefs.FontSize;
        def.ForeColor = Color.FromArgb(0x1E, 0x1E, 0x1E);
        def.BackColor = Color.White;
        _ed.StyleClearAll();

        void St(int i, Color fore, bool bold = false, bool italic = false, Color? back = null, bool eol = false)
        {
            var s = _ed.Styles[i];
            s.ForeColor = fore; s.Bold = bold; s.Italic = italic;
            if (back != null) { s.BackColor = back.Value; s.FillLine = eol; }
        }
        St(StToken, Color.FromArgb(0x00, 0x55, 0xB0), bold: true);
        St(StCmdLine, Color.FromArgb(0x10, 0x30, 0x60), bold: true);
        St(StCode, Color.FromArgb(0x30, 0x30, 0x30), back: Color.FromArgb(0xF2, 0xF2, 0xEE), eol: true);
        St(StTable, Color.FromArgb(0x20, 0x40, 0x30));
        St(StComment, Color.FromArgb(0x2E, 0x7D, 0x32), italic: true);
        St(StError, Color.FromArgb(0xB0, 0x00, 0x20));
        St(StMarker, Color.FromArgb(0xA0, 0xA0, 0xA0));
        St(StNote, Color.FromArgb(0x8E, 0x24, 0xAA));
        St(StInlineCode, Color.FromArgb(0x6D, 0x4C, 0x41));

        // gutter label styles
        foreach (var (i, fore, bold) in new[] {
            (StGutter, Color.FromArgb(0x55, 0x55, 0x55), false),
            (StGutterCmd, Color.FromArgb(0x00, 0x55, 0xB0), true),
            (StGutterErr, Color.FromArgb(0xB0, 0x00, 0x20), true),
            (StGutterDim, Color.FromArgb(0xA0, 0xA0, 0xA0), false) })
        {
            var s = _ed.Styles[i];
            s.Font = "Segoe UI"; s.SizeF = 8.5f; s.ForeColor = fore; s.Bold = bold;
            s.BackColor = Color.FromArgb(0xF7, 0xF7, 0xF7);
        }
        _ed.Styles[Style.LineNumber].ForeColor = Color.FromArgb(0x80, 0x80, 0x80);
        _ed.Styles[Style.LineNumber].BackColor = Color.FromArgb(0xF7, 0xF7, 0xF7);

        _ed.Margins[MarginNum].Type = MarginType.Number;
        _ed.Margins[MarginNum].Mask = 0;          // markers only in the narrow problem margin
        _ed.Margins[MarginStyle].Type = MarginType.Text;
        _ed.Margins[MarginStyle].Mask = 0;
        _ed.Margins[MarginStyle].Sensitive = true;
        _ed.Margins[MarginErr].Type = MarginType.Symbol;
        _ed.Margins[MarginErr].Mask = 1 << MarkErr;
        _ed.Margins[MarginErr].Width = 14;
        _ed.Markers[MarkErr].Symbol = MarkerSymbol.Circle;
        _ed.Markers[MarkErr].SetBackColor(Color.FromArgb(0xD3, 0x2F, 0x2F));
        _ed.Markers[MarkErr].SetForeColor(Color.FromArgb(0xD3, 0x2F, 0x2F));
        _ed.SetFoldMarginColor(true, Color.FromArgb(0xF7, 0xF7, 0xF7));
        _ed.MarginClick += (_, e) =>
        {
            // clicking a style label shows the line's problem, if any
            int line = _ed.LineFromPosition(e.Position);
            var err = _parse?.Lines.ElementAtOrDefault(line)?.Error;
            if (err != null) _stMsg.Text = $"Line {line + 1}: {err}";
        };
        ApplyMarginWidths();

        // let our menu shortcuts win over Scintilla's built-in keys
        foreach (var k in new[] { Keys.Control | Keys.L, Keys.Control | Keys.Shift | Keys.L, Keys.Control | Keys.Q,
                                  Keys.Control | Keys.Shift | Keys.T, Keys.Control | Keys.D, Keys.Control | Keys.T })
            _ed.ClearCmdKey(k);
    }

    void ApplyMarginWidths()
    {
        _ed.Margins[MarginNum].Width = _prefs.ShowNumbers
            ? _ed.TextWidth(Style.LineNumber, new string('9', Math.Max(4, _ed.Lines.Count.ToString().Length + 1))) + 6
            : 0;
        _ed.Margins[MarginStyle].Width = _prefs.ShowStyles ? StyleMarginWidth() : 0;
    }

    int StyleMarginWidth()
    {
        int w = _ed.TextWidth(StGutter, "Chapter Number ↓");
        foreach (var c in _settings.Commands)
            if (c.Style.Length > 0) w = Math.Max(w, _ed.TextWidth(StGutter, c.Style + " ↓"));
        return Math.Min(w, _ed.TextWidth(StGutter, new string('M', 14))) + 14;
    }

    // ================================================================== parsing

    string _sheetKey = "";

    /// <summary>
    /// Switches the command set when the manuscript's .STYLESHEET line (or the folder it
    /// is saved in) points at a different file. Cheap: reads only the top of the text.
    /// </summary>
    void CheckStylesheet()
    {
        var name = Settings.StylesheetOf(_ed.Text);
        var key = name == null ? "" : name + "|" + (Settings.FindStylesheet(name, _path) ?? "?");
        if (key == _sheetKey) return;
        _sheetKey = key;
        _settings = Settings.ForDocument(_ed.Text, _path);
        BuildInsertMenu();
        _labels = Array.Empty<string>();
        ApplyMarginWidths();
        _stMsg.Text = _settings.LoadErrors.Count > 0 ? "Command settings: " + _settings.LoadErrors[0]
            : _settings.StylesheetPath != null ? $"Using stylesheet {Path.GetFileName(_settings.StylesheetPath)} ({_settings.Commands.Count} commands)"
            : _settings.StylesheetError ?? "Using your own command settings";
    }

    void ChooseStylesheet()
    {
        var folder = _path != null ? Path.GetDirectoryName(_path)! : Settings.StylesheetFolder;
        using var d = new OpenFileDialog
        {
            Title = "Choose a stylesheet",
            Filter = "SP-Write stylesheets (*.ss)|*.ss|Command files (*.txt)|*.txt|All files (*.*)|*.*",
            InitialDirectory = folder,
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        SetStylesheetLine(d.FileName);
    }

    /// <summary>Writes (or replaces) the .STYLESHEET first line. Used by the menu and the self-test.</summary>
    void SetStylesheetLine(string file)
    {
        // a sheet beside the manuscript or in the shared folder is named by file name only,
        // so the manuscript keeps working when the folder moves
        var dir = Path.GetDirectoryName(Path.GetFullPath(file))!;
        bool near = (_path != null && string.Equals(dir, Path.GetDirectoryName(_path), StringComparison.OrdinalIgnoreCase))
                    || string.Equals(dir, Settings.StylesheetFolder, StringComparison.OrdinalIgnoreCase);
        var line = ".STYLESHEET " + (near ? Path.GetFileName(file) : Path.GetFullPath(file));
        var lines = Enumerable.Range(0, _ed.Lines.Count).Select(i => _ed.Lines[i].Text.TrimEnd('\r', '\n')).ToList();
        int first = Settings.FirstContentLine(lines);
        if (first >= 0 && Settings.StylesheetOf(_ed.Text) != null)
        {
            var l = _ed.Lines[first];
            int end = l.Position + l.Text.TrimEnd('\r', '\n').Length;
            _ed.TargetStart = l.Position; _ed.TargetEnd = end;
            _ed.ReplaceTarget(line);
        }
        else _ed.InsertText(0, line + "\r\n");
        Reparse();
    }

    void Reparse()
    {
        CheckStylesheet();
        _parse = new Parser(_settings).Parse(_ed.Text);
        LinkCheck.Apply(_parse, _path);
        var lines = _parse.Lines;
        int n = Math.Min(lines.Length, _ed.Lines.Count);

        // gutter labels: only touch lines whose label changed
        // (lines added or removed shift the margin texts, so then every label is set again)
        if (_labels.Length != n) _labels = new string[n];
        _ed.MarkerDeleteAll(MarkErr);
        for (int i = 0; i < n; i++)
        {
            var li = lines[i];
            var label = li.Label;
            if (label.Length > 16) label = label[..15] + "…";
            var key = label + "|" + (li.Error != null ? "E" : li.Kind.ToString());
            if (_labels[i] != key)
            {
                _labels[i] = key;
                var line = _ed.Lines[i];
                line.MarginText = label.Length == 0 ? "" : " " + label;
                line.MarginStyle = li.Error != null ? StGutterErr
                    : li.Kind is LineKind.Command ? StGutterCmd
                    : li.Kind is LineKind.Comment or LineKind.Blank ? StGutterDim
                    : StGutter;
            }
            if (li.Error != null) _ed.Lines[i].MarkerAdd(MarkErr);
        }
        Restyle(lines, n);
        if (_prefs.ShowNumbers) ApplyMarginWidths();
        UpdateStatus();
    }

    void Restyle(LineInfo[] lines, int n)
    {
        _ed.StartStyling(0);
        for (int i = 0; i < n; i++)
        {
            var line = _ed.Lines[i];
            int len = line.Length;                    // includes the line ending
            var text = line.Text;
            int textLen = text.TrimEnd('\r', '\n').Length;
            if (len == 0) continue;
            var li = lines[i];
            int baseStyle = li.Heading ? StCmdLine : li.Kind switch
            {
                LineKind.Command => StText,      // the command token itself is highlighted
                LineKind.Code => StCode,
                LineKind.TableRow => StTable,
                LineKind.Comment => StComment,
                LineKind.Error => StError,
                _ => StText,
            };
            var st = new byte[len];
            Array.Fill(st, (byte)baseStyle);
            if (li.Kind == LineKind.Command && li.Error == null && li.Label.StartsWith("end", StringComparison.Ordinal))
                Array.Fill(st, (byte)StToken, 0, Math.Min(textLen, len));
            foreach (var (s0, l0, k) in li.Highlights)
            {
                int style = k switch
                {
                    HlKind.Command => StToken,
                    HlKind.Marker => StMarker,
                    HlKind.Note => StNote,
                    _ => StInlineCode,
                };
                for (int j = Math.Max(0, s0); j < Math.Min(textLen, s0 + l0); j++) st[j] = (byte)style;
            }
            int a = 0;
            while (a < len)
            {
                int b = a + 1;
                while (b < len && st[b] == st[a]) b++;
                _ed.SetStyling(b - a, st[a]);
                a = b;
            }
        }
    }

    // =================================================================== status

    void UpdateStatus()
    {
        int line = _ed.LineFromPosition(_ed.CurrentPosition);
        _stPos.Text = $"Line {line + 1}";
        var li = _parse?.Lines.ElementAtOrDefault(line);
        _stStyle.Text = li == null ? "" : li.Error != null ? "⚠ " + li.Error
            : li.Kind == LineKind.Blank ? "" : "Style: " + li.Label;
        _stStyle.ForeColor = li?.Error != null ? Color.FromArgb(0xB0, 0x00, 0x20) : SystemColors.ControlText;
        _stWords.Text = $"{CountWords():N0} words";
        int problems = _parse?.Errors.Count() ?? 0;
        if (problems > 0 && !_stMsg.Text.StartsWith("Exported"))
            _stMsg.Text = problems == 1 ? "1 problem (F8 goes to it)" : $"{problems} problems (F8 goes to the next)";
        else if (problems == 0 && _stMsg.Text.Contains("problem") && !_stMsg.Text.StartsWith("Exported"))
            _stMsg.Text = "";
    }

    static readonly Regex WordRx = new(@"[\p{L}\p{N}][\p{L}\p{N}'’\-]*", RegexOptions.Compiled);
    int _wordsCache = -1;
    ParseResult? _wordsFor;

    int CountWords()
    {
        if (_parse == null) return 0;
        if (ReferenceEquals(_wordsFor, _parse)) return _wordsCache;   // once per reparse
        _wordsFor = _parse;
        int count = 0;
        foreach (var b in _parse.Doc.Blocks)
        {
            if (b is Paragraph p)
                foreach (var r in p.Runs)
                    if (r is TextRun t) count += WordRx.Matches(t.Text).Count;
                    else if (r is LinkRun lr) count += WordRx.Matches(lr.Text).Count;
                    else if (r is FootnoteRun f)
                        foreach (var x in f.Content.OfType<TextRun>()) count += WordRx.Matches(x.Text).Count;
            if (b is Table tb)
                foreach (var row in tb.Rows) foreach (var cell in row)
                    foreach (var x in InlineText.TextRuns(cell)) count += WordRx.Matches(x.Text).Count;
        }
        _wordsCache = count;
        return count;
    }

    void UpdateTitle()
    {
        var name = _path == null ? "Untitled" : Path.GetFileName(_path);
        Text = $"{name}{(_ed.Modified ? " *" : "")} - SP-Write";
    }

    // ==================================================================== menus

    void BuildMenus()
    {
        _menu.Items.Clear();

        var file = Menu("&File");
        Item(file, "&New", Keys.Control | Keys.N, () => { if (ConfirmDiscard()) NewFile(); });
        Item(file, "&Open...", Keys.Control | Keys.O, () => { if (ConfirmDiscard()) OpenDialog(); });
        Item(file, "&Save", Keys.Control | Keys.S, () => Save());
        Item(file, "Save &As...", Keys.Control | Keys.Shift | Keys.S, () => SaveAs());
        file.DropDownItems.Add(new ToolStripSeparator());
        Item(file, "&Import Older Manuscript (``` and #)...", Keys.None, ImportOld);
        file.DropDownItems.Add(new ToolStripSeparator());
        Item(file, "&Export to InDesign (ICML)", Keys.Control | Keys.E, () => Export(ExportFormat.Icml, ask: false));
        var exAs = new ToolStripMenuItem("Export &As");
        Item(exAs, "InDesign Story (.icml)...", Keys.None, () => Export(ExportFormat.Icml, ask: true));
        Item(exAs, "InDesign Document (.idml)...", Keys.None, () => Export(ExportFormat.Idml, ask: true));
        Item(exAs, "Word Document (.docx)...", Keys.None, () => Export(ExportFormat.Docx, ask: true));
        file.DropDownItems.Add(exAs);
        file.DropDownItems.Add(new ToolStripSeparator());
        Item(file, "E&xit", Keys.Alt | Keys.F4, Close);

        var edit = Menu("&Edit");
        Item(edit, "&Undo", Keys.Control | Keys.Z, () => _ed.Undo());
        Item(edit, "&Redo", Keys.Control | Keys.Y, () => _ed.Redo());
        edit.DropDownItems.Add(new ToolStripSeparator());
        Item(edit, "Cu&t", Keys.Control | Keys.X, () => _ed.Cut());
        Item(edit, "&Copy", Keys.Control | Keys.C, () => _ed.Copy());
        Item(edit, "&Paste", Keys.Control | Keys.V, () => _ed.Paste());
        Item(edit, "Select &All", Keys.Control | Keys.A, () => _ed.SelectAll());
        edit.DropDownItems.Add(new ToolStripSeparator());
        Item(edit, "Remove &Blank Lines", Keys.None, RemoveBlankLines);
        edit.DropDownItems.Add(new ToolStripSeparator());
        Item(edit, "&Find and Replace...", Keys.Control | Keys.F, ShowFind);
        Item(edit, "Find &Next", Keys.F3, () => { if (_find != null) _find.FindNext(); else ShowFind(); });
        Item(edit, "&Go to Line...", Keys.Control | Keys.G, GoToLine);
        Item(edit, "Next &Problem", Keys.F8, NextProblem);

        _insertMenu = Menu("&Insert");
        BuildInsertMenu();

        var view = Menu("&View");
        _miNumbers = Item(view, "Line &Numbers", Keys.None, () => { _prefs.ShowNumbers = !_prefs.ShowNumbers; ViewChanged(); });
        _miStyles = Item(view, "&Style Column", Keys.None, () => { _prefs.ShowStyles = !_prefs.ShowStyles; ViewChanged(); });
        _miWrap = Item(view, "&Word Wrap", Keys.None, () => { _prefs.Wrap = !_prefs.Wrap; ViewChanged(); });
        view.DropDownItems.Add(new ToolStripSeparator());
        Item(view, "Zoom &In", Keys.Control | Keys.Oemplus, () => _ed.ZoomIn());
        Item(view, "Zoom &Out", Keys.Control | Keys.OemMinus, () => _ed.ZoomOut());
        Item(view, "&Reset Zoom", Keys.Control | Keys.D0 | Keys.Alt, () => _ed.Zoom = 0);
        Item(view, "&Font...", Keys.None, ChooseFont);
        ViewChanged(apply: false);

        var tools = Menu("&Tools");
        Item(tools, "&Check Document", Keys.F7, CheckDocument);
        tools.DropDownItems.Add(new ToolStripSeparator());
        Item(tools, "&Edit Commands and Style Names...", Keys.None, EditSettings);
        Item(tools, "&Reload Commands", Keys.None, ReloadSettings);
        tools.DropDownItems.Add(new ToolStripSeparator());
        _miAssoc = Item(tools, "&Open .spw Files with SP-Write", Keys.None, ToggleAssociation);
        tools.DropDownOpening += (_, _) => _miAssoc.Checked = FileAssociation.IsRegistered();

        var help = Menu("&Help");
        Item(help, "&Command Reference (PDF)", Keys.F1, OpenReference);
        Item(help, "&About SP-Write", Keys.None, () => MessageBox.Show(this,
            $"SP-Write {Application.ProductVersion.Split('+')[0]}\n\nPlain-text manuscripts with dot commands,\nexported to InDesign (ICML, IDML) and Word (DOCX).\n\nFree software under the MIT license.\nEditor component: Scintilla.",
            "About SP-Write", MessageBoxButtons.OK, MessageBoxIcon.Information));
    }

    ToolStripMenuItem Menu(string text)
    {
        var m = new ToolStripMenuItem(text);
        _menu.Items.Add(m);
        return m;
    }

    static ToolStripMenuItem Item(ToolStripMenuItem parent, string text, Keys keys, Action act)
    {
        var mi = new ToolStripMenuItem(text);
        if (keys != Keys.None)
        {
            try { mi.ShortcutKeys = keys; }
            catch { /* not a valid shortcut; menu item still works */ }
            if (keys == (Keys.Control | Keys.Oemplus)) mi.ShortcutKeyDisplayString = "Ctrl++";
            if (keys == (Keys.Control | Keys.OemMinus)) mi.ShortcutKeyDisplayString = "Ctrl+-";
        }
        mi.Click += (_, _) => act();
        parent.DropDownItems.Add(mi);
        return mi;
    }

    void BuildInsertMenu()
    {
        _insertMenu.DropDownItems.Clear();
        string? group = null;
        foreach (var c in _settings.Commands)
        {
            if (c.Group != group)
            {
                if (group != null) _insertMenu.DropDownItems.Add(new ToolStripSeparator());
                group = c.Group;
            }
            if (c.Kind == CmdKind.Option || (c.Kind == CmdKind.Role && !IsInsertableRole(c.Name))) continue;
            var label = c.Kind switch
            {
                CmdKind.Role => RoleLabel(c),
                CmdKind.Char => $"{Capital(c.Style)} {{{c.Name.TrimStart('@')}:text}}",
                _ => $"{c.Name} {c.Description}",
            };
            var cmd = c;
            var mi = Item(_insertMenu, label.Replace("&", "&&"), Hotkey.Parse(c.Hotkey), () => InsertCommand(cmd));
            if (c.Style.Length > 0 && c.Kind != CmdKind.Role) mi.ToolTipText = "Style: " + c.Style;
        }
    }

    static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    static bool IsInsertableRole(string name) =>
        name is "@bold" or "@italic" or "@bolditalic" or "@code" or "@footnote" or "@index" or "@anchor" or "@link";

    static string RoleLabel(CommandDef c) => c.Name switch
    {
        "@bold" => "Bold **text**",
        "@italic" => "Italic *text*",
        "@bolditalic" => "Bold Italic ***text***",
        "@code" => "Code in a Sentence `text`",
        "@footnote" => "Footnote [^text]",
        "@index" => "Index Entry [#entry]",
        "@anchor" => "Link Anchor {anchor:NAME}",
        "@link" => "Link to an Anchor {link:text|NAME}",
        _ => c.Name,
    };

    void ViewChanged(bool apply = true)
    {
        _miNumbers.Checked = _prefs.ShowNumbers;
        _miStyles.Checked = _prefs.ShowStyles;
        _miWrap.Checked = _prefs.Wrap;
        if (!apply) return;
        _ed.WrapMode = _prefs.Wrap ? WrapMode.Word : WrapMode.None;
        _ed.HScrollBar = !_prefs.Wrap;
        ApplyMarginWidths();
    }

    void ChooseFont()
    {
        using var fd = new FontDialog
        {
            Font = new Font(_prefs.Font, _prefs.FontSize),
            ShowEffects = false,
            FixedPitchOnly = false,
        };
        if (fd.ShowDialog(this) != DialogResult.OK) return;
        _prefs.Font = fd.Font.Name;
        _prefs.FontSize = fd.Font.Size;
        foreach (var i in new[] { Style.Default, StText, StToken, StCmdLine, StCode, StTable, StComment, StError, StMarker, StNote, StInlineCode })
        {
            _ed.Styles[i].Font = _prefs.Font;
            _ed.Styles[i].SizeF = _prefs.FontSize;
        }
    }

    // ============================================================= edit actions

    /// <summary>
    /// Deletes blank lines in the selected lines, or in the whole manuscript when the
    /// selection is within one line. Blank lines inside a listing are part of the listing
    /// (the parser calls them code, not blank) and stay.
    /// </summary>
    void RemoveBlankLines()
    {
        Reparse();
        var (a, b) = SelectedLines();
        bool some = a != b;
        if (!some) (a, b) = (0, _ed.Lines.Count - 1);
        var lines = _parse!.Lines;
        // one replacement, not one per line: deleting thousands of lines singly takes many seconds
        int from = _ed.Lines[a].Position, to = _ed.Lines[b].EndPosition;
        int caret = _ed.CurrentPosition, anchor = _ed.AnchorPosition, newCaret = caret, newAnchor = anchor;
        int before = _ed.Lines.Count, pos = from;
        var kept = new StringBuilder();
        for (int i = a; i <= b; i++)
        {
            var text = _ed.Lines[i].Text;
            if (lines[i].Kind == LineKind.Blank)
            {
                newCaret -= Math.Clamp(caret - pos, 0, text.Length);
                newAnchor -= Math.Clamp(anchor - pos, 0, text.Length);
            }
            else kept.Append(text);
            pos += text.Length;
        }
        if (kept.Length < to - from)
        {
            _ed.BeginUndoAction();
            _ed.TargetStart = from; _ed.TargetEnd = to;
            _ed.ReplaceTarget(kept.ToString());
            _ed.EndUndoAction();
            _ed.SetSelection(newCaret, newAnchor);
            _ed.ScrollCaret();
        }
        int removed = before - _ed.Lines.Count;
        Reparse();
        var where = some ? " in the selection" : "";
        _stMsg.Text = removed == 0 ? $"No blank lines to remove{where}"
            : $"Removed {removed:N0} blank line{(removed == 1 ? "" : "s")}{where}";
        _ed.Focus();
    }

    // =========================================================== insert actions

    void InsertCommand(CommandDef c)
    {
        _ed.BeginUndoAction();
        try
        {
            switch (c.Kind)
            {
                case CmdKind.Para: ApplyLineCommand(c.Name == ".P" ? null : c.Name); break;
                case CmdKind.Code:
                case CmdKind.Block:
                case CmdKind.Table: WrapBlock(c.Name); break;
                case CmdKind.Special:
                    switch (c.Name)
                    {
                        case ".END": InsertOwnLine(".END", after: true); break;
                        case ".PB": InsertOwnLine(".PB", after: false); break;
                        case ".FIG": InsertOwnLine(".FIG ", after: true, caretAtEnd: true); break;
                        case ".#": ToggleComment(); break;
                        case ".STYLESHEET": ChooseStylesheet(); break;
                    }
                    break;
                case CmdKind.Char:
                    WrapInline("{" + c.Name.TrimStart('@') + ":", "}");
                    break;
                case CmdKind.Role:
                    switch (c.Name)
                    {
                        case "@bold": WrapInline("**", "**"); break;
                        case "@italic": WrapInline("*", "*"); break;
                        case "@bolditalic": WrapInline("***", "***"); break;
                        case "@code": WrapInline("`", "`"); break;
                        case "@footnote": WrapInline("[^", "]"); break;
                        case "@anchor": WrapInline("{anchor:", "}"); break;
                        case "@link": InsertLink(); break;
                        case "@index":
                            var sel = _ed.SelectedText;
                            if (sel.Length > 0 && !sel.Contains('\n'))
                            {
                                int end = _ed.SelectionEnd;
                                _ed.InsertText(end, $"[#{sel}]");
                                _ed.GotoPosition(end + sel.Length + 3);
                            }
                            else WrapInline("[#", "]");
                            break;
                    }
                    break;
            }
        }
        finally { _ed.EndUndoAction(); }
        _ed.Focus();
    }

    static readonly Regex LeadingCmd = new(@"^\.[A-Za-z][A-Za-z0-9]*[ \t]?", RegexOptions.Compiled);

    (int First, int Last) SelectedLines()
    {
        int a = _ed.LineFromPosition(_ed.SelectionStart);
        int b = _ed.LineFromPosition(_ed.SelectionEnd);
        if (b > a && _ed.SelectionEnd == _ed.Lines[b].Position) b--;   // selection ends at a line start
        return (a, b);
    }

    /// <summary>Puts a paragraph command at the start of each selected line,
    /// replacing any command already there; null removes it (plain Body).</summary>
    void ApplyLineCommand(string? name)
    {
        var (a, b) = SelectedLines();
        int caretLine = _ed.LineFromPosition(_ed.CurrentPosition);
        int caretCol = _ed.CurrentPosition - _ed.Lines[caretLine].Position;
        int caretShift = 0;
        for (int i = a; i <= b; i++)
        {
            var line = _ed.Lines[i];
            var text = line.Text.TrimEnd('\r', '\n');
            if (a != b && text.Trim().Length == 0) continue;
            var m = LeadingCmd.Match(text);
            // never rewrite block commands (.CODE/.END/...) from here
            if (m.Success && _settings.Find(m.Value.Trim().ToUpperInvariant()) is { } existing && existing.Kind != CmdKind.Para)
                continue;
            int oldLen = m.Success ? m.Length : 0;
            var insert = name == null ? "" : name + " ";
            _ed.DeleteRange(line.Position, oldLen);
            _ed.InsertText(line.Position, insert);
            if (i == caretLine) caretShift = insert.Length - oldLen;
        }
        int pos = _ed.Lines[caretLine].Position + Math.Max(0, caretCol + caretShift);
        if (a == b) _ed.GotoPosition(Math.Min(pos, _ed.Lines[caretLine].EndPosition));
    }

    void WrapBlock(string name)
    {
        var (a, b) = SelectedLines();
        bool hasSelection = _ed.SelectionStart != _ed.SelectionEnd;
        var eol = "\r\n";
        if (hasSelection)
        {
            int endPos = _ed.Lines[b].EndPosition;
            var lastText = _ed.Lines[b].Text;
            if (!lastText.EndsWith('\n')) { _ed.InsertText(endPos, eol + ".END"); }
            else _ed.InsertText(endPos, ".END" + eol);
            _ed.InsertText(_ed.Lines[a].Position, name + eol);
            _ed.GotoPosition(_ed.Lines[a].Position + name.Length);
            return;
        }
        int line = _ed.LineFromPosition(_ed.CurrentPosition);
        var cur = _ed.Lines[line].Text.TrimEnd('\r', '\n');
        if (cur.Trim().Length == 0)
        {
            int start = _ed.Lines[line].Position;
            _ed.DeleteRange(start, cur.Length);
            _ed.InsertText(start, name + eol + eol + ".END");
            _ed.GotoPosition(start + name.Length + eol.Length);
        }
        else
        {
            int end = _ed.Lines[line].Position + cur.Length;
            _ed.InsertText(end, eol + name + eol + eol + ".END");
            _ed.GotoPosition(end + eol.Length + name.Length + eol.Length);
        }
    }

    void InsertOwnLine(string text, bool after, bool caretAtEnd = false)
    {
        int line = _ed.LineFromPosition(_ed.CurrentPosition);
        var cur = _ed.Lines[line].Text.TrimEnd('\r', '\n');
        int start = _ed.Lines[line].Position;
        if (cur.Trim().Length == 0)
        {
            _ed.DeleteRange(start, cur.Length);
            _ed.InsertText(start, text);
            _ed.GotoPosition(start + text.Length);
            return;
        }
        if (after)
        {
            int end = start + cur.Length;
            _ed.InsertText(end, "\r\n" + text);
            _ed.GotoPosition(end + 2 + text.Length);
        }
        else
        {
            _ed.InsertText(start, text + "\r\n");
            _ed.GotoPosition(start + text.Length + 2 + (caretAtEnd ? 0 : 0));
        }
    }

    void ToggleComment()
    {
        var (a, b) = SelectedLines();
        bool allCommented = true;
        for (int i = a; i <= b; i++)
            if (!_ed.Lines[i].Text.StartsWith(".#")) { allCommented = false; break; }
        for (int i = a; i <= b; i++)
        {
            var line = _ed.Lines[i];
            if (allCommented)
            {
                int n = line.Text.StartsWith(".# ") ? 3 : 2;
                _ed.DeleteRange(line.Position, n);
            }
            else _ed.InsertText(line.Position, ".# ");
        }
    }

    /// <summary>{link:selected text|} with the caret where the target name goes;
    /// with nothing selected, {link:|} with the caret on the text.</summary>
    void InsertLink()
    {
        int s = _ed.SelectionStart, e = _ed.SelectionEnd;
        var sel = _ed.SelectedText;
        if (s == e || sel.Contains('\n'))
        {
            _ed.InsertText(e, "{link:|}");
            _ed.GotoPosition(e + 6);
            return;
        }
        _ed.ReplaceSelection("{link:" + sel + "|}");
        _ed.GotoPosition(s + 6 + sel.Length + 1);
    }

    void WrapInline(string open, string close)
    {
        int s = _ed.SelectionStart, e = _ed.SelectionEnd;
        if (s == e)
        {
            _ed.InsertText(s, open + close);
            _ed.GotoPosition(s + open.Length);
            return;
        }
        var sel = _ed.SelectedText;
        // toggle off if the selection is already wrapped
        if (sel.Length >= open.Length + close.Length && sel.StartsWith(open) && sel.EndsWith(close))
        {
            _ed.ReplaceSelection(sel[open.Length..^close.Length]);
            _ed.SetSelection(s + sel.Length - open.Length - close.Length, s);
            return;
        }
        _ed.ReplaceSelection(open + sel + close);
        _ed.SetSelection(s + open.Length + sel.Length, s + open.Length);
    }

    // ===================================================================== files

    void NewFile()
    {
        _ed.Text = "";
        _ed.EmptyUndoBuffer();
        _ed.SetSavePoint();
        _path = null; _exportPath = null;
        _labels = Array.Empty<string>();
        Reparse();
        UpdateTitle();
    }

    void OpenDialog()
    {
        using var d = new OpenFileDialog
        {
            Filter = "SP-Write manuscripts (*.spw)|*.spw|Text files (*.txt)|*.txt|All files (*.*)|*.*",
            InitialDirectory = _prefs.LastFolder,
        };
        if (d.ShowDialog(this) == DialogResult.OK) OpenFile(d.FileName);
    }

    void OpenFile(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            _ed.Text = text;
            _ed.EmptyUndoBuffer();
            _ed.SetSavePoint();
            _path = Path.GetFullPath(path);
            _exportPath = null;
            _prefs.LastFolder = Path.GetDirectoryName(_path) ?? "";
            _labels = Array.Empty<string>();
            Reparse();
            UpdateTitle();
            _stMsg.Text = $"Opened {Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open {path}\n\n{ex.Message}", "SP-Write", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    bool Save() => _path == null ? SaveAs() : WriteTo(_path);

    bool SaveAs()
    {
        using var d = new SaveFileDialog
        {
            Filter = "SP-Write manuscript (*.spw)|*.spw|Text file (*.txt)|*.txt|All files (*.*)|*.*",
            DefaultExt = "spw",
            AddExtension = true,
            InitialDirectory = _path != null ? Path.GetDirectoryName(_path) : _prefs.LastFolder,
            FileName = _path != null ? Path.GetFileName(_path) : "Untitled.spw",
        };
        if (d.ShowDialog(this) != DialogResult.OK) return false;
        _exportPath = null;
        return WriteTo(d.FileName);
    }

    bool WriteTo(string path)
    {
        try
        {
            // plain UTF-8 text, no byte-order mark, exactly what is on screen
            var tmp = path + ".saving";
            File.WriteAllText(tmp, _ed.Text, new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
            _path = Path.GetFullPath(path);
            _prefs.LastFolder = Path.GetDirectoryName(_path) ?? "";
            _ed.SetSavePoint();
            // a new folder may hold a different stylesheet of the same name
            if (Settings.StylesheetOf(_ed.Text) != null) Reparse();
            UpdateTitle();
            _stMsg.Text = $"Saved {Path.GetFileName(path)}";
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not save {path}\n\n{ex.Message}", "SP-Write", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    bool ConfirmDiscard()
    {
        if (!_ed.Modified) return true;
        var name = _path == null ? "Untitled" : Path.GetFileName(_path);
        var r = MessageBox.Show(this, $"Save changes to {name}?", "SP-Write",
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (r == DialogResult.Cancel) return false;
        if (r == DialogResult.Yes) return Save();
        return true;
    }

    void ImportOld()
    {
        if (!ConfirmDiscard()) return;
        using var d = new OpenFileDialog
        {
            Title = "Import an older manuscript",
            Filter = "Text files (*.txt;*.md)|*.txt;*.md|All files (*.*)|*.*",
            InitialDirectory = _prefs.LastFolder,
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        _ed.Text = Importer.FromMarkdownStyle(File.ReadAllText(d.FileName));
        _ed.EmptyUndoBuffer();
        _path = Path.ChangeExtension(d.FileName, ".spw");
        if (File.Exists(_path)) _path = null;   // never overwrite silently; Save asks
        _exportPath = null;
        Reparse();
        UpdateTitle();
        _stMsg.Text = $"Imported {Path.GetFileName(d.FileName)}; save it as .spw";
    }

    void Export(ExportFormat fmt, bool ask)
    {
        if (_path == null && !ask)
        {
            if (MessageBox.Show(this, "Save the manuscript first, so the export can go beside it?", "SP-Write",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK || !SaveAs())
                return;
        }
        string? target;
        if (!ask && _exportPath != null && _exportFormat == fmt) target = _exportPath;
        else if (!ask) target = Path.ChangeExtension(_path!, Exporter.Extension(fmt));
        else
        {
            var ext = Exporter.Extension(fmt);
            using var d = new SaveFileDialog
            {
                Filter = fmt switch
                {
                    ExportFormat.Idml => "InDesign document (*.idml)|*.idml",
                    ExportFormat.Docx => "Word document (*.docx)|*.docx",
                    _ => "InDesign story (*.icml)|*.icml",
                },
                DefaultExt = ext.TrimStart('.'),
                AddExtension = true,
                InitialDirectory = _path != null ? Path.GetDirectoryName(_path) : _prefs.LastFolder,
                FileName = Path.GetFileNameWithoutExtension(_path ?? "Untitled") + ext,
            };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            target = d.FileName;
        }
        try
        {
            var res = Exporter.Export(_ed.Text, _settings, target, fmt, _path);
            _exportPath = target; _exportFormat = fmt;
            int n = res.Errors.Count();
            _stMsg.Text = $"Exported {Path.GetFileName(target)}" + (n > 0 ? $" with {n} problem{(n == 1 ? "" : "s")} (F8)" : "");
        }
        catch (IOException ex)
        {
            MessageBox.Show(this, $"Could not write {target}\n\n{ex.Message}\n\nIf it is open in Word, close it there first.",
                "SP-Write", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ===================================================================== tools

    void CheckDocument()
    {
        Reparse();
        var errs = _parse!.Errors.ToList();
        if (errs.Count == 0)
        {
            MessageBox.Show(this, "No problems found.", "Check Document", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var sb = new StringBuilder();
        foreach (var (line, msg) in errs.Take(40)) sb.AppendLine($"Line {line}: {msg}");
        if (errs.Count > 40) sb.AppendLine($"... and {errs.Count - 40} more");
        MessageBox.Show(this, sb.ToString(), $"Check Document: {errs.Count} problem{(errs.Count == 1 ? "" : "s")}",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
        NextProblem();
    }

    void NextProblem()
    {
        if (_parse == null) return;
        int cur = _ed.LineFromPosition(_ed.CurrentPosition);
        var errs = _parse.Errors.Select(e => e.Line - 1).ToList();
        if (errs.Count == 0) { _stMsg.Text = "No problems"; return; }
        int next = errs.FirstOrDefault(l => l > cur, errs[0]);
        _ed.Lines[next].Goto();
        _ed.ScrollCaret();
        _stMsg.Text = $"Line {next + 1}: {_parse.Lines[next].Error}";
    }

    void GoToLine()
    {
        var s = Prompt.Ask(this, "Go to Line", $"Line number (1 - {_ed.Lines.Count}):", "");
        if (int.TryParse(s, out int n) && n >= 1 && n <= _ed.Lines.Count)
        {
            _ed.Lines[n - 1].Goto();
            _ed.ScrollCaret();
        }
    }

    void ShowFind()
    {
        if (_find == null || _find.IsDisposed) _find = new FindForm(_ed);
        if (_ed.SelectedText.Length > 0 && !_ed.SelectedText.Contains('\n')) _find.SetFindText(_ed.SelectedText);
        _find.Show(this);
        _find.Activate();
    }

    void EditSettings()
    {
        // with a .STYLESHEET line, edit that stylesheet; otherwise the user's own settings
        var path = _settings.StylesheetPath ?? Settings.DefaultPath;
        if (!File.Exists(path)) File.WriteAllText(path, Settings.DefaultText, new UTF8Encoding(false));
        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
        _stMsg.Text = $"After saving {Path.GetFileName(path)}, choose Tools > Reload Commands";
    }

    void ReloadSettings()
    {
        _settings = Settings.ForDocument(_ed.Text, _path);
        var name = Settings.StylesheetOf(_ed.Text);
        _sheetKey = name == null ? "" : name + "|" + (Settings.FindStylesheet(name, _path) ?? "?");
        BuildInsertMenu();
        _labels = Array.Empty<string>();
        ApplyMarginWidths();
        Reparse();
        _stMsg.Text = _settings.LoadErrors.Count > 0
            ? "Command settings: " + _settings.LoadErrors[0]
            : $"Loaded {_settings.Commands.Count} commands";
    }

    void ToggleAssociation()
    {
        try
        {
            if (FileAssociation.IsRegistered())
            {
                FileAssociation.Unregister();
                _stMsg.Text = ".spw files no longer open with SP-Write";
            }
            else
            {
                FileAssociation.Register();
                _stMsg.Text = ".spw files now open with SP-Write when double-clicked";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "SP-Write", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    void OpenReference()
    {
        var pdf = Path.Combine(AppContext.BaseDirectory, "SP-Write Commands.pdf");
        if (File.Exists(pdf)) Process.Start(new ProcessStartInfo(pdf) { UseShellExecute = true });
        else MessageBox.Show(this, "SP-Write Commands.pdf is not next to SP-Write.exe.", "SP-Write",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // ================================================================ lifecycle

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        bool automated = ScreenshotPath != null || SelfTestPath != null;
        if (!automated && !ConfirmDiscard()) { e.Cancel = true; return; }
        _prefs.Maximized = WindowState == FormWindowState.Maximized;
        if (WindowState == FormWindowState.Normal) _prefs.SetBounds(Bounds);
        _prefs.Zoom = _ed.Zoom;
        if (!automated) _prefs.Save();
        base.OnFormClosing(e);
    }

    // ================================================================ self-test

    public string? SelfTestPath;

    /// <summary>
    /// Drives the Insert actions and file saving directly (no keystrokes) and writes
    /// PASS/FAIL lines to SelfTestPath. Run with  SP-Write --selftest results.txt
    /// </summary>
    void RunSelfTest()
    {
        var log = new StringBuilder();
        int fails = 0;
        CommandDef C(string n) => _settings.Find(n)!;
        void Case(string name, string start, int selStart, int selEnd, Action act, string expect, int? caret = null)
        {
            _ed.Text = start;
            _ed.SetSelection(selEnd, selStart);
            act();
            var got = _ed.Text;
            bool ok = got == expect && (caret == null || _ed.CurrentPosition == caret);
            if (!ok) fails++;
            log.AppendLine($"{(ok ? "PASS" : "FAIL")} {name}" + (ok ? "" :
                $"\n     expected [{expect.Replace("\r\n", "\\n")}] caret {caret}\n     got      [{got.Replace("\r\n", "\\n")}] caret {_ed.CurrentPosition}"));
        }
        const string N = "\r\n";
        Case("H1 on a plain line", "Hello", 0, 0, () => InsertCommand(C(".H1")), ".H1 Hello");
        Case("H2 replaces H1", ".H1 Hello", 6, 6, () => InsertCommand(C(".H2")), ".H2 Hello", 6);
        Case("P removes the command", ".H2 Hello", 5, 5, () => InsertCommand(C(".P")), "Hello", 1);
        Case("H1 on an empty line", "", 0, 0, () => InsertCommand(C(".H1")), ".H1 ", 4);
        Case("bullets on three lines", "a" + N + "b" + N + "c", 0, 7, () => InsertCommand(C(".BL")), ".BL a" + N + ".BL b" + N + ".BL c");
        Case("bullets skip blank lines", "a" + N + N + "c", 0, 6, () => InsertCommand(C(".BL")), ".BL a" + N + N + ".BL c");
        Case("selection ending at a line start leaves that line", "a" + N + "b", 0, 3, () => InsertCommand(C(".BL")), ".BL a" + N + "b");
        Case("para key leaves .CODE alone", ".CODE" + N + "x", 0, 8, () => InsertCommand(C(".H1")), ".CODE" + N + ".H1 x");
        Case("code block on empty line", "", 0, 0, () => InsertCommand(C(".CODE")), ".CODE" + N + N + ".END", 7);
        Case("code block after text", "text", 2, 2, () => InsertCommand(C(".CODE")), "text" + N + ".CODE" + N + N + ".END", 13);
        Case("code block around selection", "x" + N + "y", 0, 4, () => InsertCommand(C(".CODE")), ".CODE" + N + "x" + N + "y" + N + ".END");
        Case("table around lines ending in newline", "a | b" + N + "c | d" + N, 0, 14, () => InsertCommand(C(".TABLE")),
            ".TABLE" + N + "a | b" + N + "c | d" + N + ".END" + N);
        Case("bold wraps selection", "one two", 4, 7, () => InsertCommand(C("@bold")), "one **two**");
        Case("bold unwraps marked selection", "one **two**", 4, 11, () => InsertCommand(C("@bold")), "one two");
        Case("italic with no selection", "ab", 1, 1, () => InsertCommand(C("@italic")), "a**b", 2);
        Case("red with no selection", "", 0, 0, () => InsertCommand(C("@red")), "{red:}", 5);
        Case("footnote wraps selection", "see note", 4, 8, () => InsertCommand(C("@footnote")), "see [^note]");
        Case("index entry after selected word", "the ProDOS way", 4, 10, () => InsertCommand(C("@index")), "the ProDOS[#ProDOS] way");
        Case("comment on", "x", 0, 0, () => InsertCommand(C(".#")), ".# x");
        Case("comment off", ".# x", 0, 0, () => InsertCommand(C(".#")), "x");
        Case("page break goes above", "Title", 2, 2, () => InsertCommand(C(".PB")), ".PB" + N + "Title");
        Case("END on its own line", "last", 4, 4, () => InsertCommand(C(".END")), "last" + N + ".END");
        Case("anchor wraps selection", "PEN 1.010", 0, 9, () => InsertCommand(C("@anchor")), "{anchor:PEN 1.010}");
        Case("link around selection, caret at the target", "see 1.010 now", 4, 9, () => InsertCommand(C("@link")), "see {link:1.010|} now", 16);
        Case("link with no selection, caret on the text", "x", 1, 1, () => InsertCommand(C("@link")), "x{link:|}", 7);

        // the Insert menu puts a space between a command and what it is
        var menuText = _insertMenu.DropDownItems.OfType<ToolStripMenuItem>().Select(m => m.Text!).ToList();
        bool spacedOk = menuText.Contains(".H1 " + C(".H1").Description) && menuText.Contains("Bold **text**") && !menuText.Any(t => t.Contains('\t'));
        if (!spacedOk) fails++;
        log.AppendLine($"{(spacedOk ? "PASS" : "FAIL")} Insert menu labels are spaced: {menuText[0]}");

        Case("remove blank lines", "a" + N + N + N + "b" + N + "  \t" + N + "c" + N, 0, 0, RemoveBlankLines, "a" + N + "b" + N + "c" + N);
        Case("remove blank lines at the top and the end", N + N + "a" + N + N + N, 0, 0, RemoveBlankLines, "a" + N);
        Case("remove blank lines keeps those in a listing", "a" + N + N + ".CODE" + N + "x" + N + N + "y" + N + ".END" + N + N + "b", 0, 0, RemoveBlankLines,
            "a" + N + ".CODE" + N + "x" + N + N + "y" + N + ".END" + N + "b");
        Case("remove blank lines in a table", ".TABLE" + N + "a | b" + N + N + "c | d" + N + ".END", 0, 0, RemoveBlankLines,
            ".TABLE" + N + "a | b" + N + "c | d" + N + ".END");
        Case("remove blank lines only in the selection", "a" + N + N + "b" + N + N + "c", 0, 6, RemoveBlankLines, "a" + N + "b" + N + N + "c");
        Case("remove blank lines keeps the caret on its text", "a" + N + N + "bcd", 6, 6, RemoveBlankLines, "a" + N + "bcd", 4);
        Case("remove blank lines with none to remove", "a" + N + "b", 0, 0, RemoveBlankLines, "a" + N + "b");
        _ed.Text = ".H1 a" + N + N + "b" + N + N + "c" + N + N + "d"; _ed.EmptyUndoBuffer();
        bool Gutter() => _parse!.Lines.Select((l, i) => _ed.Lines[i].MarginText.Trim() == l.Label).All(x => x);
        _ed.SetSelection(0, 0); RemoveBlankLines();
        bool blankOk = Gutter() && _stMsg.Text == "Removed 3 blank lines";
        var blankMsg = _stMsg.Text;
        _ed.Undo(); Reparse();
        blankOk &= _ed.Text == ".H1 a" + N + N + "b" + N + N + "c" + N + N + "d" && Gutter();
        if (!blankOk) fails++;
        log.AppendLine($"{(blankOk ? "PASS" : "FAIL")} one undo brings blank lines back, style column follows ({blankMsg})");
        _ed.Text = string.Concat(Enumerable.Repeat("text" + N + N, 20000));
        var clock = Stopwatch.StartNew();
        _ed.SetSelection(0, 0); RemoveBlankLines();
        long ms = clock.ElapsedMilliseconds;
        clock.Restart(); _ed.InsertText(0, "x\r\n"); Reparse(); long re = clock.ElapsedMilliseconds;
        bool bigOk = _ed.Lines.Count == 20002 && ms < 10000;
        if (!bigOk) fails++;
        log.AppendLine($"{(bigOk ? "PASS" : "FAIL")} 20,000 blank lines removed in {ms} ms; redraw after a new line {re} ms");

        // undo restores in one step
        _ed.Text = "a" + N + "b"; _ed.EmptyUndoBuffer();
        _ed.SetSelection(4, 0); InsertCommand(C(".BL")); _ed.Undo();
        bool undoOk = _ed.Text == "a" + N + "b";
        if (!undoOk) fails++;
        log.AppendLine($"{(undoOk ? "PASS" : "FAIL")} one undo reverses a multi-line insert");

        // save writes exactly the text, UTF-8 without a BOM
        var tmp = Path.Combine(Path.GetTempPath(), "spw-selftest.spw");
        _ed.Text = ".H1 Café" + N + "body — text" + N;
        WriteTo(tmp);
        var bytes = File.ReadAllBytes(tmp);
        bool saveOk = File.ReadAllText(tmp) == _ed.Text && !(bytes.Length > 2 && bytes[0] == 0xEF && bytes[1] == 0xBB) && !_ed.Modified;
        if (!saveOk) fails++;
        log.AppendLine($"{(saveOk ? "PASS" : "FAIL")} save is plain UTF-8, no BOM, marks unmodified");
        File.Delete(tmp);

        // the parser sees what the gutter shows
        _ed.Text = ".H1 A" + N + ".CODE" + N + "x" + N + ".END" + N + "b";
        Reparse();
        var labels = string.Join(",", _parse!.Lines.Select(l => l.Label));
        bool gutterOk = labels == $"{C(".H1").Style},begin {C(".CODE").Style},{C(".CODE").Style},end code,{_settings.BodyStyle}";
        if (!gutterOk) fails++;
        log.AppendLine($"{(gutterOk ? "PASS" : "FAIL")} gutter labels: {labels}");

        // a .STYLESHEET first line switches the command set; without it the user's own returns
        void Check(string name, bool ok, string detail = "")
        {
            if (!ok) fails++;
            log.AppendLine($"{(ok ? "PASS" : "FAIL")} {name}" + (ok || detail.Length == 0 ? "" : "\n     " + detail));
        }
        var sheetDir = Path.Combine(Path.GetTempPath(), "spw-selftest-sheet");
        Directory.CreateDirectory(sheetDir);
        File.WriteAllText(Path.Combine(sheetDir, "T.ss"), "## Law\n.SEC | para | section | | Section\n.H1 | para | level one | | Renamed\n");
        File.WriteAllText(Path.Combine(sheetDir, "U.ss"), "## Other\n.ART | para | article | | Article\n");
        var savedPath = _path;
        _path = Path.Combine(sheetDir, "doc.spw");
        _ed.Text = ".# a comment may come first" + N + ".STYLESHEET T" + N + ".SEC 1. Text" + N + ".H1 A" + N + ".BL item";
        Reparse();
        labels = string.Join(",", _parse!.Lines.Select(l => l.Label));
        Check("stylesheet styles apply", labels == "comment,stylesheet,section,level one,bullet" && !_parse.Errors.Any(), labels);
        bool menuHasSec = _insertMenu.DropDownItems.OfType<ToolStripMenuItem>().Any(m => m.Text!.StartsWith(".SEC"));
        Check("stylesheet commands reach the Insert menu", menuHasSec);
        _ed.Text = ".STYLESET T.ss" + N + ".SEC x";
        Reparse();
        Check(".STYLESET with an extension works too", _parse.Lines[1].Label == "section" && !_parse.Errors.Any());
        _ed.Text = ".H1 A" + N + ".STYLESHEET T" + N + ".SEC x";
        Reparse();
        Check("stylesheet below the first line is a problem and is ignored",
            _parse.Lines[1].Error?.Contains("first line") == true && _parse.Lines[2].Label == "?" && _settings.StylesheetPath == null);
        _ed.Text = ".STYLESHEET Missing" + N + "x";
        Reparse();
        Check("a missing stylesheet is a problem", _parse.Lines[0].Error?.Contains("not found") == true, _parse.Lines[0].Error ?? "");
        _ed.Text = "x";
        SetStylesheetLine(Path.Combine(sheetDir, "T.ss"));
        Check("Insert stylesheet adds the first line", _ed.Text == ".STYLESHEET T.ss" + N + "x", _ed.Text);
        SetStylesheetLine(Path.Combine(sheetDir, "U.ss"));
        Check("Insert stylesheet replaces the first line", _ed.Text == ".STYLESHEET U.ss" + N + "x" && _settings.Find(".ART") != null, _ed.Text);
        _path = savedPath;
        _ed.Text = "";
        Reparse();
        Check("no stylesheet: own settings again", _settings.StylesheetPath == null && _settings.Find(".ART") == null);
        Directory.Delete(sheetDir, true);

        // anchors and links: no unknown-style problem, the gutter marks anchors, a link
        // finds its target here or in another manuscript of the folder, and a missing one
        // is a problem on its line
        var linkDir = Path.Combine(Path.GetTempPath(), "spw-selftest-links");
        Directory.CreateDirectory(linkDir);
        File.WriteAllText(Path.Combine(linkDir, "Other Code.spw"), ".P {anchor:OTH 5.010}Five." + N);
        savedPath = _path;
        _path = Path.Combine(linkDir, "This Code.spw");
        _ed.Text = ".H1 {anchor:THS 1.010}One" + N +
                   "See {link:1.010|THS 1.010} and {link:**5.010**|OTH 5.010}." + N +
                   ".TABLE" + N + "A | {link:1.010|THS 1.010}" + N + ".END" + N +
                   "Gone: {link:9.990|THS 9.990}.";
        Reparse();
        var li = _parse!.Lines;
        Check("anchor line is clean and marked in the style column", li[0].Error == null && li[0].Label == "⚓ " + C(".H1").Style, li[0].Label + " / " + li[0].Error);
        Check("links to this and another manuscript are clean", li[1].Error == null, li[1].Error ?? "");
        Check("a link's | does not split a table cell", li[3].Error == null && _parse.Doc.Blocks.OfType<Table>().Single().Rows[0].Count == 2);
        Check("a link to a missing anchor is a problem", li[5].Error?.Contains("THS 9.990") == true, li[5].Error ?? "(none)");
        Check("the other manuscript's anchor is found by file",
            _parse.Doc.ForeignAnchors.TryGetValue("OTH 5.010", out var of) && Path.GetFileName(of) == "Other Code.spw");
        _ed.Text = "{anchor:A}{anchor:A}";
        Reparse();
        Check("an anchor named twice is a problem", _parse.Lines[0].Error?.Contains("already") == true, _parse.Lines[0].Error ?? "(none)");
        _path = savedPath;
        _ed.Text = "";
        Reparse();
        Directory.Delete(linkDir, true);
        Check("bookmark names", LinkUrls.Bookmark("PEN 230.010") == "PEN_230_010" && LinkUrls.Bookmark("1.2") == "A_1_2");
        Check("link address", LinkUrls.Build(LinkUrls.DefaultPattern, "HSC 1930.010", @"x\Health and Safety Code.spw") ==
            "https://federaldeskbook.com/california-recodified/codes/health-and-safety-code/ch-1930.html#s-1930.010");

        // every hotkey parses, and no two menu items share one
        var seen = new Dictionary<Keys, string>();
        void Walk(ToolStripItemCollection items)
        {
            foreach (ToolStripItem it in items)
                if (it is ToolStripMenuItem mi)
                {
                    if (mi.ShortcutKeys != Keys.None)
                    {
                        if (seen.TryGetValue(mi.ShortcutKeys, out var other))
                        { fails++; log.AppendLine($"FAIL {mi.ShortcutKeys} on both '{other}' and '{mi.Text}'"); }
                        else seen[mi.ShortcutKeys] = mi.Text ?? "";
                    }
                    Walk(mi.DropDownItems);
                }
        }
        Walk(_menu.Items);
        foreach (var c in _settings.Commands.Where(c => c.Hotkey.Length > 0))
            if (Hotkey.Parse(c.Hotkey) == Keys.None) { fails++; log.AppendLine($"FAIL hotkey '{c.Hotkey}' for {c.Name} does not parse"); }
        log.AppendLine($"PASS {seen.Count} menu shortcuts checked for clashes");

        log.AppendLine(fails == 0 ? "ALL PASSED" : $"{fails} FAILED");
        File.WriteAllText(SelfTestPath!, log.ToString());
        _ed.SetSavePoint();
        Close();
    }

    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _ed.Focus();
        if (SelfTestPath != null) { BeginInvoke(RunSelfTest); return; }
        if (ScreenshotPath == null) return;
        var t = new System.Windows.Forms.Timer { Interval = 900 };
        t.Tick += (_, _) =>
        {
            t.Stop();
            using var bmp = new Bitmap(Width, Height);
            using (var g = Graphics.FromImage(bmp))
            {
                var hdc = g.GetHdc();
                PrintWindow(Handle, hdc, 2);   // PW_RENDERFULLCONTENT
                g.ReleaseHdc(hdc);
            }
            bmp.Save(ScreenshotPath, ImageFormat.Png);
            Close();
        };
        t.Start();
    }
}

/// <summary>Parses "Ctrl+Shift+K", "Ctrl+1", "Ctrl+Enter", "F5" into Keys.</summary>
public static class Hotkey
{
    public static Keys Parse(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Keys.None;
        Keys k = Keys.None;
        foreach (var part in s.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl": case "control": k |= Keys.Control; break;
                case "shift": k |= Keys.Shift; break;
                case "alt": k |= Keys.Alt; break;
                case "enter": case "return": k |= Keys.Enter; break;
                case "space": k |= Keys.Space; break;
                case "/": k |= Keys.OemQuestion; break;
                case ".": k |= Keys.OemPeriod; break;
                default:
                    if (part.Length == 1 && char.IsDigit(part[0])) k |= Keys.D0 + (part[0] - '0');
                    else if (part.Length == 1 && char.IsLetter(part[0])) k |= (Keys)char.ToUpperInvariant(part[0]);
                    else if (Enum.TryParse<Keys>(part, true, out var named)) k |= named;
                    else return Keys.None;
                    break;
            }
        }
        return k;
    }
}
