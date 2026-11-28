using System.Runtime.InteropServices;
using System.Text;

namespace SPWrite;

static class Program
{
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

    /// <summary>
    ///   SP-Write.exe                         open the editor
    ///   SP-Write.exe file.spw                open a file (this is what a double-click does)
    ///   SP-Write.exe --export in.spw out.icml|out.idml|out.docx
    ///   SP-Write.exe --import old.txt new.spw
    ///   SP-Write.exe --register | --unregister    .spw file association for this user
    /// </summary>
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].StartsWith("--"))
        {
            AttachConsole(-1);
            try { return Cli(args); }
            catch (Exception ex) { Console.Error.WriteLine("SP-Write: " + ex.Message); return 2; }
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args.Length > 0 ? args[0] : null));
        return 0;
    }

    static int Cli(string[] args)
    {
        var s = Settings.Load();
        switch (args[0].ToLowerInvariant())
        {
            case "--export" when args.Length == 3:
                var text = File.ReadAllText(args[1]);
                var ds = Settings.ForDocument(text, args[1]);   // honours a .STYLESHEET first line
                foreach (var e in ds.LoadErrors) Console.Error.WriteLine("settings: " + e);
                if (ds.StylesheetPath != null) Console.WriteLine($"stylesheet {ds.StylesheetPath}");
                var res = Exporter.Export(text, ds, args[2], null, args[1]);
                foreach (var (line, msg) in res.Errors) Console.Error.WriteLine($"{args[1]}({line}): {msg}");
                Console.WriteLine($"wrote {args[2]}");
                return res.Errors.Any() ? 1 : 0;

            case "--import" when args.Length == 3:
                File.WriteAllText(args[2], Importer.FromMarkdownStyle(File.ReadAllText(args[1])), new UTF8Encoding(false));
                Console.WriteLine($"wrote {args[2]}");
                return 0;

            case "--defaults" when args.Length == 2:
                File.WriteAllText(args[1], Settings.DefaultText, new UTF8Encoding(false));
                Console.WriteLine($"wrote {args[1]}");
                return 0;

            case "--reference" when args.Length == 2:
                File.WriteAllText(args[1], Reference.Build(s), new UTF8Encoding(false));
                Console.WriteLine($"wrote {args[1]}");
                return 0;

            case "--register":
                FileAssociation.Register();
                Console.WriteLine(".spw files now open with SP-Write");
                return 0;

            case "--unregister":
                FileAssociation.Unregister();
                Console.WriteLine(".spw association removed");
                return 0;

            case "--selftest" when args.Length == 2:
                ApplicationConfiguration.Initialize();
                var st = new MainForm(null)
                {
                    SelfTestPath = args[1],
                    Opacity = 0, ShowInTaskbar = false,   // never visible
                };
                Application.Run(st);
                Console.Write(File.ReadAllText(args[1]));
                return File.ReadAllText(args[1]).Contains("ALL PASSED") ? 0 : 1;

            case "--screenshot" when args.Length >= 2:
                // Opens the editor, saves a picture of its window, and quits.
                // Used to check the gutters without anyone touching the keyboard.
                ApplicationConfiguration.Initialize();
                var f = new MainForm(args.Length > 2 ? args[2] : null) { ScreenshotPath = args[1] };
                Application.Run(f);
                return 0;
        }
        Console.Error.WriteLine("usage: SP-Write [file.spw] | --export in.spw out.(icml|idml|docx) | --import old.txt new.spw | --register | --unregister");
        return 2;
    }
}
