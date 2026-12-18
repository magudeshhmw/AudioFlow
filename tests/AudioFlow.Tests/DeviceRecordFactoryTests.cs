using AudioFlow.Core.Devices;
using AudioFlow.Protocol;
using P = AudioFlow.Protocol;

namespace AudioFlow.Tests;

[TestClass]
public sealed class DeviceRecordFactoryTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.FromUnixTimeMilliseconds(1766050000000);

    private static AudioDeviceInfo Dev(DeviceKind kind, EndpointState state, string id = "{0.0.0.00000000}.{5f4cdd68-ac9f-4c4c-a07e-d898ccefd001}",
        string name = "Noise TWO", FormFactor ff = FormFactor.Headphones) =>
        new() { Id = id, FriendlyName = name, AdapterName = name, Kind = kind, State = state, FormFactor = ff };

    private static void AssertSendable(DeviceRecord r) =>
        ProtocolCodec.Serialize(new Envelope(1, "m-1", 0, r.OwnerId, new Inventory(1, true, [r], [])));

    [TestMethod]
    public void ConnectedBluetooth_ReportsWhatWasRead()
    {
        var r = DeviceRecordFactory.Create(Dev(DeviceKind.Bluetooth, EndpointState.Active), "pc-abc", 30, (0.555f, false), At);
        Assert.AreEqual("pc-abc/{0.0.0.00000000}.{5f4cdd68-ac9f-4c4c-a07e-d898ccefd001}", r.DeviceId);
        Assert.AreEqual(ConnectionStatus.Connected, r.ConnectionStatus);
        Assert.AreEqual(ConnectionType.Bluetooth, r.ConnectionType);
        Assert.AreEqual(30, r.BatteryLevel);
        Assert.AreEqual(56, r.Volume);
        Assert.IsFalse(r.Muted!.Value);
        CollectionAssert.AreEqual(new[] { Capability.VolumeControl, Capability.MuteControl, Capability.BatteryStatus, Capability.ConnectionControl, Capability.AudioOutput, Capability.CrossDeviceRouting },
            r.Capabilities.ToArray());
        Assert.IsFalse(r.Has(Capability.SynchronizedRendering), "not claimed before it is measured");
        Assert.IsNull(r.Manufacturer, "never guessed");
        Assert.AreEqual(1766050000000, r.LastUpdated);
        AssertSendable(r);
    }

    [TestMethod]
    public void DisconnectedDevice_DropsStaleBatteryAndVolume()
    {
        var r = DeviceRecordFactory.Create(Dev(DeviceKind.Bluetooth, EndpointState.Unplugged), "pc-abc", 80, (0.5f, true), At);
        Assert.AreEqual(ConnectionStatus.Disconnected, r.ConnectionStatus);
        Assert.IsNull(r.BatteryLevel);
        Assert.IsNull(r.Volume);
        Assert.IsNull(r.Muted);
        Assert.IsFalse(r.Has(Capability.BatteryStatus));
        Assert.IsFalse(r.Has(Capability.VolumeControl));
        AssertSendable(r);
    }

    [TestMethod]
    public void UnreadableVolume_IsNullNotZero()
    {
        var r = DeviceRecordFactory.Create(Dev(DeviceKind.Usb, EndpointState.Active, name: "USB Speaker", ff: FormFactor.Speakers), "pc-abc", null, null, At);
        Assert.IsNull(r.Volume);
        Assert.IsFalse(r.Has(Capability.VolumeControl));
        Assert.IsFalse(r.Has(Capability.ConnectionControl), "only classic Bluetooth can be asked to connect");
        AssertSendable(r);
    }

    [TestMethod]
    public void DisabledAndHandsFree_AreMarked()
    {
        var off = DeviceRecordFactory.Create(Dev(DeviceKind.BuiltIn, EndpointState.Disabled, name: "Speakers", ff: FormFactor.Speakers), "pc-abc", null, null, At);
        Assert.AreEqual(CompatibilityStatus.Unsupported, off.Compatibility);
        Assert.AreEqual(ConnectionStatus.Unavailable, off.ConnectionStatus);
        Assert.IsFalse(off.Has(Capability.CrossDeviceRouting));
        Assert.IsNotNull(off.CompatibilityNote);
        AssertSendable(off);

        var hfp = DeviceRecordFactory.Create(Dev(DeviceKind.BluetoothHandsFree, EndpointState.Active), "pc-abc", null, (1f, false), At);
        Assert.AreEqual(CompatibilityStatus.Limited, hfp.Compatibility);
        AssertSendable(hfp);
    }

    [TestMethod]
    public void UserCategoryOverride_Wins_AndOddIdsAreHashed()
    {
        var r = DeviceRecordFactory.Create(Dev(DeviceKind.Bluetooth, EndpointState.Active, id: "SWD\\MMDEVAPI\\weird id#1"), "pc-abc", null, null, At,
            AudioFlow.Core.Devices.DeviceCategory.BluetoothSpeaker);
        Assert.AreEqual(P.DeviceCategory.BluetoothSpeaker, r.Category);
        StringAssert.StartsWith(r.DeviceId, "pc-abc/h-");
        Assert.IsTrue(ProtocolCodec.IsValidId(r.DeviceId));
        Assert.AreEqual(r.DeviceId, DeviceRecordFactory.DeviceIdFor("pc-abc", "SWD\\MMDEVAPI\\weird id#1"), "stable");
        AssertSendable(r);
    }

    [TestMethod]
    public void EveryCoreCategory_MapsToAWireCategory()
    {
        foreach (var c in Enum.GetValues<AudioFlow.Core.Devices.DeviceCategory>())
            Assert.AreEqual(c.ToString(), DeviceRecordFactory.Map(c).ToString());
    }
}
