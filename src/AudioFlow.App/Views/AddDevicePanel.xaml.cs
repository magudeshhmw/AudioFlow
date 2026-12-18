using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AudioFlow.App.ViewModels;

namespace AudioFlow.App.Views;

public partial class AddDevicePanel : UserControl
{
    public AddDevicePanel()
    {
        InitializeComponent();
        IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) Dispatcher.BeginInvoke(() => Search.Focus()); };
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    private void OnFilter(object sender, RoutedEventArgs e)
    {
        if (Vm != null && sender is RadioButton { Tag: string tag }) Vm.Filter = tag;
    }

    private void OnChoiceChanged(object sender, RoutedEventArgs e) => Vm?.UpdateChosenCount();

    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<CheckBox>(d) != null) return; // the checkbox handles itself
        if (sender is FrameworkElement { DataContext: DeviceChoiceViewModel c } && c.IsSelectable)
        {
            c.IsChosen = !c.IsChosen;
            Vm?.UpdateChosenCount();
        }
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            // Text runs are not visuals: walk the logical tree for those.
            d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }
}
