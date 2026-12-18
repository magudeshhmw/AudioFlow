using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AudioFlow.App.ViewModels;

namespace AudioFlow.App.Views;

public partial class MediaCenterView : UserControl
{
    public MediaCenterView() => InitializeComponent();

    // Click anywhere on the timeline to jump there (only when the app allows seeking).
    private async void OnTimelineClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement el || el.DataContext is not MediaCenterViewModel vm || !vm.CanSeek || el.ActualWidth <= 0) return;
        await vm.SeekToAsync(e.GetPosition(el).X / el.ActualWidth);
    }
}
