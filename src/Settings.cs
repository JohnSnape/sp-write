using System.Text;

namespace SPWrite;

public enum CmdKind { Para, Code, Block, Table, Special, Role, Char, Option }

/// <summary>One row of the command settings file.</summary>
public sealed class CommandDef
{
    public string Name = "";        // ".H1", ".CODE", "@bold" ...
    public CmdKind Kind;
    public string Style = "";       // InDesign / Word style name
    public string Hotkey = "";      // "Ctrl+1", may be empty
    public string Description = "";
    public string Group = "";       // menu group heading, from the "## " lines in the file
}

/// <summary>
/// The command set. Lives in SP-Write.commands.txt beside the exe so the user can
/// rename styles to match a template or add new paragraph commands.
/// </summary>
public sealed class Settings
{
    public List<CommandDef> Commands { get; } = new();
    readonly Dictionary<string, CommandDef> _byName = new(StringComparer.OrdinalIgnoreCase);
    public List<string> LoadErrors { get; } = new();

    public CommandDef? Find(string name) => _byName.TryGetValue(name, out var c) ? c : null;

    /// <summary>Style for a role (@bold) or command (.P); falls back if missing or blank.</summary>
    public string StyleOf(string name, string fallback)
    {
        var c = Find(name);
        return c == null || string.IsNullOrWhiteSpace(c.Style) ? fallback : c.Style;
    }

    public string BodyStyle => StyleOf(".P", "body");

    /// <summary>Address pattern for links into another manuscript (see LinkUrls.Build).</summary>
    public string LinkUrlPattern => StyleOf("@linkurl", LinkUrls.DefaultPattern);

    /// <summary>Word: a link into another manuscript goes to Other.docx#bookmark ("file")
    /// or to the @linkurl address ("url").</summary>
    public bool DocxLinksUseUrl => StyleOf("@linkdocx", "file").Trim().Equals("url", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A SP-Write.commands.txt beside the exe wins (a portable copy on a USB stick);
    /// otherwise it lives in %APPDATA%\SP-Write, which is always writable.
    /// </summary>
    public static string DefaultPath
    {
        get
        {
            var portable = Path.Combine(AppContext.BaseDirectory, "SP-Write.commands.txt");
            if (File.Exists(portable)) return portable;
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SP-Write");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "SP-Write.commands.txt");
        }
    }

    public static Settings Load(string? path = null)
    {
        path ??= DefaultPath;
        string text;
        try
        {
            if (!File.Exists(path)) File.WriteAllText(path, DefaultText, new UTF8Encoding(false));
            text = File.ReadAllText(path);
        }
        catch
        {
            text = DefaultText;   // read-only folder etc.: run on the built-in set
        }
        return WithDefaults(Parse(text));
    }

    /// <summary>
    /// A command the built-in set has but the file lacks (a file from an older version,
    /// or a stylesheet that only lists its own commands) is added next to its menu group,
    /// so every manuscript keeps the basics.
    /// </summary>
    static Settings WithDefaults(Settings s)
    {
        var defaults = Parse(DefaultText);
        foreach (var d in defaults.Commands)
            if (s.Find(d.Name) == null)
                s.Insert(d);
        return s;
    }

    // ============================================================== stylesheets
    //
    // A manuscript whose first line is   .STYLESHEET CA.ss   (or .STYLESET CA.ss) uses
    // the commands in that file instead of the user's own settings. A stylesheet is a
    // command file in the same format; it only needs the commands it adds or renames.

    /// <summary>The stylesheet name as written on the manuscript's .STYLESHEET line.</summary>
    public string? StylesheetName { get; private set; }
    /// <summary>The file it was read from; null when there is none or it was not found.</summary>
    public string? StylesheetPath { get; private set; }
    public string? StylesheetError { get; private set; }

    static readonly System.Text.RegularExpressions.Regex SheetLine = new(
        @"^\.(?:STYLESHEET|STYLESET)(?=\s|$)[ \t]*(.*)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static bool IsStylesheetCommand(string token) =>
        token.Equals(".STYLESHEET", StringComparison.OrdinalIgnoreCase) ||
        token.Equals(".STYLESET", StringComparison.OrdinalIgnoreCase);

    /// <summary>Index of the line a .STYLESHEET may sit on: the first one that is not blank or a .# comment.</summary>
    public static int FirstContentLine(IReadOnlyList<string> lines)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i].Trim();
            if (l.Length == 0 || l.StartsWith(".#")) continue;
            return i;
        }
        return -1;
    }

    /// <summary>The file named by the manuscript's .STYLESHEET line, or null if it has none.</summary>
    public static string? StylesheetOf(string text)
    {
        // only the top of the file matters; avoid splitting a whole book every keystroke
        var head = text.Length > 4000 ? text[..4000] : text;
        var lines = head.Replace("\r\n", "\n").Split('\n');
        int first = FirstContentLine(lines);
        if (first < 0) return null;
        var m = SheetLine.Match(lines[first].TrimEnd('\r'));
        if (!m.Success) return null;
        var name = m.Groups[1].Value.Trim().Trim('"');
        return name;
    }

    /// <summary>Folder for shared stylesheets, beside the command settings file.</summary>
    public static string StylesheetFolder =>
        Path.Combine(Path.GetDirectoryName(DefaultPath)!, "Stylesheets");

    /// <summary>
    /// Looks beside the manuscript first, then in the shared Stylesheets folder.
    /// "CA" also finds CA.ss.
    /// </summary>
    public static string? FindStylesheet(string name, string? manuscriptPath)
    {
        if (name.Length == 0) return null;
        var names = Path.HasExtension(name) ? new[] { name } : new[] { name, name + ".ss" };
        var dirs = new List<string>();
        if (Path.IsPathRooted(name)) dirs.Add("");
        else
        {
            if (manuscriptPath != null) dirs.Add(Path.GetDirectoryName(Path.GetFullPath(manuscriptPath))!);
            dirs.Add(StylesheetFolder);
        }
        foreach (var d in dirs)
            foreach (var n in names)
            {
                var p = d.Length == 0 ? n : Path.Combine(d, n);
                if (File.Exists(p)) return Path.GetFullPath(p);
            }
        return null;
    }

    /// <summary>The command set a manuscript asks for: its stylesheet, or the user's settings.</summary>
    public static Settings ForDocument(string text, string? manuscriptPath)
    {
        var name = StylesheetOf(text);
        if (name == null) return Load();
        if (name.Length == 0)
        {
            var e = Load();
            e.StylesheetName = name;
            e.StylesheetError = ".STYLESHEET needs a file name, such as .STYLESHEET CA.ss";
            return e;
        }
        var path = FindStylesheet(name, manuscriptPath);
        if (path == null)
        {
            var e = Load();
            e.StylesheetName = name;
            e.StylesheetError = $"stylesheet {name} not found beside the manuscript or in {StylesheetFolder}";
            return e;
        }
        Settings s;
        try { s = Parse(File.ReadAllText(path)); }
        catch (Exception ex)
        {
            var e = Load();
            e.StylesheetName = name;
            e.StylesheetError = $"could not read stylesheet {name}: {ex.Message}";
            return e;
        }
        for (int i = 0; i < s.LoadErrors.Count; i++)
            s.LoadErrors[i] = Path.GetFileName(path) + ": " + s.LoadErrors[i];
        s = WithDefaults(s);
        s.StylesheetName = name;
        s.StylesheetPath = path;
        return s;
    }

    void Add(CommandDef c)
    {
        Commands.Add(c);
        _byName[c.Name] = c;
    }

    /// <summary>Adds after the last command of the same menu group, or at the end.</summary>
    void Insert(CommandDef c)
    {
        int at = Commands.FindLastIndex(x => x.Group == c.Group);
        Commands.Insert(at < 0 ? Commands.Count : at + 1, c);
        _byName[c.Name] = c;
    }

    public static Settings Parse(string text)
    {
        var s = new Settings();
        string group = "";
        int n = 0;
        foreach (var raw in text.Split('\n'))
        {
            n++;
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("##")) { group = line.TrimStart('#').Trim(); continue; }
            if (line.TrimStart().StartsWith("#") || string.IsNullOrWhiteSpace(line)) continue;
            var f = line.Split('|').Select(x => x.Trim()).ToArray();
            if (f.Length < 2) { s.LoadErrors.Add($"settings line {n}: needs at least command | kind"); continue; }
            if (!Enum.TryParse<CmdKind>(f[1], true, out var kind))
            {
                s.LoadErrors.Add($"settings line {n}: unknown kind '{f[1]}'");
                continue;
            }
            var name = f[0];
            if (!(name.StartsWith('.') || name.StartsWith('@')) || name.Length < 2)
            {
                s.LoadErrors.Add($"settings line {n}: command must start with . or @");
                continue;
            }
            s.Add(new CommandDef
            {
                Name = name.StartsWith('.') ? name.ToUpperInvariant() : name.ToLowerInvariant(),
                Kind = kind,
                Style = f.Length > 2 ? f[2] : "",
                Hotkey = f.Length > 3 ? f[3] : "",
                Description = f.Length > 4 ? string.Join(" | ", f.Skip(4)) : "",
                Group = group,
            });
        }
        return s;
    }

    public const string DefaultText =
"""
# SP-Write command settings
#
# One command per line:   command | kind | style name | hotkey | description
#
# kind is one of:
#   para     the style for the text on the rest of the line
#   code     a program listing, kept exactly as typed, ending with .END
#   block    plain lines inside take this style, ending with .END
#   table    a table, cells split by |, ending with .END
#   special  built-in commands (.FIG .PB .END .#); only hotkey and description apply
#   role     the style used for built-in markup (bold, footnotes, table header ...)
#   char     a character style you mark as {name:text}; @red gives {red:text}
#   option   a setting; the third column holds its value
#
# Style names must match the template exactly, capital letters included.
#
# Change the style names to match the paragraph and character styles in your
# InDesign template. Add your own "para" commands whenever you like; they appear in
# the Insert menu the next time SP-Write starts. Lines starting with ## are menu groups.

## Headings
.H1    | para    | h1             | Ctrl+1       | Main heading
.H2    | para    | h2             | Ctrl+2       | Subheading
.H3    | para    | h3             | Ctrl+3       | Minor heading
.H4    | para    | h4             | Ctrl+4       | Smallest heading

## Paragraphs
.P     | para    | body           | Ctrl+0       | Body paragraph (a line with no command is body too)
.P1    | para    | body first     | Ctrl+9       | First paragraph after a heading
.FH    | para    | figure header  | Ctrl+Shift+H | Figure header, such as Figure 3-1: The disk map
.BL    | para    | bullet         | Ctrl+L       | Bulleted list item
.NL1   | para    | numbered list first | Ctrl+Shift+1 | First item of a numbered list; numbering restarts at 1
.NL    | para    | numbered list  | Ctrl+Shift+L | Next item of a numbered list; numbering continues
.BQ    | para    | quote          | Ctrl+Q       | Block quotation
.NOTE  | para    | note           | Ctrl+Shift+O | Note or callout

## Blocks
.CODE  | code    | code           | Ctrl+Shift+K | Program listing, kept exactly as typed; ends with .END
.TABLE | table   | table text     | Ctrl+Shift+T | Table: cells split by |, first row is the header; ends with .END
.BOX   | block   | sidebar        | Ctrl+Shift+B | Sidebar: plain lines inside take this style; ends with .END
.END   | special |                | Ctrl+Shift+E | Ends a .CODE, .TABLE or .BOX block

## Layout
.FIG   | special | figure header  | Ctrl+Shift+G | Figure:  .FIG filename Figure header text
.PB    | special |                | Ctrl+Enter   | Start the next paragraph on a new page
.#     | special |                | Ctrl+Shift+3 | Comment: the line is never exported
.STYLESHEET | special |           |              | Use a stylesheet's commands: .STYLESHEET CA.ss as the first line

## Text styles
@bold       | role | bold         | Ctrl+B       | **bold**
@italic     | role | italic       | Ctrl+I       | *italic*
@bolditalic | role | bold italic  | Ctrl+Shift+I | ***bold italic***
@code       | role | inline code  | Ctrl+K       | `code in a sentence`
@red        | char | red text     | Ctrl+Shift+R | {red:text}
@blue       | char | blue text    | Ctrl+Shift+U | {blue:text}
@green      | char | green text   | Ctrl+Shift+N | {green:text}

## Notes
@footnote   | role | footnote     | Ctrl+Shift+F | [^footnote text]
@index      | role |              | Ctrl+Shift+X | [#index entry]  or  [#Topic; subtopic]
@tablehead  | role | table header |              | Style of a table's header row

## Links
@anchor     | role |              | Ctrl+Shift+A | {anchor:NAME} marks a place a link can jump to; no visible text
@link       | role |              | Ctrl+Shift+J | Link: text that jumps to an anchor, written {link:text, a bar, NAME}
@linkurl    | option | https://federaldeskbook.com/california-recodified/codes/{code-slug}/ch-{chapter}.html#s-{section} | | Address for a link to an anchor in another manuscript of the folder (InDesign; Word too when @linkdocx is url)
@linkdocx   | option | file         |              | Word links into another manuscript: file = Other.docx#bookmark, url = the @linkurl address
""";
}

