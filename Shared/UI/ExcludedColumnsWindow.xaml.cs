using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;

namespace Amber.Shared.UI;

public partial class ExcludedColumnsWindow : Window
{
    public ObservableCollection<ExcludedItem> Items { get; } = new();
    public IList<string> AvailableColumns { get; }
    private bool _confirmedDuplicates;

    public ExcludedColumnsWindow(IEnumerable<string> current, IList<string> availableColumns)
    {
        InitializeComponent();
        AvailableColumns = availableColumns ?? new List<string>();
        foreach (var v in current ?? Array.Empty<string>())
            AddInternal(v ?? "");
        Items.CollectionChanged += OnCollectionChanged;
        RecomputeDuplicates();
        DataContext = this;
    }

    private void AddInternal(string value)
    {
        var item = new ExcludedItem { Value = value };
        item.PropertyChanged += OnItemPropertyChanged;
        Items.Add(item);
    }

    private void OnCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
            foreach (ExcludedItem it in e.NewItems) it.PropertyChanged += OnItemPropertyChanged;
        if (e.OldItems != null)
            foreach (ExcludedItem it in e.OldItems) it.PropertyChanged -= OnItemPropertyChanged;
        RecomputeDuplicates();
    }

    private void OnItemPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExcludedItem.Value)) RecomputeDuplicates();
    }

    private void RecomputeDuplicates()
    {
        var counts = Items
            .Where(i => !string.IsNullOrWhiteSpace(i.Value))
            .GroupBy(i => i.Value.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var it in Items)
            it.IsDuplicate = !string.IsNullOrWhiteSpace(it.Value)
                && counts.TryGetValue(it.Value.Trim(), out var n) && n > 1;
    }

    public bool HasDuplicates => Items.Any(i => i.IsDuplicate);

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        AddInternal("");
        ItemsGrid.SelectedIndex = Items.Count - 1;
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is ExcludedItem it)
            Items.Remove(it);
    }

    private bool ConfirmDuplicates(string action)
    {
        if (!HasDuplicates || _confirmedDuplicates) return true;
        var r = MessageBox.Show(this,
            "В списке есть повторяющиеся имена столбцов. " + action + "?",
            "Повторяющиеся имена", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (r == MessageBoxResult.Yes) { _confirmedDuplicates = true; return true; }
        return false;
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (!ConfirmDuplicates("Сохранить всё равно")) return;
        DialogResult = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (DialogResult != true && HasDuplicates && !_confirmedDuplicates)
        {
            if (!ConfirmDuplicates("Закрыть всё равно")) e.Cancel = true;
        }
        base.OnClosing(e);
    }

    public List<string> GetResult()
        => Items.Select(i => (i.Value ?? "").Trim()).Where(s => s.Length > 0).ToList();

    public class ExcludedItem : INotifyPropertyChanged
    {
        private string _value = "";
        private bool _isDuplicate;
        public string Value { get => _value; set { _value = value; NPC(); } }
        public bool IsDuplicate { get => _isDuplicate; set { _isDuplicate = value; NPC(); } }
        public event PropertyChangedEventHandler PropertyChanged;
        private void NPC([CallerMemberName] string n = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }
}
