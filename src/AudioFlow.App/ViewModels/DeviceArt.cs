using System.Windows;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AudioFlow.Core.Devices;

namespace AudioFlow.App.ViewModels;

/// <summary>
/// Maps a device category to a picture of that kind of device. Photos (Assets/Devices) are generic studio
/// renders with brand marks removed; they show the type of device, never claim to be the user's exact model.
/// Categories without a photo use the vector illustrations in Themes/DeviceArt.xaml.
/// </summary>
public static class DeviceArt
{
    private static readonly Dictionary<DeviceCategory, ImageSource?> Photos = new();

    public static ImageSource? For(DeviceCategory c) =>
        Photo(c)
        ?? Application.Current?.TryFindResource($"Art.{c}") as ImageSource
        ?? Application.Current?.TryFindResource("Art.Other") as ImageSource;

    private static ImageSource? Photo(DeviceCategory c)
    {
        if (Photos.TryGetValue(c, out var cached)) return cached;
        ImageSource? img = null;
        try
        {
            var uri = new Uri($"pack://application:,,,/AudioFlow;component/Assets/Devices/{c}.png");
            if (Application.GetResourceStream(uri) is { } info)
            {
                using var s = info.Stream;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = s;
                bmp.EndInit();
                bmp.Freeze();
                img = bmp;
            }
        }
        catch (IOException) { /* no photo for this category */ }
        return Photos[c] = img;
    }
}
