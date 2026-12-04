# SP-Write

A plain-text manuscript editor for books headed to **Adobe InDesign**. You type; short dot commands at the start of a line say which paragraph style it becomes. When you're ready, SP-Write exports an **InCopy story (ICML)** that you place straight into your InDesign template, or an **IDML** document, or a **Word DOCX**.

The idea comes from the old Unix `roff` formatters: write first, format later. You concentrate on the words, and the template does the look.

![SP-Write editor](docs/screenshot.png)

```
.H1 Opening a File
.P1 Before a program can read a file, it has to ask ProDOS to open it. The **OPEN** call takes a *pathname*.[^The reference number is a single byte.]
The buffer must start on a page boundary. Use `JSR MLI` to make the call.
.CODE
         JSR MLI         ;call ProDOS
         DFB $C8         ;OPEN
.END
.TABLE
Command | Meaning
.H1     | Main heading
.CODE   | Program listing
.END
```

## Features

- **One line, one paragraph.** Long lines wrap on screen. The left margin numbers only the start of each paragraph, so you can see where paragraphs begin.
- **Style column.** A second margin shows the style each line will get (`h1`, `body first`, `code`...). Problems such as an unclosed `.CODE` or an unknown command get a red dot; F8 jumps to the next one.
- **Insert menu** with a key for every command (Ctrl+1 to Ctrl+4 headings, Ctrl+B bold, Ctrl+Shift+K code block...). With text selected, a paragraph key restyles every selected line and a text key wraps the selection.
- **Remove Blank Lines** (Edit menu) deletes the blank lines in the selection, or in the whole manuscript when nothing is selected. Blank lines inside a `.CODE` listing stay.
- **Real InDesign structure:** paragraph and character styles, footnotes, tables with header rows, index entries, page breaks, and colored text styles.
- **Your style names.** Commands map to the style names in your template through a plain settings file (Tools > Edit Commands and Style Names). Add your own paragraph commands and character styles there.
- **Plain-text files.** Manuscripts are UTF-8 text with the `.spw` extension. Tools > Open .spw Files with SP-Write makes a double-click open them in SP-Write (current user only, no admin rights needed).
- **Stylesheets per project.** A first line of `.STYLESHEET CA.ss` makes the manuscript use that file's commands and style names, so each kind of book can have its own set. See [Stylesheets](#stylesheets).
- **Links between manuscripts.** `{anchor:PEN 230.010}` marks a destination and `{link:230.020|PEN 230.020}` links to one, in the same manuscript or in any other `.spw` file in the same folder. They export as InDesign hyperlinks and Word bookmarks and hyperlinks; a link whose target can't be found gets a red dot.
- **Imports older manuscripts** written with Markdown-style conventions (```` ``` ```` fences, `**bold**`, `#` headings, `- ` bullets, `|` tables).

The full list of commands is in **[SP-Write Commands.pdf](docs/SP-Write%20Commands.pdf)**, which also opens from Help > Command Reference (F1).

## Into InDesign

1. Save the manuscript and press **Ctrl+E**. SP-Write writes `name.icml` beside it.
2. In your InDesign template choose **File > Place**, pick the `.icml`, then **Shift-click** in the first text frame. The story flows in and InDesign adds the pages it needs.
3. Styles are matched by name; your template's definitions win. Any style the template lacks comes in with plain defaults so you can spot it.
4. After editing the manuscript, press Ctrl+E again and update the story in InDesign's Links panel.

**IDML** (File > Export As) builds a whole document with letter-size pages and threaded frames, for when there's no template. It includes a few spare pages at the end, because InDesign doesn't add pages for overset text when it opens an IDML. They disappear once Smart Text Reflow runs on an edit, or you can delete them.

**DOCX** gives a Word document with the same named styles, real footnotes, numbered and bulleted lists, tables and index (XE) fields.

## Stylesheets

A stylesheet is a command file kept with a project. Make the manuscript's first line `.STYLESHEET CA.ss` (`.STYLESET` works too; blank lines and `.#` comments may come before it), and the editor, the Insert menu and every export use that file's commands instead of your own settings. SP-Write looks for the file beside the manuscript, then in `%APPDATA%\SP-Write\Stylesheets` (or a `Stylesheets` folder beside the exe for a portable copy). The file uses the same lines as the command settings and only has to list what it adds or renames; the standard commands are always there.

**State law books.** Ready-made stylesheets for the statutes of eleven states (CA, FL, IL, IN, LA, MI, NV, NY, PA, SC, TX), a converter that turns the federaldeskbook.com state downloads into `.spw` manuscripts, and sample manuscripts are in **[law-book-tools/sp-write](https://github.com/JohnSnape/law-book-tools/tree/main/sp-write)**.

## Links

```
.SEC {anchor:PEN 230.010}{secno:§ 230.010.} As provided in Section {link:230.020|PEN 230.020}
and in Section {link:1930.010|HSC 1930.010} of the Health and Safety Code ...
```

`{anchor:NAME}` prints nothing; it marks a place a link can jump to. `{link:text|NAME}` prints the text as a link to that anchor (the target is everything after the last `|`). Anchor names may hold spaces and dots, and each may appear only once per manuscript. SP-Write looks for a link's target in the manuscript first, then in the other `.spw` files in its folder.

| | Anchor | Link, same manuscript | Link into another manuscript |
|---|---|---|---|
| **ICML / IDML** | hyperlink text destination named `PEN 230.010` | hyperlink to that destination | hyperlink to a web address from `@linkurl` |
| **DOCX** | bookmark `PEN_230_010` (Word allows no spaces or dots) | `w:hyperlink w:anchor` | `Other Manuscript.docx` at the bookmark, or the `@linkurl` address |

**Why a web address in InDesign.** An ICML file is one story, and a hyperlink in it can only point at a destination written in the same file; there's no way to name a text destination that lives in another story file. So a link into another manuscript gets a URL destination, and its hyperlink is named `TARGET [manuscript n]` (for example `HSC 1930.010 [Penal Code 12]`). After placing several stories into **one** InDesign document, run **`link-anchors.jsx`** (shipped beside SP-Write.exe; put it in InDesign's Scripts panel folder): it embeds the placed `.icml` stories (InDesign locks a linked story's hyperlinks) and re-points every such hyperlink at the text destination of that name. Links whose anchors aren't in the document keep the web address.

The address comes from the `@linkurl` setting (an `option` line in the command settings or a stylesheet). The default is the California recodification site:

```
@linkurl  | option | https://federaldeskbook.com/california-recodified/codes/{code-slug}/ch-{chapter}.html#s-{section}
@linkdocx | option | file
```

`{name}` is the anchor name, `{code}` the part before its first space, `{section}` the rest, `{chapter}` the section up to its first dot, `{code-slug}` the target manuscript's file name in lower case with dashes (`Health and Safety Code.spw` → `health-and-safety-code`), `{file}` that file name and `{bookmark}` the Word bookmark name. Set `@linkdocx` to `url` to make Word use the address too instead of `Other Manuscript.docx#bookmark` (which works when the Word files are exported side by side).

## Download

Get the zip from [Releases](https://github.com/JohnSnape/sp-write/releases), unzip it anywhere and run `SP-Write.exe`. It needs the [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0) (Windows offers to install it the first time if it's missing). Windows 10 or 11, x64.

Command settings are kept in `%APPDATA%\SP-Write\SP-Write.commands.txt`. To make a portable copy, put a `SP-Write.commands.txt` next to the exe and that one is used instead.

## Command line

```
SP-Write file.spw                                   open a file
SP-Write --export in.spw out.icml|out.idml|out.docx export (exit code 1 if the manuscript has problems)
SP-Write --import old.txt new.spw                   convert a Markdown-style manuscript
SP-Write --reference out.spw                        write the command reference as a manuscript
SP-Write --register | --unregister                  .spw file association for this user
```

## Building

Requires the .NET 9 SDK.

```
dotnet build src -c Release
tools\publish.ps1            # dist\SP-Write\ and the release zip; rebuilds the PDF through Word
```

`SP-Write --selftest results.txt` runs the editor invisibly and checks every Insert action, undo, saving and the menu shortcuts. `tests\indesign-check.ps1` and `tests\word-check.ps1` open the exports of `tests\sample.spw` in InDesign and Word through COM and report what they see: styles, footnotes, tables, index topics, hyperlinks and overset text. `tests\links\` holds two manuscripts that link to each other; `tests\indesign-check.ps1 -Join "a.icml;b.icml"` places both into one document and runs `link-anchors.jsx`, and `tests\word-check.ps1` checks that every link's bookmark exists, in the other Word file too.

## License

MIT; see [LICENSE](LICENSE). The editor component is [Scintilla](https://www.scintilla.org/) through [Scintilla.NET](https://github.com/desjarlais/Scintilla.NET); see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
