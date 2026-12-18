using AudioFlow.Core.Settings;

namespace AudioFlow.Tests;

[TestClass]
public sealed class StarredSettingsTests
{
    [TestMethod]
    public void DevicesSavedBeforeStars_LoadAsStarred_NewOnesKeepTheirChoice()
    {
        string dir = Path.Combine(Path.GetTempPath(), "af-star-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "settings.json");
        try
        {
            // An older settings file: outputs have no "starred" or "kind".
            File.WriteAllText(path, """{"outputs":[{"id":"a","name":"Old speaker","volume":0.5}]}""");
            var s = SettingsStore.Load(path);
            Assert.IsTrue(s.Outputs[0].Starred, "devices the user added before stars existed must not vanish");
            Assert.IsNull(s.Outputs[0].Kind);

            s.Outputs.Add(new OutputSetting { Id = "b", Name = "New one", Starred = false, Kind = "Bluetooth" });
            SettingsStore.Save(s, path);
            var again = SettingsStore.Load(path);
            Assert.IsTrue(again.Outputs[0].Starred);
            Assert.IsFalse(again.Outputs[1].Starred);
            Assert.AreEqual("Bluetooth", again.Outputs[1].Kind);
        }
        finally { Directory.Delete(dir, true); }
    }
}
