namespace SPWrite;

/// <summary>
/// A starting look for each style, keyed by the command that uses it (not the style
/// name, which the user may rename). Exports carry these so a file opened without a
/// template still reads sensibly. When the text is placed into a template that already
/// has a style of the same name, InDesign and Word use the template's version.
/// </summary>
public sealed class StyleLook
{
    public double Size = 11;
    public bool Bold, Italic, Mono;
    public double SpaceBefore, SpaceAfter = 6;
    public double LeftIndent, RightIndent, FirstIndent;
    public bool KeepWithNext;
    public string Align = "Left";       // Left, Center
    public string List = "";            // "", "Bullet", "Number"
    public bool RestartNumbering;       // the first item of a numbered list

    public static StyleLook For(string command) => command.ToUpperInvariant() switch
    {
        ".CH" => new() { Size = 28, Bold = true, SpaceAfter = 24, KeepWithNext = true },
        ".CN" => new() { Size = 14, SpaceBefore = 36, SpaceAfter = 6, KeepWithNext = true },
        ".H1" => new() { Size = 18, Bold = true, SpaceBefore = 18, SpaceAfter = 6, KeepWithNext = true },
        ".H2" => new() { Size = 14, Bold = true, SpaceBefore = 12, SpaceAfter = 4, KeepWithNext = true },
        ".H3" => new() { Size = 12, Bold = true, Italic = true, SpaceBefore = 10, SpaceAfter = 3, KeepWithNext = true },
        ".H4" => new() { Size = 11, Bold = true, SpaceBefore = 8, SpaceAfter = 2, KeepWithNext = true },
        ".FH" => new() { Size = 10, Bold = true, SpaceBefore = 12, SpaceAfter = 4, KeepWithNext = true },
        ".P1" => new() { },
        ".BQ" => new() { LeftIndent = 24, RightIndent = 24, Italic = true },
        ".BL" => new() { LeftIndent = 18, FirstIndent = -12, SpaceAfter = 3, List = "Bullet" },
        ".NL" => new() { LeftIndent = 18, FirstIndent = -18, SpaceAfter = 3, List = "Number" },
        ".NL1" => new() { LeftIndent = 18, FirstIndent = -18, SpaceAfter = 3, List = "Number", RestartNumbering = true },
        ".NOTE" or ".TIP" or ".WARN" => new() { LeftIndent = 18, RightIndent = 18, Size = 10 },
        ".CAP" => new() { Size = 9, Italic = true, SpaceAfter = 12 },
        ".CODE" => new() { Size = 9, Mono = true, SpaceAfter = 0, LeftIndent = 12 },
        ".BOX" => new() { Size = 10, LeftIndent = 12, RightIndent = 12 },
        ".TABLE" => new() { Size = 10, SpaceAfter = 2 },
        "@tablehead" => new() { Size = 10, Bold = true, SpaceAfter = 2 },
        ".FIG" => new() { Align = "Center", SpaceBefore = 12 },
        "@footnote" => new() { Size = 9, SpaceAfter = 0 },
        _ => new() { },
    };

    /// <summary>Character style looks, keyed by role. Rgb is "r g b" 0-255 or null.</summary>
    public static (bool Bold, bool Italic, bool Mono, int[]? Rgb) CharLook(string style, Settings s)
    {
        if (style == s.StyleOf("@bolditalic", "bold italic")) return (true, true, false, null);
        if (style == s.StyleOf("@bold", "bold")) return (true, false, false, null);
        if (style == s.StyleOf("@italic", "italic")) return (false, true, false, null);
        if (style == s.StyleOf("@code", "inline code")) return (false, false, true, null);
        var n = style.ToLowerInvariant();
        if (n.Contains("red")) return (false, false, false, new[] { 192, 0, 0 });
        if (n.Contains("blue")) return (false, false, false, new[] { 0, 80, 192 });
        if (n.Contains("green")) return (false, false, false, new[] { 27, 127, 27 });
        return (false, false, false, null);
    }

    public static string Hex(int[] rgb) => $"{rgb[0]:X2}{rgb[1]:X2}{rgb[2]:X2}";

    public const string MonoFont = "Courier New";
}
