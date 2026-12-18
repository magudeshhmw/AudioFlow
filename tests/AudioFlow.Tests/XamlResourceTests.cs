using System.Text.RegularExpressions;

namespace AudioFlow.Tests;

/// <summary>A duplicate x:Key in a resource file compiles fine but crashes the app at startup.</summary>
[TestClass]
public sealed class XamlResourceTests
{
    private static string AppDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "AudioFlow.slnx"))) d = d.Parent;
        Assert.IsNotNull(d, "repository root not found");
        return Path.Combine(d.FullName, "src", "AudioFlow.App");
    }

    [TestMethod]
    public void ResourceFiles_HaveNoDuplicateKeys()
    {
        var files = Directory.GetFiles(Path.Combine(AppDir(), "Themes"), "*.xaml").Append(Path.Combine(AppDir(), "App.xaml"));
        foreach (var f in files)
        {
            var dupes = Regex.Matches(File.ReadAllText(f), "x:Key=\"([^\"]+)\"").Select(m => m.Groups[1].Value)
                .GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.AreEqual(0, dupes.Count, $"{Path.GetFileName(f)} defines these keys twice: {string.Join(", ", dupes)}");
        }
    }
}
