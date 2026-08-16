using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Amber.Shared.Models;
using Amber.Shared.Services;

namespace Amber.Shared.UI;

public partial class RuleSetEditWindow : Window
{
    private const string NoPresetName = "— Без пресета —";

    private Rule _placementRule;
    private string _originalSnapshot;
    private readonly string _sourceGroup;
    private readonly int _sourceOrderInGroup;
    private readonly bool _sourceIsEnabled;

    // Пресеты наборов: имена в дропдауне колонки «Наборы», объекты — для применения к правилу.
    private List<SetConfig> _presets = new();
    private bool _isSyncingSets;
    public ObservableCollection<string> PresetNames { get; } = new();

    public string EditName { get => _editName; set { _editName = value; NPC(); } }
    private string _editName = "";
    public string EditDescription { get => _editDescription; set { _editDescription = value; NPC(); } }
    private string _editDescription = "";
    public string EditAutoName { get => _editAutoName; set { _editAutoName = value; NPC(); } }
    private string _editAutoName = "";
    public IList<string> PlaneValues { get; }
    public IList<string> FloorValues { get; }
    public IList<string> RackValues { get; }
    public IList<string> PlacementValues { get; }
    public IList<string> SetValues { get; }
    public ObservableCollection<Rule> EditRules { get; } = new();

    public RuleSetEditWindow(
        RuleSet ruleSet,
        IList<string> planeValues,
        IList<string> floorValues,
        IList<string> rackValues,
        IList<string> placementValues,
        IList<string> setValues)
    {
        InitializeComponent();
        _sourceGroup = ruleSet.Group ?? "";
        _sourceOrderInGroup = ruleSet.OrderInGroup;
        _sourceIsEnabled = ruleSet.IsEnabled;
        EditName = ruleSet.Name;
        EditDescription = ruleSet.Description;
        PlaneValues = planeValues;
        FloorValues = floorValues;
        RackValues = rackValues;
        PlacementValues = placementValues;
        SetValues = setValues;
        foreach (var r in ruleSet.Rules)
            EditRules.Add(r.Clone());
        EditRules.CollectionChanged += (_, _) => { WireRules(); RefreshAutoName(); };
        WireRules();
        RefreshAutoName();
        ReloadPresets();
        _originalSnapshot = Snapshot();
        DataContext = this;
    }

    private void ReloadPresets()
    {
        _presets = SetConfigStore.Load(SetConfigStore.DefaultPath);
        PresetNames.Clear();
        PresetNames.Add(NoPresetName);
        foreach (var p in _presets.OrderBy(p => p.Name))
            PresetNames.Add(p.Name);
    }

    // Автоназвание набора фильтров пересчитывается при любом изменении правил.
    private void WireRules()
    {
        foreach (var r in EditRules)
            r.PropertyChanged -= OnRuleChanged;
        foreach (var r in EditRules)
            r.PropertyChanged += OnRuleChanged;
    }

    private void OnRuleChanged(object sender, PropertyChangedEventArgs e) => RefreshAutoName();

    private void RefreshAutoName() => EditAutoName = RuleSet.BuildAutoName(EditRules, _presets);

    protected override void OnClosing(CancelEventArgs e)
    {
        if (DialogResult == true) return;
        if (Snapshot() != _originalSnapshot)
        {
            if (HasRangeErrors(out var msg))
            {
                e.Cancel = true;
                MessageBox.Show(this, msg, "Некорректные диапазоны", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
        }
    }

    // Этаж/Стойка «до» не могут быть меньше «от» — блокируем сохранение с предупреждением.
    private bool HasRangeErrors(out string message)
    {
        var errors = EditRules.SelectMany(r => r.ValidateRanges()).ToList();
        message = string.Join(Environment.NewLine, errors);
        return errors.Count > 0;
    }

    private string Snapshot()
    {
        var rs = GetResult();
        return JsonSerializer.Serialize(rs);
    }

    private void OnAddRuleClick(object sender, RoutedEventArgs e)
        => EditRules.Add(new Rule());

    private void OnDeleteRuleClick(object sender, RoutedEventArgs e)
        => DeleteSelectedRule();

    private void OnContextCreateRule(object sender, RoutedEventArgs e)
    {
        var rule = new Rule();
        EditRules.Add(rule);
        RulesGrid.SelectedItem = rule;
        RulesGrid.ScrollIntoView(rule);
    }

    private void OnContextEditRule(object sender, RoutedEventArgs e)
    {
        if (RulesGrid.SelectedItem is Rule && RulesGrid.Columns.Count > 0)
            RulesGrid.BeginEdit();
    }

    private void OnContextDuplicateRule(object sender, RoutedEventArgs e)
    {
        if (RulesGrid.SelectedItem is Rule original)
        {
            var idx = EditRules.IndexOf(original);
            EditRules.Insert(idx + 1, original.Clone());
        }
    }

    private void OnContextDeleteRule(object sender, RoutedEventArgs e) => DeleteSelectedRule();

    private void DeleteSelectedRule()
    {
        if (RulesGrid.SelectedItem is Rule r)
            EditRules.Remove(r);
    }

    private void OnPlacementButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is Rule rule)
        {
            _placementRule = rule;
            var selected = rule.Placements.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).ToHashSet();
            PlacementList.ItemsSource = PlacementValues
                .Select(v => new CheckItem { Value = v, IsChecked = selected.Contains(v) })
                .ToList();
            PlacementPopup.IsOpen = true;
        }
    }

    private void OnPlacementOkClick(object sender, RoutedEventArgs e)
    {
        if (_placementRule != null && PlacementList.ItemsSource is IEnumerable<CheckItem> items)
            _placementRule.Placements = string.Join("/", items.Where(i => i.IsChecked).Select(i => i.Value));
        PlacementPopup.IsOpen = false;
    }

    // --- Колонка «Наборы»: выпадающий список пресетов ---

    private void OnSetsComboDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not ComboBox cb || cb.DataContext is not Rule rule) return;
        _isSyncingSets = true;
        cb.SelectedItem = PresetNameFor(rule);
        _isSyncingSets = false;
    }

    private void OnSetsComboSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingSets || sender is not ComboBox cb || cb.DataContext is not Rule rule) return;
        var name = cb.SelectedItem as string;
        if (string.IsNullOrEmpty(name) || name == NoPresetName)
        {
            // ponytail: «Без пресета» сбрасывает только наборы; тип размещения (Стойка/Ригель)
            // остаётся за колонкой «Размещение».
            rule.Sets = "";
            return;
        }
        ApplyPreset(_presets.FirstOrDefault(p => p.Name == name), rule);
    }

    private string PresetNameFor(Rule rule)
    {
        var match = _presets.FirstOrDefault(p => p.Matches(rule));
        return match != null ? match.Name : NoPresetName;
    }

    // ponytail: применение пресета с понятной ошибкой в UI вместо падения
    // (резервные символы в имени набора → InvalidOperationException из ApplyTo).
    private void ApplyPreset(SetConfig preset, Rule rule)
    {
        if (preset == null || rule == null) return;
        try
        {
            preset.ApplyTo(rule);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(this, ex.Message, "Пресет наборов", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (HasRangeErrors(out var msg))
        {
            MessageBox.Show(this, msg, "Некорректные диапазоны", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        DialogResult = true;
        Close();
    }

    private void OnPresetsClick(object sender, RoutedEventArgs e)
    {
        var rule = RulesGrid.SelectedItem as Rule;
        var win = new PresetsWindow(SetValues, rule, SetConfigStore.DefaultPath) { Owner = this };
        if (win.ShowDialog() == true && win.Result != null && rule != null)
        {
            ApplyPreset(win.Result, rule);
            WireRules();
            SyncSetCombo(rule);
        }
        ReloadPresets();
    }

    private void SyncSetCombo(Rule rule)
    {
        if (RulesGrid.ItemContainerGenerator.ContainerFromItem(rule) is DataGridRow row)
        {
            var combo = FindVisualChild<ComboBox>(row);
            if (combo != null)
            {
                _isSyncingSets = true;
                combo.SelectedItem = PresetNameFor(rule);
                _isSyncingSets = false;
            }
        }
    }

    private static T FindVisualChild<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            var found = FindVisualChild<T>(child);
            if (found != null) return found;
        }
        return null;
    }

    public RuleSet GetResult() => new()
    {
        Name = EditName,
        Description = EditDescription,
        Group = _sourceGroup,
        OrderInGroup = _sourceOrderInGroup,
        IsEnabled = _sourceIsEnabled,
        Rules = EditRules.ToList()
    };

    public event PropertyChangedEventHandler PropertyChanged;
    private void NPC([CallerMemberName] string n = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

    private class CheckItem : INotifyPropertyChanged
    {
        public string Value { get; set; }
        private bool _isChecked;
        public bool IsChecked { get => _isChecked; set { _isChecked = value; NPC(); } }
        public event PropertyChangedEventHandler PropertyChanged;
        private void NPC([CallerMemberName] string n = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }
}
