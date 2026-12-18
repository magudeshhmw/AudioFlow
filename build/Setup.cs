// AudioFlow per-user setup. Compiled by build-installer.ps1 with the C# compiler that ships with
// Windows (.NET Framework 4.8), so the setup itself has no dependencies.
// The app (self-contained) is embedded as the resource "AudioFlow.zip".
// Installs to %LOCALAPPDATA%\Programs\AudioFlow — no administrator rights, no drivers.
// Flags: /S = silent (no prompts, don't launch).
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("AudioFlow Setup")]
[assembly: AssemblyProduct("AudioFlow")]

static class Setup
{
    const string Title = "AudioFlow Setup";

    [STAThread]
    static int Main(string[] args)
    {
        bool silent = args.Any(a => a.Equals("/S", StringComparison.OrdinalIgnoreCase));
        string version = typeof(Setup).Assembly.GetName().Version.ToString(3);
        Application.EnableVisualStyles();

        if (!silent && MessageBox.Show(
                "Install AudioFlow " + version + " for your Windows account?\n\n" +
                "• No administrator rights or drivers needed\n" +
                "• Your Windows sound settings are not changed\n" +
                "• Remove it any time from Settings › Apps",
                Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
            return 1;

        string dest = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "AudioFlow");
        string exe = Path.Combine(dest, "AudioFlow.exe");
        try
        {
            // Upgrade in place: close a running copy first.
            foreach (var p in Process.GetProcessesByName("AudioFlow"))
            {
                try { p.Kill(); p.WaitForExit(5000); } catch { }
            }
            if (Directory.Exists(dest)) Directory.Delete(dest, true);
            Directory.CreateDirectory(dest);

            using (var res = typeof(Setup).Assembly.GetManifestResourceStream("AudioFlow.zip"))
            using (var zip = new ZipArchive(res, ZipArchiveMode.Read))
            {
                foreach (var entry in zip.Entries)
                {
                    string target = Path.GetFullPath(Path.Combine(dest, entry.FullName));
                    if (!target.StartsWith(dest, StringComparison.OrdinalIgnoreCase)) continue; // no path escape
                    if (entry.FullName.EndsWith("/")) { Directory.CreateDirectory(target); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                }
            }
            if (!File.Exists(exe)) throw new Exception("AudioFlow.exe is missing from the package.");

            CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "AudioFlow.lnk"), exe, dest);

            long bytes = new DirectoryInfo(dest).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\AudioFlow"))
            {
                key.SetValue("DisplayName", "AudioFlow");
                key.SetValue("DisplayVersion", version);
                key.SetValue("Publisher", "AudioFlow");
                key.SetValue("DisplayIcon", exe + ",0");
                key.SetValue("InstallLocation", dest);
                key.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                key.SetValue("EstimatedSize", (int)(bytes / 1024), RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }

            if (!silent) Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dest, UseShellExecute = true });
            return 0;
        }
        catch (Exception ex)
        {
            if (!silent) MessageBox.Show("AudioFlow could not be installed:\n\n" + ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }
    }

    static void CreateShortcut(string lnkPath, string target, string workDir)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(shellType);
        object lnk = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
        var t = lnk.GetType();
        t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
        t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { workDir });
        t.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { target + ",0" });
        t.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "Play your sound on several speakers and headphones at once" });
        t.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
    }
}
