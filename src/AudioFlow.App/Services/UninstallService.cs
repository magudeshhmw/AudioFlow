using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace AudioFlow.App.Services;

/// <summary>
/// Per-user uninstaller (invoked as "AudioFlow.exe --uninstall" from Apps &amp; features).
/// Removes exactly what the installer created: install folder, Start-menu/desktop shortcuts,
/// the Apps &amp; features entry and the optional Run value. Optionally removes settings and logs.
/// </summary>
public static class UninstallService
{
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AudioFlow";

    public static void Run()
    {
        var ok = MessageBox.Show("Remove AudioFlow from this computer?\n\nYour Windows sound settings are not affected.",
            "Uninstall AudioFlow", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (ok != MessageBoxResult.OK) return;
        bool removeData = MessageBox.Show("Also delete your AudioFlow settings and logs?", "Uninstall AudioFlow",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

        // Stop other running instances (they hold the files open).
        foreach (var p in Process.GetProcessesByName("AudioFlow").Where(p => p.Id != Environment.ProcessId))
        {
            try { p.Kill(); p.WaitForExit(3000); } catch { }
        }

        string installDir = AppContext.BaseDirectory.TrimEnd('\\');
        TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "AudioFlow.lnk"));
        TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "AudioFlow.lnk"));
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            run?.DeleteValue("AudioFlow", false);
        }
        catch { }

        if (removeData)
        {
            TryDeleteDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioFlow"));
            TryDeleteDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioFlow"));
        }

        // The running exe can't delete its own folder: hand that to cmd after we exit.
        // Safety: only delete a folder that looks like ours.
        if (File.Exists(Path.Combine(installDir, "AudioFlow.exe")) && installDir.EndsWith("AudioFlow", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"{installDir}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Path.GetTempPath(),
            });
        }
        MessageBox.Show("AudioFlow has been removed.", "Uninstall AudioFlow", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    private static void TryDeleteDir(string path) { try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { } }
}
