using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MonitorHub_App;

public sealed partial class OverviewPage : Page
{
    public OverviewPage()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateResponsiveLayout(PageContent.ActualWidth);
    }

    private void OnPageSizeChanged(object sender, SizeChangedEventArgs args) => UpdateResponsiveLayout(args.NewSize.Width);

    private void UpdateResponsiveLayout(double width)
    {
        if (MetricsGrid is null) return;
        SetGrid(MetricsGrid, width >= 1050 ? 4 : width >= 600 ? 2 : 1);
        SetGrid(DetailGrid, width >= 900 ? 2 : 1);
        SetGrid(ActivityGrid, width >= 1000 ? 2 : 1);
    }

    private static void SetGrid(Grid grid, int columns)
    {
        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();
        for (var i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var children = grid.Children;
        var rows = (int)Math.Ceiling(children.Count / (double)columns);
        for (var i = 0; i < rows; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < children.Count; i++)
        {
            if (children[i] is FrameworkElement element)
            {
                Grid.SetColumn(element, i % columns);
                Grid.SetRow(element, i / columns);
            }
        }
    }
}
