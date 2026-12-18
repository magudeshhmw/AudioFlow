using Microsoft.Win32;
using AudioFlow.Core.Diagnostics;

namespace AudioFlow.App.Services;

/// <summary>"Start with Windows" via the per-user Run key (no admin rights, documented, removable).</summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AudioFlow";

    public static bool IsEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(ValueName) is string;
    }

    public static void Set(bool enabled)
    {
        Log.Info($"Start with Windows set to {enabled} (from: {new System.Diagnostics.StackTrace(1, false).GetFrame(0)?.GetMethod()?.Name})");
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Unknown executable path");
                k.SetValue(ValueName, $"\"{exe}\" --startup");
            }
            else k.DeleteValue(ValueName, false);
        }
        catch (Exception ex) { Log.Warn("Could not update start-with-Windows: " + ex.Message); }
    }
}
