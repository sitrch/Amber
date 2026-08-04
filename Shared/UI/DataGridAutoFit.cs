using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Amber.Shared.UI;

// ponytail: attached property — set on any DataGrid to auto-size all columns to content after data load.
public static class DataGridAutoFit
{
    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(DataGridAutoFit),
            new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject obj) => (bool)obj.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject obj, bool value) => obj.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;
        if ((bool)e.NewValue)
        {
            grid.Loaded += (_, _) => AutoSize(grid);
            grid.TargetUpdated += (_, te) =>
            {
                if (te.Property == ItemsControl.ItemsSourceProperty)
                    grid.Dispatcher.BeginInvoke(new Action(() => AutoSize(grid)));
            };
            grid.AutoGeneratingColumn += (_, ge) =>
            {
                ge.Column.Width = new DataGridLength(1, DataGridLengthUnitType.Auto);
            };
        }
    }

    private static void AutoSize(DataGrid grid)
    {
        if (grid.Columns.Count == 0) return;
        foreach (var col in grid.Columns)
            col.Width = new DataGridLength(1, DataGridLengthUnitType.Auto);
        grid.UpdateLayout();
    }
}
