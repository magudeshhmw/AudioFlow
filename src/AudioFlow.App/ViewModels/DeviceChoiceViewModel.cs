using AudioFlow.Core.Devices;

namespace AudioFlow.App.ViewModels;

/// <summary>A row in the "Add audio device" panel.</summary>
public sealed class DeviceChoiceViewModel : ObservableObject
{
    private bool _isChosen, _alreadyAdded, _isSource;
    private AudioDeviceInfo _info;

    public DeviceChoiceViewModel(AudioDeviceInfo info) { _info = info; }

    public AudioDeviceInfo Info
    {
        get => _info;
        set
        {
            _info = value;
            OnPropertyChanged(string.Empty); // refresh every derived property
        }
    }

    public string Id => _info.Id;
    public string Name => _info.DisplayName;
    public string Glyph => OutputViewModel.GlyphFor(_info);
    public System.Windows.Media.ImageSource? Art => DeviceArt.For(_info.Category);
    public string CategoryLabel => DeviceCategoryInference.Label(_info.Category);
    public string KindLabel => _info.KindLabel;
    public string TypeLabel => _info.TypeLabel;
    public string StateLabel => _info.StateLabel;
    public string StatusLevel => _info.State switch
    {
        EndpointState.Active => "Good",
        EndpointState.Unplugged => "Warn",
        _ => "Bad"
    };
    /// <summary>List section in the Add panel: devices that are on now come first; switched-off ones are folded away.</summary>
    public string Section => _info.IsConnected ? "On now" : "Switched off or unplugged";
    public int SectionOrder => _info.IsConnected ? 0 : 1;
    public bool IsSelectable => !_alreadyAdded && _info.State != EndpointState.Disabled;

    public bool IsChosen { get => _isChosen; set => Set(ref _isChosen, value && IsSelectable); }

    public bool AlreadyAdded
    {
        get => _alreadyAdded;
        set { if (Set(ref _alreadyAdded, value)) { OnPropertyChanged(nameof(IsSelectable)); OnPropertyChanged(nameof(Note)); if (value) IsChosen = false; } }
    }

    public bool IsSource
    {
        get => _isSource;
        set { if (Set(ref _isSource, value)) OnPropertyChanged(nameof(Note)); }
    }

    public string Note =>
        _alreadyAdded ? "Added" :
        _isSource ? "Audio source · already plays the sound" :
        _info.Kind == DeviceKind.BluetoothHandsFree ? "Call quality · not for music" :
        _info.State == EndpointState.Disabled ? "Disabled in Windows" :
        _info.State == EndpointState.Unplugged && _info.IsBluetooth ? "Connects when you add it" : "";

    /// <summary>Filter category: Bluetooth, USB, Wired, HDMI, Other.</summary>
    public string Category => _info.Kind switch
    {
        DeviceKind.Bluetooth or DeviceKind.BluetoothHandsFree or DeviceKind.BluetoothLE => "Bluetooth",
        DeviceKind.Usb => "USB",
        DeviceKind.Wired or DeviceKind.BuiltIn => "Wired",
        DeviceKind.Hdmi or DeviceKind.Digital => "HDMI",
        _ => "Other"
    };
}
