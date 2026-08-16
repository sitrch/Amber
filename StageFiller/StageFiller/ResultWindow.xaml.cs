using System.ComponentModel;
using System.Data;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Amber.Shared.Services;

namespace StageFiller;

public partial class ResultWindow : Window
{
    private readonly MainViewModel _vm;
    private DataTable _result;
    private bool _initialized;

    public ResultWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = _vm;
        _vm.PropertyChanged += OnVmPropertyChanged;
        UpdateTitle();
        RestoreLayout();
        LoadShipmentValues();
        _ = Refresh();
    }

    private void UpdateTitle()
    {
        var enabled = _vm.RuleSets.Where(rs => rs.IsEnabled).ToList();
        if (enabled.Count == 0)
        {
            Title = "Результат";
            return;
        }
        var names = enabled.Count <= 3
            ? string.Join(" — ", enabled.Select(rs => rs.Name))
            : $"{string.Join(" — ", enabled.Take(2).Select(rs => rs.Name))} + ещё {enabled.Count - 2}";
        Title = $"Результат — {names}";
    }

    private async Task Refresh()
    {
        BusyOverlay.Visibility = Visibility.Visible;
        StatusText.Text = "Расчёт...";

        try
        {
            var sf = ShipmentFilter?.SelectedItem?.ToString();
            _result = await Task.Run(() => _vm.ExecuteFilter(sf));
            ResultGrid.ItemsSource = _result.DefaultView;
            _vm.IsResultStale = false;
            StatusText.Text = $"Готово: {_result.Rows.Count:N0} строк.";
            ApplyCodeColumnVisibility();
        }
        catch (System.Exception ex)
        {
            StatusText.Text = $"Ошибка: {ex.Message}";
            MessageBox.Show($"Ошибка обновления данных:\n{ex.Message}", "Ошибка",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BusyOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void OnVmPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsResultStale) && _vm.IsResultStale)
            _ = Refresh();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e)
        => _ = Refresh();

    private void OnShowCodeChanged(object sender, RoutedEventArgs e)
        => ApplyCodeColumnVisibility();

    private void OnShipmentFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        _ = Refresh();
    }

    private void LoadShipmentValues()
    {
        _initialized = false;
        ShipmentFilter.Items.Clear();
        ShipmentFilter.Items.Add("");
        if (_vm.HasData)
            foreach (var v in RuleFilter.Distinct(_vm.DbPath, "shipment"))
                ShipmentFilter.Items.Add(v);
        ShipmentFilter.SelectedIndex = 0;
        _initialized = true;
    }

    private void ApplyCodeColumnVisibility()
    {
        if (_result == null) return;
        var vis = ShowCodeColumn.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        var idx = _result.Columns.IndexOf("Код заказа");
        if (idx >= 0 && ResultGrid.Columns.Count > idx)
            ResultGrid.Columns[idx].Visibility = vis;
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (_result == null || _result.Rows.Count == 0)
        {
            MessageBox.Show("Нет данных для сохранения.", "Сохранение",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dir = LayoutStore.GetString("ExportDir", "");
        var enabledSets = _vm.RuleSets.Where(rs => rs.IsEnabled).ToList();
        var ruleSetName = enabledSets.Count > 0
            ? string.Join(" + ", enabledSets.Select(rs => rs.Name).Where(n => !string.IsNullOrWhiteSpace(n)))
            : null;
        var ruleSetFormula = enabledSets.Count > 0
            ? string.Join("\n", enabledSets.Select(rs => rs.FullName).Where(n => !string.IsNullOrWhiteSpace(n)))
            : null;
        if (string.IsNullOrWhiteSpace(ruleSetName))
            ruleSetName = !string.IsNullOrWhiteSpace(_vm.RulesFileName)
                ? Path.GetFileNameWithoutExtension(_vm.RulesFileName)
                : "Результат";
        var stamp = DateTime.Now.ToString("yyyy.MM.dd");
        var defaultName = $"{Sanitize(ruleSetName)}_{stamp}.xlsx";
        var dlg = new SaveFileDialog
        {
            Filter = "Excel|*.xlsx",
            OverwritePrompt = true,
            FileName = defaultName,
            InitialDirectory = dir
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var includeCode = ShowCodeColumn.IsChecked == true;
            ResultExport.Export(_result, dlg.FileName, includeCode, ruleSetName, ruleSetFormula);
            LayoutStore.SetString("ExportDir", Path.GetDirectoryName(dlg.FileName));
            LayoutStore.Save();
            ExportStatusText.Text = dlg.FileName;
        }
        catch (IOException)
        {
            MessageBox.Show("Файл заблокирован другой программой. Закройте его и повторите.",
                "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (UnauthorizedAccessException)
        {
            MessageBox.Show("Нет прав для записи в выбранное расположение.",
                "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (System.Exception ex)
        {
            MessageBox.Show($"Ошибка сохранения: {ex.Message}",
                "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string Sanitize(string name)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char ch in name.Trim())
        {
            // ponytail: strip Windows-invalid filename chars inline, no regex
            if (ch is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*') continue;
            sb.Append(ch);
        }
        var s = sb.ToString().Trim();
        return s.Length == 0 ? "Результат" : s;
    }

    private void RestoreLayout()
    {
        Left = LayoutStore.GetDouble("ResultLeft", Left);
        Top = LayoutStore.GetDouble("ResultTop", Top);
        var w = LayoutStore.GetDouble("ResultWidth", 0);
        if (w > 100) Width = w;
        var h = LayoutStore.GetDouble("ResultHeight", 0);
        if (h > 100) Height = h;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        LayoutStore.SetDouble("ResultLeft", Left);
        LayoutStore.SetDouble("ResultTop", Top);
        LayoutStore.SetDouble("ResultWidth", Width);
        LayoutStore.SetDouble("ResultHeight", Height);
        LayoutStore.Save();
        base.OnClosing(e);
    }
}
