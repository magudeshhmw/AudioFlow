using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using AudioFlow.App.ViewModels;

namespace AudioFlow.App.Views;

public partial class DashboardView : UserControl
{
    public static readonly DependencyProperty HasNoOutputsProperty =
        DependencyProperty.Register(nameof(HasNoOutputs), typeof(bool), typeof(DashboardView), new PropertyMetadata(true));

    public bool HasNoOutputs { get => (bool)GetValue(HasNoOutputsProperty); set => SetValue(HasNoOutputsProperty, value); }

    public DashboardView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is MainViewModel vm)
            {
                vm.Outputs.CollectionChanged += (_, _) => HasNoOutputs = vm.Outputs.Count == 0;
                HasNoOutputs = vm.Outputs.Count == 0;
            }
        };
    }

    // "⋯" opens the card's menu on a normal left click.
    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } b)
        {
            menu.DataContext = b.DataContext;
            menu.PlacementTarget = b;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
}
