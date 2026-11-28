using ScintillaNET;

namespace SPWrite;

/// <summary>Modeless Find and Replace window.</summary>
public sealed class FindForm : Form
{
    readonly Scintilla _ed;
    readonly TextBox _find = new() { Width = 260 };
    readonly TextBox _repl = new() { Width = 260 };
    readonly CheckBox _case = new() { Text = "Match case", AutoSize = true };
    readonly CheckBox _word = new() { Text = "Whole word", AutoSize = true };
    readonly Label _msg = new() { AutoSize = true, ForeColor = Color.FromArgb(0xB0, 0, 0x20) };

    public FindForm(Scintilla ed)
    {
        _ed = ed;
        Text = "Find and Replace";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        KeyPreview = true;

        var grid = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Padding = new Padding(8) };
        grid.Controls.Add(new Label { Text = "Find:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        grid.Controls.Add(_find, 1, 0);
        grid.Controls.Add(new Label { Text = "Replace:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        grid.Controls.Add(_repl, 1, 1);
        var opts = new FlowLayoutPanel { AutoSize = true };
        opts.Controls.AddRange(new Control[] { _case, _word });
        grid.Controls.Add(opts, 1, 2);
        grid.Controls.Add(_msg, 1, 3);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true };
        Button B(string t, Action a)
        {
            var b = new Button { Text = t, Width = 100 };
            b.Click += (_, _) => a();
            buttons.Controls.Add(b);
            return b;
        }
        AcceptButton = B("Find Next", () => FindNext());
        B("Replace", Replace);
        B("Replace All", ReplaceAll);
        CancelButton = B("Close", Hide);
        grid.Controls.Add(buttons, 2, 0);
        grid.SetRowSpan(buttons, 4);
        Controls.Add(grid);

        KeyDown += (_, e) => { if (e.KeyCode == Keys.F3) { FindNext(); e.Handled = true; } };
        FormClosing += (_, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };
    }

    public void SetFindText(string s) { _find.Text = s; _find.SelectAll(); }

    SearchFlags Flags => (_case.Checked ? SearchFlags.MatchCase : SearchFlags.None)
                       | (_word.Checked ? SearchFlags.WholeWord : SearchFlags.None);

    public bool FindNext()
    {
        _msg.Text = "";
        if (_find.Text.Length == 0) return false;
        _ed.SearchFlags = Flags;
        _ed.TargetStart = _ed.SelectionEnd;
        _ed.TargetEnd = _ed.TextLength;
        int pos = _ed.SearchInTarget(_find.Text);
        if (pos < 0)
        {
            _ed.TargetStart = 0;
            _ed.TargetEnd = _ed.TextLength;
            pos = _ed.SearchInTarget(_find.Text);
            if (pos >= 0) _msg.Text = "Wrapped to the top";
        }
        if (pos < 0) { _msg.Text = "Not found"; return false; }
        _ed.SetSelection(_ed.TargetEnd, _ed.TargetStart);
        _ed.ScrollCaret();
        return true;
    }

    void Replace()
    {
        var cmp = _case.Checked ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (_ed.SelectedText.Equals(_find.Text, cmp) && _find.Text.Length > 0)
            _ed.ReplaceSelection(_repl.Text);
        FindNext();
    }

    void ReplaceAll()
    {
        if (_find.Text.Length == 0) return;
        int count = 0;
        _ed.BeginUndoAction();
        _ed.SearchFlags = Flags;
        _ed.TargetStart = 0;
        _ed.TargetEnd = _ed.TextLength;
        while (_ed.SearchInTarget(_find.Text) >= 0)
        {
            _ed.ReplaceTarget(_repl.Text);
            count++;
            _ed.TargetStart = _ed.TargetEnd;
            _ed.TargetEnd = _ed.TextLength;
        }
        _ed.EndUndoAction();
        _msg.Text = $"Replaced {count}";
    }
}

/// <summary>A one-line input box.</summary>
public static class Prompt
{
    public static string? Ask(IWin32Window owner, string title, string label, string value)
    {
        using var f = new Form
        {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        };
        var p = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(10) };
        var tb = new TextBox { Text = value, Width = 240 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        var row = new FlowLayoutPanel { AutoSize = true };
        row.Controls.AddRange(new Control[] { ok, cancel });
        p.Controls.AddRange(new Control[] { new Label { Text = label, AutoSize = true }, tb, row });
        f.Controls.Add(p);
        f.AcceptButton = ok; f.CancelButton = cancel;
        return f.ShowDialog(owner) == DialogResult.OK ? tb.Text : null;
    }
}

/// <summary>Window and view preferences in %APPDATA%\SP-Write\prefs.txt (key=value).</summary>
public sealed class Prefs
{
    public bool ShowNumbers = true, ShowStyles = true, Wrap = true, Maximized;
    public int Zoom;
    public string Font = "Consolas";
    public float FontSize = 11;
    public string LastFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    int _x = -1, _y = -1, _w = 1100, _h = 760;

    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SP-Write", "prefs.txt");

    public static Prefs Load()
    {
        var p = new Prefs();
        try
        {
            if (!File.Exists(FilePath)) return p;
            foreach (var line in File.ReadAllLines(FilePath))
            {
                int eq = line.IndexOf('=');
                if (eq < 1) continue;
                var k = line[..eq].Trim(); var v = line[(eq + 1)..].Trim();
                switch (k)
                {
                    case "numbers": p.ShowNumbers = v == "1"; break;
                    case "styles": p.ShowStyles = v == "1"; break;
                    case "wrap": p.Wrap = v == "1"; break;
                    case "maximized": p.Maximized = v == "1"; break;
                    case "zoom": int.TryParse(v, out p.Zoom); break;
                    case "font": if (v.Length > 0) p.Font = v; break;
                    case "fontsize": float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out p.FontSize); break;
                    case "folder": if (Directory.Exists(v)) p.LastFolder = v; break;
                    case "bounds":
                        var n = v.Split(',').Select(x => int.TryParse(x, out var i) ? i : -1).ToArray();
                        if (n.Length == 4 && n[2] > 200 && n[3] > 150) (p._x, p._y, p._w, p._h) = (n[0], n[1], n[2], n[3]);
                        break;
                }
            }
            if (p.FontSize < 6 || p.FontSize > 72) p.FontSize = 11;
        }
        catch { }
        return p;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllLines(FilePath, new[]
            {
                $"numbers={(ShowNumbers ? 1 : 0)}",
                $"styles={(ShowStyles ? 1 : 0)}",
                $"wrap={(Wrap ? 1 : 0)}",
                $"maximized={(Maximized ? 1 : 0)}",
                $"zoom={Zoom}",
                $"font={Font}",
                $"fontsize={FontSize.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                $"folder={LastFolder}",
                $"bounds={_x},{_y},{_w},{_h}",
            });
        }
        catch { }
    }

    public Rectangle Bounds(Rectangle work)
    {
        var r = new Rectangle(_x, _y, Math.Min(_w, work.Width), Math.Min(_h, work.Height));
        if (_x < 0 || !Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r)))
            r = new Rectangle(work.X + (work.Width - r.Width) / 2, work.Y + (work.Height - r.Height) / 2, r.Width, r.Height);
        return r;
    }

    public void SetBounds(Rectangle r) => (_x, _y, _w, _h) = (r.X, r.Y, r.Width, r.Height);
}
