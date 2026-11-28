using System.Text;
using System.Text.RegularExpressions;

namespace SPWrite;

/// <summary>
/// Converts the older manuscript convention (one line per paragraph, ``` fences,
/// **bold**, and Markdown-style # headings, - bullets, 1. lists, > quotes) to SP-Write
/// commands. Inline markers are already the same, so only line starts change.
/// </summary>
public static class Importer
{
    // 1-99 only: a paragraph that happens to start "8086. A DOS ..." is not a list item
    static readonly Regex Numbered = new(@"^\d{1,2}[.)]\s+", RegexOptions.Compiled);
    static readonly Regex TableRule = new(@"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?\s*$", RegexOptions.Compiled);
    // greedy caption: captions may hold brackets of their own, such as [1] to [3]
    static readonly Regex Image = new(@"^\s*!\[(?<cap>.*)\]\((?<file>[^)\s]+)\)\s*$", RegexOptions.Compiled);
    static readonly Regex AutoLink = new(@"<(?<url>(https?|mailto|ftp):[^>\s]+)>", RegexOptions.Compiled);

    public static string FromMarkdownStyle(string text)
    {
        var sb = new StringBuilder();
        bool inCode = false, inTable = false, inComment = false;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw;

            // HTML comments become SP-Write comments: kept in the file, never exported
            if (!inCode && (inComment || line.TrimStart().StartsWith("<!--")))
            {
                var body = line.Trim();
                if (!inComment) body = body[4..];
                inComment = !body.Contains("-->");
                body = body.Replace("-->", "").Trim();
                sb.Append(".# ").Append(body).Append("\r\n");
                continue;
            }

            // Markdown tables: | a | b | rows become a .TABLE block; the |---| rule goes
            if (!inCode && line.TrimStart().StartsWith('|'))
            {
                if (!inTable) { sb.Append(".TABLE\r\n"); inTable = true; }
                if (!TableRule.IsMatch(line)) sb.Append(line.Trim()).Append("\r\n");
                continue;
            }
            if (inTable) { sb.Append(".END\r\n"); inTable = false; }

            if (line.TrimStart().StartsWith("```"))
            {
                sb.Append(inCode ? ".END" : ".CODE").Append("\r\n");
                inCode = !inCode;
                continue;
            }
            if (inCode)
            {
                // A listing line that is exactly .END would close the block early.
                sb.Append(line.Trim().Equals(".END", StringComparison.OrdinalIgnoreCase) ? line.Replace(".", "\\.") : line).Append("\r\n");
                continue;
            }
            // ![caption](images/file.png)  ->  .FIG images/file.png caption
            var img = Image.Match(line);
            if (img.Success)
            {
                var cap = img.Groups["cap"].Value.Trim();
                sb.Append(".FIG ").Append(img.Groups["file"].Value);
                if (cap.Length > 0) sb.Append(' ').Append(cap);
                sb.Append("\r\n");
                continue;
            }

            // <https://...> is just the address in print
            line = AutoLink.Replace(line, "${url}");

            string? cmd = null;
            if (line.StartsWith("#### ")) { cmd = ".H4"; line = line[5..]; }
            else if (line.StartsWith("### ")) { cmd = ".H3"; line = line[4..]; }
            else if (line.StartsWith("## ")) { cmd = ".H2"; line = line[3..]; }
            else if (line.StartsWith("# ")) { cmd = ".H1"; line = line[2..]; }
            else if (line.StartsWith("- ") || line.StartsWith("* ") && !line.StartsWith("**")) { cmd = ".BL"; line = line[2..]; }
            else if (line.StartsWith("> ")) { cmd = ".BQ"; line = line[2..]; }
            else if (Numbered.IsMatch(line))
            {
                // "1." begins a list (numbering restarts); later numbers continue it
                cmd = Regex.IsMatch(line, @"^0*1[.)]\s") ? ".NL1" : ".NL";
                line = Numbered.Replace(line, "", 1);
            }
            else if (line.StartsWith('.')) line = "\\" + line;   // keep a leading dot literal

            sb.Append(cmd == null ? line : cmd + " " + line.Trim()).Append("\r\n");
        }
        if (inCode || inTable) sb.Append(".END\r\n");
        return sb.ToString().TrimEnd('\r', '\n') + "\r\n";
    }
}
