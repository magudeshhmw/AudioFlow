using System.Windows;
using Microsoft.Win32;

namespace AudioFlow.App.Services;

/// <summary>Switches between the light (default) and dark palettes, and the matching Fluent control theme.</summary>
public static class ThemeService
{
    public static string Current { get; private set; } = "Light";

    public static bool SystemPrefersDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    /// <param name="theme">"Light", "Dark" or "System".</param>
    public static void Apply(string theme)
    {
        Current = theme;
        bool dark = theme == "Dark" || (theme == "System" && SystemPrefersDark());
        var app = Application.Current;
        app.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
        var palette = new ResourceDictionary { Source = new Uri($"pack://application:,,,/AudioFlow;component/Themes/{(dark ? "Dark" : "Light")}.xaml") };
        var dicts = app.Resources.MergedDictionaries;
        var old = dicts.FirstOrDefault(d => d.Source?.OriginalString.Contains("/Themes/Light.xaml") == true || d.Source?.OriginalString.Contains("/Themes/Dark.xaml") == true);
        if (old != null) dicts[dicts.IndexOf(old)] = palette; else dicts.Insert(0, palette);
    }

    public static bool IsDark => Current == "Dark" || (Current == "System" && SystemPrefersDark());
}
