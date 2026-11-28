using System.Text;

namespace SPWrite;

/// <summary>
/// The anchors defined by every manuscript in a folder, so a {link:} can point into
/// another manuscript (a Penal Code section citing the Health and Safety Code). Each
/// file is read once and read again only when its size or time changes.
/// </summary>
public static class AnchorIndex
{
    sealed class FileEntry
    {
        public DateTime Time;
        public long Size;
        public List<string> Names = new();
    }

    sealed class FolderEntry
    {
        public string Signature = "";
        public Dictionary<string, string> Map = new(StringComparer.Ordinal);   // anchor -> file
    }

    static readonly Dictionary<string, FileEntry> _files = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, FolderEntry> _folders = new(StringComparer.OrdinalIgnoreCase);
    static readonly object _lock = new();

    /// <summary>Anchor name -> full path of the .spw file in the folder that defines it.</summary>
    public static IReadOnlyDictionary<string, string> For(string folder)
    {
        lock (_lock)
        {
            string[] paths;
            try { paths = Directory.GetFiles(folder, "*.spw"); }
            catch { return new Dictionary<string, string>(); }
            Array.Sort(paths, StringComparer.OrdinalIgnoreCase);

            var sig = new StringBuilder();
            var infos = new List<(string Path, FileInfo Info)>();
            foreach (var p in paths)
            {
                var fi = new FileInfo(p);
                infos.Add((p, fi));
                sig.Append(p).Append('|').Append(fi.Length).Append('|').Append(fi.LastWriteTimeUtc.Ticks).Append('\n');
            }
            if (_folders.TryGetValue(folder, out var fe) && fe.Signature == sig.ToString()) return fe.Map;

            fe = new FolderEntry { Signature = sig.ToString() };
            foreach (var (p, fi) in infos)
            {
                if (!_files.TryGetValue(p, out var e) || e.Size != fi.Length || e.Time != fi.LastWriteTimeUtc)
                {
                    e = new FileEntry { Size = fi.Length, Time = fi.LastWriteTimeUtc };
                    try { e.Names = Scan(File.ReadAllText(p)); } catch { /* unreadable: no anchors */ }
                    _files[p] = e;
                }
                foreach (var n in e.Names) fe.Map.TryAdd(n, Path.GetFullPath(p));
            }
            _folders[folder] = fe;
            return fe.Map;
        }
    }

    /// <summary>The anchor names in a manuscript's text, found without a full parse.</summary>
    public static List<string> Scan(string text)
    {
        var names = new List<string>();
        int i = 0;
        while ((i = text.IndexOf("{anchor:", i, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            if (i > 0 && text[i - 1] == '\\' && !(i > 1 && text[i - 2] == '\\')) { i += 8; continue; }
            int k = i + 8;
            while (k < text.Length && text[k] != '}' && text[k] != '\n')
            {
                if (text[k] == '\\') k++;
                k++;
            }
            if (k < text.Length && text[k] == '}')
            {
                var name = Parser.Unescape(text[(i + 8)..k]).Trim();
                if (name.Length > 0) names.Add(name);
            }
            i = k;
        }
        return names;
    }
}

/// <summary>Checks every {link:} target and records where each one lives.</summary>
public static class LinkCheck
{
    /// <summary>
    /// A target defined in this manuscript is local. Otherwise the other manuscripts in
    /// the folder of sourcePath are searched; a target found nowhere is a problem on the
    /// link's line (and exports as plain text).
    /// </summary>
    public static void Apply(ParseResult res, string? sourcePath)
    {
        var doc = res.Doc;
        doc.ForeignAnchors.Clear();
        IReadOnlyDictionary<string, string>? folder = null;
        string? self = sourcePath == null ? null : Path.GetFullPath(sourcePath);
        foreach (var (line, target) in res.LinkSites)
        {
            if (doc.LocalAnchors.Contains(target)) continue;
            if (self != null)
            {
                folder ??= AnchorIndex.For(Path.GetDirectoryName(self)!);
                // the manuscript's own saved copy does not count: its current text is what matters
                if (folder.TryGetValue(target, out var file) && !string.Equals(file, self, StringComparison.OrdinalIgnoreCase))
                {
                    doc.ForeignAnchors[target] = file;
                    continue;
                }
            }
            res.Lines[line].Error ??= self == null
                ? $"link target {target} is not an anchor in this manuscript (save it beside the others to link to them)"
                : $"link target {target} is not an anchor in this manuscript or the others in its folder";
        }
    }
}

/// <summary>Addresses for links to anchors in other manuscripts.</summary>
public static class LinkUrls
{
    public const string DefaultPattern =
        "https://federaldeskbook.com/california-recodified/codes/{code-slug}/ch-{chapter}.html#s-{section}";

    /// <summary>
    /// Fills the @linkurl pattern for an anchor in another manuscript.
    ///   {name}       the whole anchor name            PEN 230.010
    ///   {code}       the part before the first space   PEN
    ///   {section}    the part after it                 230.010
    ///   {chapter}    the section up to its first dot   230
    ///   {code-slug}  the target manuscript's file name in lower case with dashes
    ///                (Health and Safety Code.spw -> health-and-safety-code)
    ///   {file}       that file name without its extension
    ///   {bookmark}   the Word bookmark name            PEN_230_010
    /// </summary>
    public static string Build(string pattern, string name, string? targetFile)
    {
        int sp = name.IndexOf(' ');
        var code = sp < 0 ? name : name[..sp];
        var section = sp < 0 ? "" : name[(sp + 1)..].Trim();
        int dot = section.IndexOf('.');
        var chapter = dot < 0 ? section : section[..dot];
        var file = targetFile == null ? code : Path.GetFileNameWithoutExtension(targetFile);
        string U(string v) => Uri.EscapeDataString(v);
        return pattern
            .Replace("{name}", U(name))
            .Replace("{code}", U(code))
            .Replace("{section}", U(section))
            .Replace("{chapter}", U(chapter))
            .Replace("{code-slug}", Slug(file))
            .Replace("{file}", U(file))
            .Replace("{bookmark}", Bookmark(name));
    }

    public static string Slug(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        return sb.ToString().TrimEnd('-');
    }

    /// <summary>
    /// A Word bookmark name for an anchor: letters, digits and _ only, starting with a
    /// letter, at most 40 characters.  PEN 230.010 -> PEN_230_010
    /// </summary>
    public static string Bookmark(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name)
            sb.Append(ch < 128 && char.IsLetterOrDigit(ch) ? ch : '_');
        var b = sb.ToString();
        if (b.Length == 0 || !char.IsLetter(b[0])) b = "A_" + b;
        if (b.Length > 40)
        {
            // keep it unique: the start of the name plus a short hash of the whole
            uint h = 2166136261;
            foreach (var ch in name) h = (h ^ ch) * 16777619;
            b = b[..31] + "_" + h.ToString("x8");
        }
        return b;
    }
}
