namespace SPWrite;

public enum ExportFormat { Icml, Idml, Docx }

public static class Exporter
{
    public static ExportFormat FromExtension(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".idml" => ExportFormat.Idml,
            ".docx" => ExportFormat.Docx,
            _ => ExportFormat.Icml,
        };

    public static string Extension(ExportFormat f) => f switch
    {
        ExportFormat.Idml => ".idml",
        ExportFormat.Docx => ".docx",
        _ => ".icml",
    };

    /// <summary>Parses and writes. Returns the parse result so callers can show problems.</summary>
    public static ParseResult Export(string text, Settings s, string outPath, ExportFormat? format = null)
    {
        var res = new Parser(s).Parse(text);
        var fmt = format ?? FromExtension(outPath);
        var tmp = outPath + ".tmp";
        switch (fmt)
        {
            case ExportFormat.Icml: new InDesignWriter(res.Doc, s).WriteIcml(tmp); break;
            case ExportFormat.Idml: new InDesignWriter(res.Doc, s).WriteIdml(tmp); break;
            case ExportFormat.Docx: new DocxWriter(res.Doc, s).Write(tmp); break;
        }
        // Replace only once the new file is complete, so a failed export never
        // destroys the previous one (InDesign may still be linked to it).
        File.Move(tmp, outPath, overwrite: true);
        return res;
    }
}
