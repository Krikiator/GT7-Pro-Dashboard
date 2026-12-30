// Setup of the GT7 Pro Dashboard: asks for language and units and copies the files into the SimHub folder.
// The files are inside the exe as "payload.zip" (folders common, de, en). Nothing is downloaded and nothing is sent.
// Without a window: Setup.exe /silent /lang:en|de /units:metric|imperial [/dir:"C:\...\SimHub"]   exit code 0 = done
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("GT7 Pro Dashboard Setup")]
[assembly: AssemblyProduct("GT7 Pro Dashboard")]
[assembly: AssemblyVersion("1.0.1.0")]

static class Installer
{
    public static string FindSimHub()
    {
        return new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetEnvironmentVariable("ProgramW6432") ?? "" }
            .Where(d => d != "").Select(d => Path.Combine(d, "SimHub")).FirstOrDefault(IsSimHub) ?? "";
    }

    public static bool IsSimHub(string dir) { try { return File.Exists(Path.Combine(dir, "SimHubWPF.exe")); } catch { return false; } }
    public static bool Running(string dir)
    {
        string exe = Path.GetFullPath(Path.Combine(dir, "SimHubWPF.exe"));
        return Process.GetProcessesByName("SimHubWPF").Any(p => { try { return string.Equals(p.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase); } catch { return true; } });
    }

    public static bool CanWrite(string dir)
    {
        string probe = Path.Combine(dir, "gt7pro_write_test.tmp");
        try { File.WriteAllText(probe, "x"); File.Delete(probe); return true; } catch { return false; }
    }

    /// <summary>Copies everything, an earlier version is backed up first. Returns the backup folder or null.</summary>
    public static string Install(string simHub, string language, string units)
    {
        string backup = Backup(simHub), root = Path.GetFullPath(simHub).TrimEnd('\\') + "\\";
        using (var zip = new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"), ZipArchiveMode.Read))
            foreach (var entry in zip.Entries)
            {
                string name = entry.FullName.Replace('\\', '/');
                int cut = name.IndexOf('/');
                if (cut < 0 || name.EndsWith("/")) continue;
                string part = name.Substring(0, cut);
                if (part != "common" && part != language) continue;
                string target = Path.GetFullPath(root + name.Substring(cut + 1).Replace('/', '\\'));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                if (File.Exists(target) && IsOwn(Path.GetFileName(target))) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (var from = entry.Open()) using (var to = File.Create(target)) from.CopyTo(to);
            }
        File.WriteAllText(root + "PluginsData\\GT7_ProDashboard\\Settings.json",
            "{\r\n  \"Language\": \"" + language + "\",\r\n  \"Units\": \"" + units + "\"\r\n}\r\n", new UTF8Encoding(false));
        return backup;
    }

    /// <summary>Files the user may have changed stay as they are.</summary>
    static bool IsOwn(string file) { return file == "Idle.jpg" || file == "CarNames.csv" || file == "CarClasses.csv"; }

    static string Backup(string simHub)
    {
        var parts = new[] { "GT7_ProDashboard.dll", "DashTemplates\\GT7 Pro Dashboard", "PluginsData\\GT7_ProDashboard" };
        if (!parts.Any(p => File.Exists(Path.Combine(simHub, p)) || Directory.Exists(Path.Combine(simHub, p)))) return null;
        string backup = Path.Combine(simHub, "_GT7_Pro_Dashboard_Backup_" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        foreach (var p in parts)
        {
            string from = Path.Combine(simHub, p), to = Path.Combine(backup, p);
            if (File.Exists(from)) { Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(from, to); }
            else if (Directory.Exists(from)) CopyFolder(from, to);
        }
        return backup;
    }

    static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from))
            if (Path.GetFileName(d) != "Maps") CopyFolder(d, Path.Combine(to, Path.GetFileName(d)));       // maps are drawn again by themselves
    }
}

class SetupForm : Form
{
    static readonly Color Back = Color.FromArgb(10, 13, 16), Tile = Color.FromArgb(21, 26, 31), White = Color.FromArgb(242, 245, 247), Grey = Color.FromArgb(163, 175, 184), Green = Color.FromArgb(53, 201, 138);
    readonly RadioButton english, german, metric, imperial;
    readonly Label langTitle, unitTitle, folderTitle, status, intro;
    readonly TextBox folder; readonly Button browse, install, close;
    static readonly float Zoom = Dpi() / 96f;
    static float Dpi() { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX; }
    static int S(int v) { return (int)Math.Round(v * Zoom); }
    bool done;

    public SetupForm(string language, string units, string dir)
    {
        Text = "GT7 Pro Dashboard 1.0.1"; Font = new Font("Segoe UI", 10f); BackColor = Back; ForeColor = White;
        AutoScaleMode = AutoScaleMode.None;      // positions are scaled by S, fonts by Windows
        ClientSize = new Size(S(560), S(470)); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        Add(this, new Label { Text = "PRO DASHBOARD FOR GT7", Font = new Font("Segoe UI", 18f, FontStyle.Bold | FontStyle.Italic) }, 24, 18, 512, 38);
        intro = Add(this, new Label { ForeColor = Grey }, 26, 58, 510, 24);

        var a = Group(24, 94); langTitle = Add(a, new Label { ForeColor = Grey }, 16, 10, 220, 24);
        english = Add(a, new RadioButton { Text = "English", Checked = language != "de" }, 18, 38, 220, 28);
        german = Add(a, new RadioButton { Text = "Deutsch", Checked = language == "de" }, 18, 68, 220, 28);
        var b = Group(286, 94); unitTitle = Add(b, new Label { ForeColor = Grey }, 16, 10, 220, 24);
        metric = Add(b, new RadioButton { Checked = units != "imperial" }, 18, 38, 226, 28);
        imperial = Add(b, new RadioButton { Checked = units == "imperial" }, 18, 68, 226, 28);

        folderTitle = Add(this, new Label { ForeColor = Grey }, 26, 220, 510, 24);
        folder = Add(this, new TextBox { Text = dir, BackColor = Tile, ForeColor = White, BorderStyle = BorderStyle.FixedSingle }, 26, 246, 396, 28);
        browse = Button(434, 244, 102, 30, Tile, White);
        status = Add(this, new Label { ForeColor = White }, 26, 290, 510, 110);
        install = Button(286, 414, 122, 38, Green, Color.Black); close = Button(416, 414, 120, 38, Tile, White);
        AcceptButton = install; CancelButton = close;

        german.CheckedChanged += (s, e) => Texts();
        browse.Click += (s, e) => { using (var d = new FolderBrowserDialog { SelectedPath = folder.Text }) if (d.ShowDialog(this) == DialogResult.OK) folder.Text = d.SelectedPath; };
        install.Click += (s, e) => Run();
        close.Click += (s, e) => Close();
        Texts();
    }

    static T Add<T>(Control parent, T c, int x, int y, int w, int h) where T : Control { c.SetBounds(S(x), S(y), S(w), S(h)); parent.Controls.Add(c); return c; }
    Panel Group(int x, int y) { return Add(this, new Panel { BackColor = Tile }, x, y, 250, 110); }
    Button Button(int x, int y, int w, int h, Color back, Color fore)
    {
        var b = Add(this, new Button { BackColor = back, ForeColor = fore, FlatStyle = FlatStyle.Flat }, x, y, w, h);
        b.FlatAppearance.BorderSize = 0; return b;
    }

    string L(string de, string en) { return german.Checked ? de : en; }

    void Texts()
    {
        intro.Text = L("Installiert das Dashboard und sein Plugin in SimHub.", "Installs the dashboard and its plugin into SimHub.");
        langTitle.Text = L("Sprache", "Language"); unitTitle.Text = L("Einheiten", "Units");
        metric.Text = L("Metrisch (km/h, °C, bar)", "Metric (km/h, °C, bar)"); imperial.Text = L("Imperial (mph, °F, psi)", "Imperial (mph, °F, psi)");
        folderTitle.Text = L("SimHub-Ordner", "SimHub folder"); browse.Text = L("Suchen ...", "Browse ...");
        install.Text = L("Installieren", "Install"); close.Text = L("Schließen", "Close");
        if (!done) Say(L("Bitte SimHub vorher beenden, auch das Symbol neben der Uhr. Eine frühere Version wird gesichert, gespeicherte Bestzeiten bleiben erhalten.",
            "Please close SimHub first, including its icon next to the clock. An earlier version is backed up and saved best laps are kept."), Grey);
    }

    void Say(string text, Color color) { status.Text = text; status.ForeColor = color; }

    public void Run()
    {
        string dir = folder.Text.Trim().Trim('"');
        var warn = Color.FromArgb(255, 194, 77);
        if (!Installer.IsSimHub(dir)) { Say(L("In diesem Ordner liegt kein SimHub (SimHubWPF.exe fehlt). Bitte den SimHub-Ordner auswählen.", "SimHub is not in this folder (SimHubWPF.exe is missing). Please choose the SimHub folder."), warn); return; }
        if (Installer.Running(dir)) { Say(L("SimHub läuft noch. Bitte beenden, auch das Symbol neben der Uhr, und dann erneut auf Installieren klicken.", "SimHub is still running. Please close it, including its icon next to the clock, then click Install again."), warn); return; }
        string lang = german.Checked ? "de" : "en", units = imperial.Checked ? "imperial" : "metric";
        try
        {
            if (!Installer.CanWrite(dir))
            {
                // Same window again with administrator rights
                if (Program.Elevated) throw new IOException(L("Der Ordner ist schreibgeschützt.", "The folder is write protected."));
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, "/elevated /go /lang:" + lang + " /units:" + units + " \"/dir:" + dir.TrimEnd('\\') + "\"") { Verb = "runas", UseShellExecute = true });
                Close(); return;
            }
            Cursor = Cursors.WaitCursor;
            string backup = Installer.Install(dir, lang, units);
            done = true; install.Enabled = false; install.BackColor = Tile;
            Say(L("Fertig. Jetzt SimHub starten und das Plugin \"GT7 Pro Dashboard\" aktivieren, wenn SimHub danach fragt. Danach das Dashboard \"GT7 Pro Dashboard\" öffnen.",
                "Done. Now start SimHub and enable the plugin \"GT7 Pro Dashboard\" when SimHub asks. Then open the dashboard \"GT7 Pro Dashboard\".")
                + (backup == null ? "" : "\r\n" + L("Sicherung: ", "Backup: ") + Path.GetFileName(backup)), Green);
        }
        catch (System.ComponentModel.Win32Exception) { Say(L("Ohne Administratorrechte kann in diesen Ordner nichts kopiert werden.", "Nothing can be copied into this folder without administrator rights."), warn); }
        catch (Exception ex) { Say(L("Fehler: ", "Error: ") + ex.Message, warn); }
        finally { Cursor = Cursors.Default; }
    }
}

static class Program
{
    public static bool Elevated;

    [STAThread]
    static int Main(string[] args)
    {
        Func<string, string> value = key => args.Where(a => a.StartsWith("/" + key + ":", StringComparison.OrdinalIgnoreCase)).Select(a => a.Substring(key.Length + 2).Trim('"')).LastOrDefault();
        Func<string, bool> has = key => args.Contains("/" + key, StringComparer.OrdinalIgnoreCase);
        bool metric = true; try { metric = RegionInfo.CurrentRegion.IsMetric; } catch { }
        string lang = value("lang") ?? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? "de" : "en");
        string units = value("units") ?? (metric ? "metric" : "imperial"), dir = value("dir") ?? Installer.FindSimHub();
        if (lang != "de" && lang != "en" || units != "metric" && units != "imperial") return 2;
        Elevated = has("elevated");
        if (has("silent"))
        {
            if (!Installer.IsSimHub(dir)) return 3;
            if (Installer.Running(dir)) return 4;
            try { Installer.Install(dir, lang, units); return 0; } catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        var form = new SetupForm(lang, units, dir);
        if (has("go")) form.Shown += (s, e) => form.Run();
        Application.Run(form);
        return 0;
    }
}
