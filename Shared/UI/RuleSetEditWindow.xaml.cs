using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Amber.Shared.Models;

namespace Amber.Shared.UI;

public partial class RuleSetEditWindow : Window
{
    private Rule _placementRule;
    private Rule _setRule;
    private string _originalSnapshot;

    public string EditName { get => _editName; set { _editName = value; NPC(); } }
    private string _editName = "";
    public string EditDescription { get => _editDescription; set { _editDescription = value; NPC(); } }
    private string _editDescription = "";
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
        EditName = ruleSet.Name;
        EditDescription = ruleSet.Description;
        PlaneValues = planeValues;
        FloorValues = floorValues;
        RackValues = rackValues;
        PlacementValues = placementValues;
        SetValues = setValues;
        foreach (var r in ruleSet.Rules)
            EditRules.Add(r.Clone());
        _originalSnapshot = Snapshot();
        DataContext = this;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (DialogResult == true) return;
        if (Snapshot() != _originalSnapshot)
            DialogResult = true;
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

    private void OnSetsButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is Rule rule)
        {
            _setRule = rule;
            var selected = rule.Sets.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).ToHashSet();
            SetsList.ItemsSource = SetValues
                .Select(v => new CheckItem { Value = v, IsChecked = selected.Contains(v) })
                .ToList();
            SetsPopup.IsOpen = true;
        }
    }

    private void OnSetsOkClick(object sender, RoutedEventArgs e)
    {
        if (_setRule != null && SetsList.ItemsSource is IEnumerable<CheckItem> items)
            _setRule.Sets = string.Join("/", items.Where(i => i.IsChecked).Select(i => i.Value));
        SetsPopup.IsOpen = false;
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    public RuleSet GetResult() => new()
    {
        Name = EditName,
        Description = EditDescription,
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
