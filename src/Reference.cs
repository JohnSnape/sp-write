using System.Text;

namespace SPWrite;

/// <summary>
/// Writes the command reference as an SP-Write manuscript, built from the live command
/// settings, so the printed reference always matches the style names in use.
///   SP-Write.exe --reference out.spw   then export it like any manuscript.
/// </summary>
public static class Reference
{
    /// <summary>Escapes text so it prints literally outside `code`.</summary>
    static string E(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s)
        {
            if ("\\*`[]|{}".IndexOf(ch) >= 0) sb.Append('\\');
            sb.Append(ch);
        }
        return sb.ToString();
    }

    static string Key(CommandDef c) => c.Hotkey.Length == 0 ? "" : E(c.Hotkey);

    public static string Build(Settings s)
    {
        var o = new StringBuilder();
        void L(string line = "") => o.Append(line).Append("\r\n");
        string Style(string name, string fallback) => s.StyleOf(name, fallback);

        L(".H1 SP-Write Command Reference");
        L($".P1 SP-Write manuscripts are plain text. You type; the commands at the start of each line say which paragraph style the line becomes in InDesign or Word. Style names below are the ones in your command settings; change them with Tools > Edit Commands and Style Names, then rebuild this reference with {E("SP-Write --reference")}.");

        L(".H2 How a manuscript works");
        L(".BL Every line is one paragraph. Let long lines wrap on screen; press Enter only to end a paragraph.");
        L($".BL A line with no command is a **{E(s.BodyStyle)}** paragraph.");
        L(".BL A command starts at the very beginning of the line, followed by a space and the text: `.H1 Opening a File`");
        L(".BL A paragraph command alone on its line styles the next line instead.");
        L(".BL Blank lines are ignored, so use them freely to space out your work. Edit > Remove Blank Lines takes them out of the selected lines, or of the whole manuscript when nothing is selected; blank lines inside a `.CODE` listing stay.");
        L(".BL The left margin shows each paragraph's line number and the style it will get. A red dot marks a problem: F8 jumps to the next one and the status bar says what is wrong.");
        L(".BL The Insert menu lists every command with its key. With text selected, a paragraph key applies to every selected line, and a text-style key wraps the selection.");

        L(".H2 Paragraph commands");
        L(".TABLE");
        L("Command | Style | Key | Use");
        foreach (var c in s.Commands.Where(c => c.Kind == CmdKind.Para))
            L($"`{c.Name}` | {E(c.Style)} | {Key(c)} | {E(c.Description)}");
        L(".END");

        L(".H2 Blocks");
        L(".P1 A block starts with its command on a line of its own and runs to a line holding only `.END`.");
        L(".TABLE");
        L("Command | Style | Key | Use");
        foreach (var c in s.Commands.Where(c => c.Kind is CmdKind.Code or CmdKind.Table or CmdKind.Block))
            L($"`{c.Name}` | {E(c.Style)} | {Key(c)} | {E(c.Description)}");
        var end = s.Find(".END");
        if (end != null) L($"`.END` |  | {Key(end)} | {E(end.Description)}");
        L(".END");
        L($".P1 Inside `.CODE` every line is kept exactly as typed, blank lines and tabs included. Only **bold** works there, to mark what the reader types: `**LDA #$00**`.");
        L($".P1 A table row is its cells separated by {E("|")}. The first row is the header (style **{E(Style("@tablehead", "table header"))}**); write `.TABLE nohead` for a table without one. Text styles work inside cells.");
        L(".CODE");
        L(".TABLE");
        L("Command | Meaning");
        L(".H1     | Main heading");
        L(".CODE   | Program listing");
        L("\\.END");
        L(".END");
        L(".P1 To show a line reading `.END` inside a listing, type it as `\\.END` so it does not close the block.");

        L(".H2 Layout");
        L(".TABLE");
        L("Command | Key | Use");
        foreach (var c in s.Commands.Where(c => c.Kind == CmdKind.Special && c.Name != ".END"))
            L($"`{c.Name}` | {Key(c)} | {E(c.Description)}");
        L(".END");
        L($".P1 `.FIG diskmap.png Figure 3-1: The disk map` makes a **{E(Style(".FIG", "figure header"))}** paragraph from the text and, after it, a placeholder line naming the picture, ready for you to place the image in InDesign.");

        L(".H2 Stylesheets");
        L(".P1 A stylesheet is a command file kept with a project, so each kind of book can have its own commands and style names. Make the manuscript's first line `.STYLESHEET CA.ss` (`.STYLESET` works too) and the editor, the Insert menu and every export use that file's commands instead of your own settings. Blank lines and `.#` comments may come before it.");
        L($".P1 SP-Write looks for the file beside the manuscript first, then in the shared Stylesheets folder ({E(@"%APPDATA%\SP-Write\Stylesheets")}, or a Stylesheets folder beside SP-Write.exe for a portable copy). A name without an extension also finds the .ss file, so `.STYLESHEET CA` works. The file uses the same lines as the command settings, and it only has to list the commands it adds or renames; the standard commands are always there.");
        L(".P1 With a stylesheet in use, Tools > Edit Commands and Style Names opens the stylesheet instead of your settings. Insert > .STYLESHEET picks a file and writes the first line for you.");

        L(".H2 Text styles");
        L(".TABLE");
        L("Type | You get | Style | Key");
        foreach (var c in s.Commands.Where(c => c.Kind is CmdKind.Role or CmdKind.Char))
        {
            string? type = null, show = null;
            switch (c.Name)
            {
                case "@bold": type = "**bold**"; show = "**bold**"; break;
                case "@italic": type = "*italic*"; show = "*italic*"; break;
                case "@bolditalic": type = "***bold italic***"; show = "***bold italic***"; break;
                case "@code": type = "`code`"; show = "`code`"; break;
                case "@footnote": type = "[^Footnote text.]"; show = "a numbered footnote"; break;
                case "@index": type = "[#Topic; subtopic]"; show = "an index entry (no visible text)"; break;
                case "@anchor": type = "{anchor:PEN 230.010}"; show = "a link destination (no visible text)"; break;
                case "@link": type = "{link:230.020|PEN 230.020}"; show = "230.020 as a link"; break;
            }
            if (c.Kind == CmdKind.Char)
            {
                var n = c.Name.TrimStart('@');
                type = $"{{{n}:text}}"; show = $"{{{n}:text}}";
            }
            if (type == null) continue;
            var style = c.Style.Length == 0 ? "" : E(c.Style);
            L($"{CodeSpan(type)} | {show} | {style} | {Key(c)}");
        }
        L(".END");
        L(".P1 A marker only counts when it touches a word: `2 * 3 * 4` stays as typed. Inside {red:a colored style} the colored style wins over bold and italic, because InDesign gives each run of text one character style.");
        L(".P1 Add your own character styles to the settings file as `@name | char | style name | key | description`; they are written `{name:text}`.");

        L(".H2 Links");
        L($".P1 `{{anchor:NAME}}` marks a place a link can jump to; it prints nothing. `{{link:text|NAME}}` prints the text as a link to the anchor NAME. Anchor names are whatever you choose, spaces and dots included, and each one may be used only once in a manuscript:");
        L(".CODE");
        L(".SEC {anchor:PEN 230.010}{secno:§ 230.010.} As provided in Section {link:230.020|PEN 230.020} and in");
        L("Section {link:1930.010|HSC 1930.010} of the Health and Safety Code ...");
        L(".END");
        L(".P1 The display text may hold text styles and the usual escapes; the target is everything after the last bar. A link's target can be an anchor in the same manuscript or in any other .spw file in the same folder, so a set of books can cite one another. A link whose target is found nowhere gets a red dot, and is exported as plain text.");
        L(".P1 **InDesign.** Each anchor becomes a hyperlink text destination with the anchor's name, and each link a hyperlink to it. A link into another manuscript becomes a hyperlink to a web address, built from the `@linkurl` setting:");
        L(".CODE");
        L(s.LinkUrlPattern);
        L(".END");
        L(".P1 In the address, {name} is the whole anchor name, {code} the part before its first space, {section} the part after it, {chapter} the section up to its first dot, {code-slug} the target manuscript's file name in lower case with dashes (Health and Safety Code.spw gives health-and-safety-code), {file} that file name, and {bookmark} the Word bookmark name. Once several stories are placed into one InDesign document, the InDesign script link-anchors.jsx, which comes beside SP-Write.exe, re-points those links at the text destinations by name.".Replace("{", "\\{").Replace("}", "\\}"));
        L(".P1 **Word.** Anchors become bookmarks; Word names allow no spaces or dots, so `PEN 230.010` becomes `PEN_230_010`. A link into another manuscript goes to that manuscript's Word file beside this one (`Health and Safety Code.docx` at bookmark `HSC_1930_010`), or to the `@linkurl` address when the `@linkdocx` setting is `url`.");
        L(".P1 Both settings are `option` lines in the command settings or a stylesheet, such as `@linkdocx | option | url`.");

        L(".H2 Typing the marker characters themselves");
        L(".TABLE");
        L("Type | To get");
        foreach (var ch in "*`[]|{}\\")
            L($"{CodeSpan("\\" + ch)} | {E(ch.ToString())}");
        L("`\\.` at the start of a line | a paragraph that begins with a dot");
        L(".END");

        L(".H2 Into InDesign");
        L(".NL Save the manuscript, then press **Ctrl+E**. SP-Write writes an .icml story file beside it with the same name.");
        L(".NL Open your InDesign template and choose **File > Place**, pick the .icml file, then hold **Shift** and click in the first text frame. The whole story flows in and InDesign adds the pages it needs.");
        L(".NL Styles are matched by name. Your template's styles win; any style the template lacks is added with SP-Write's plain defaults so you can spot and define it.");
        L(".NL Later edits: change the manuscript, press Ctrl+E again, and update the story in InDesign's Links panel. Text changes belong in SP-Write, because updating the link replaces the placed text.");
        L(".P1 File > Export As also writes an .idml document (pages and threaded frames already set up, for when you have no template) and a Word .docx (real footnotes, lists, tables and index fields).");

        L(".H2 Keys");
        L(".TABLE nohead");
        L("Ctrl+E | Export to InDesign (ICML) beside the manuscript");
        L("F7 | Check the document for problems");
        L("F8 | Go to the next problem");
        L("Ctrl+F, F3 | Find and replace, find next");
        L("Ctrl+G | Go to a line number");
        L("Ctrl+N, Ctrl+O, Ctrl+S | New, open, save");
        L("F1 | This reference");
        L(".END");
        L(".P1 Manuscripts save as plain UTF-8 text with the .spw extension. Tools > Open .spw Files with SP-Write makes a double-click open them here; Notepad can still read them.");
        return o.ToString();
    }

    /// <summary>`text` shown literally, even when text holds backticks or stars.</summary>
    static string CodeSpan(string text) =>
        text.Contains('`') ? E(text) : "`" + text + "`";
}
