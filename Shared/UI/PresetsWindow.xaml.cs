using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using Amber.Shared.Models;
using Amber.Shared.Services;

namespace Amber.Shared.UI;

/// <summary>
/// Менеджер пресетов наборов. Каждый пресет: имя, описание и таблица
/// «Набор × (Стойка/Ригель)». Любое изменение (CRUD, переименование, галочки)
/// сразу сохраняется в presets.json. «Применить» возвращает клон выбранного пресета.
/// </summary>
public partial class PresetsWindow : Window, INotifyPropertyChanged
{
    // ponytail: размер окна внедряется хостом (LinearCut → CutSettingsProvider),
    // Shared не ссылается на LinearCut; по умолчанию — no-op.
    public static Func<(double Width, double Height)> LoadSize = () => (0, 0);
    public static Action<double, double> SaveSize = (w, h) => { };

    private readonly ObservableCollection<SetConfig> _configs = new();
    private readonly IList<string> _setValues;
    private readonly string _path;
    private SetConfig _selected;

    public SetConfig Result { get; private set; }

    public ObservableCollection<SetConfig> Configs => _configs;

    public SetConfig Selected
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; OnPropertyChanged(); }
    }

    /// <param name="setValues">Уникальные значения столбца «Набор» — строки таблицы нового пресета.</param>
    /// <param name="currentRule">Правило текущей строки — предвыбирается совпадающий пресет.</param>
    /// <param name="path">Путь к presets.json.</param>
    public PresetsWindow(IList<string> setValues, Rule currentRule, string path)
    {
        InitializeComponent();
        _setValues = setValues ?? new List<string>();
        _path = path;
        foreach (var c in SetConfigStore.Load(path).OrderBy(c => c.Name))
        {
            _configs.Add(c);
            Subscribe(c);
        }
        DataContext = this;
        Selected = _configs.FirstOrDefault(c => c.Matches(currentRule)) ?? _configs.FirstOrDefault();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var size = LoadSize();
        if (size.Width >= MinWidth && size.Height >= MinHeight)
        {
            Width = size.Width;
            Height = size.Height;
        }
    }

    private void OnClosed(object sender, EventArgs e)
        => SaveSize(ActualWidth, ActualHeight);

    // --- CRUD ---

    private void OnAddClick(object sender, RoutedEventArgs e) => AddPreset();
    private void OnContextAdd(object sender, RoutedEventArgs e) => AddPreset();

    private void OnDuplicateClick(object sender, RoutedEventArgs e) => DuplicateSelected();
    private void OnContextDuplicate(object sender, RoutedEventArgs e) => DuplicateSelected();

    private void OnDeleteClick(object sender, RoutedEventArgs e) => DeleteSelected();
    private void OnContextDelete(object sender, RoutedEventArgs e) => DeleteSelected();

    private void AddPreset()
    {
        var name = PromptWindow.Show("Имя нового пресета:", UniqueName("Новый пресет"), this);
        if (string.IsNullOrWhiteSpace(name)) return;
        var cfg = new SetConfig
        {
            Name = name.Trim(),
            Items = new ObservableCollection<SetConfigItem>(_setValues.Select(v => new SetConfigItem { SetName = v }))
        };
        _configs.Add(cfg);
        Subscribe(cfg);
        Selected = cfg;
        Save();
        PresetsList.ScrollIntoView(cfg);
    }

    private void DuplicateSelected()
    {
        if (_selected == null) return;
        var clone = _selected.Clone();
        clone.Name = UniqueName(_selected.Name + " (копия)");
        _configs.Add(clone);
        Subscribe(clone);
        Selected = clone;
        Save();
        PresetsList.ScrollIntoView(clone);
    }

    private void DeleteSelected()
    {
        if (_selected == null) return;
        if (MessageBox.Show($"Удалить пресет «{_selected.Name}»?", "Удаление пресета",
            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        var idx = _configs.IndexOf(_selected);
        Unsubscribe(_selected);
        _configs.Remove(_selected);
        Selected = _configs.Count > 0 ? _configs[Math.Min(idx, _configs.Count - 1)] : null;
        Save();
    }

    // ponytail: уникальные имена — дропдаун «Наборы» в редакторе правил идентифицирует пресет по имени.
    private string UniqueName(string baseName)
    {
        var used = _configs.Select(c => c.Name).ToHashSet();
        if (!used.Contains(baseName)) return baseName;
        int i = 2;
        while (used.Contains($"{baseName} ({i})")) i++;
        return $"{baseName} ({i})";
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (_selected == null) return;
        Result = _selected.Clone();
        DialogResult = true;
        Close();
    }

    // --- Автосохранение изменений в presets.json ---

    private void Subscribe(SetConfig c)
    {
        c.PropertyChanged += OnConfigChanged;
        c.Items.CollectionChanged += OnItemsChanged;
        foreach (var it in c.Items)
            it.PropertyChanged += OnItemChanged;
    }

    private void Unsubscribe(SetConfig c)
    {
        c.PropertyChanged -= OnConfigChanged;
        c.Items.CollectionChanged -= OnItemsChanged;
        foreach (var it in c.Items)
            it.PropertyChanged -= OnItemChanged;
    }

    private void OnConfigChanged(object sender, PropertyChangedEventArgs e) => Save();

    private void OnItemsChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
            foreach (SetConfigItem it in e.NewItems)
                it.PropertyChanged += OnItemChanged;
        if (e.OldItems != null)
            foreach (SetConfigItem it in e.OldItems)
                it.PropertyChanged -= OnItemChanged;
        Save();
    }

    private void OnItemChanged(object sender, PropertyChangedEventArgs e) => Save();

    private void Save() => SetConfigStore.Save(_path, _configs.ToList());

    public event PropertyChangedEventHandler PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
