using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Amber.Shared.Models;

// ponytail: пресет = имя + описание + таблица «Набор × (Стойка/Ригель)».
// Строка активна, если отмечена хотя бы одна галочка. На правило применяется
// свёрткой: Sets = наборы активных строк, PlacementType = объединение типов,
// SetPlacementTypes = пер-сетовый маппинг «набор → его типы» (пересекается с
// глобальным фильтром размещения в RuleFilter). Пресет — шаблон: после
// применения правило хранит срез, переименование пресета его не меняет.
public class SetConfig : INotifyPropertyChanged
{
    private string _name = "";
    private string _description = "";

    public string Name { get => _name; set { _name = value; OnPC(); } }
    public string Description { get => _description; set { _description = value; OnPC(); } }
    public ObservableCollection<SetConfigItem> Items { get; set; } = new();

    // Наборы строк с хотя бы одной отмеченной галочкой.
    [JsonIgnore]
    public List<string> ActiveSets => Items
        .Where(i => i.IsStand || i.IsString)
        .Select(i => i.SetName)
        .ToList();

    [JsonIgnore]
    public string SetsJoined => string.Join("/", ActiveSets);

    // Типы размещения, отмеченные в любой строке пресета.
    [JsonIgnore]
    public string TypesJoined
    {
        get
        {
            var types = new List<string>();
            if (Items.Any(i => i.IsStand)) types.Add("Стойка");
            if (Items.Any(i => i.IsString)) types.Add("Ригель");
            return string.Join("/", types);
        }
    }

    // Пер-сетовая свёртка типов: "Набор:Типы" через "|" (типы внутри — "/").
    // Парсится в RuleFilter.BuildWhere; пусто = пер-сетовых типов нет.
    [JsonIgnore]
    public string SetPlacementTypesJoined
    {
        get
        {
            var parts = new List<string>();
            foreach (var i in Items.Where(i => i.IsStand || i.IsString))
            {
                var types = new List<string>();
                if (i.IsStand) types.Add("Стойка");
                if (i.IsString) types.Add("Ригель");
                parts.Add($"{i.SetName}:{string.Join("/", types)}");
            }
            return string.Join("|", parts);
        }
    }

    // Совпадение с текущим состоянием правила (для подсветки выбранного пресета).
    // Пустой пресет (ни одной галочки) никогда не считается выбранным.
    public bool Matches(Rule rule)
    {
        if (rule == null) return false;
        if (ActiveSets.Count == 0 && TypesJoined.Length == 0) return false;
        return Same(SetsJoined, rule.Sets) && Same(TypesJoined, rule.PlacementType);
    }

    public void ApplyTo(Rule rule)
    {
        if (rule == null) return;
        ValidateSetNamesForMapping();
        rule.Sets = SetsJoined;
        rule.PlacementType = TypesJoined;
        rule.SetPlacementTypes = SetPlacementTypesJoined;
    }

    // ponytail: формат SetPlacementTypes («Набор:Типы» через «|») резервирует /, |, :
    // — имя набора с таким символом молча ломает парсинг в RuleFilter. Падаем рано.
    private void ValidateSetNamesForMapping()
    {
        var reserved = new[] { '/', '|', ':' };
        var bad = Items.Select(i => i.SetName)
            .Where(n => !string.IsNullOrEmpty(n) && n.IndexOfAny(reserved) >= 0)
            .Distinct()
            .ToList();
        if (bad.Count > 0)
            throw new InvalidOperationException(
                $"Пресет «{Name}»: имя набора «{string.Join("», «", bad)}» содержит резервный символ (/ | :), " +
                "что ломает формат пер-сетового фильтра размещения.");
    }

    public SetConfig Clone() => new()
    {
        Name = _name,
        Description = _description,
        Items = new ObservableCollection<SetConfigItem>(Items.Select(i => i.Clone()))
    };

    private static bool Same(string a, string b) => Split(a).SequenceEqual(Split(b));

    private static List<string> Split(string v) =>
        string.IsNullOrWhiteSpace(v)
            ? new List<string>()
            : v.Split('/', System.StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

    public event PropertyChangedEventHandler PropertyChanged;
    private void OnPC([CallerMemberName] string n = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

public class SetConfigItem : INotifyPropertyChanged
{
    private string _setName = "";
    private bool _isStand;
    private bool _isString;

    public string SetName { get => _setName; set { _setName = value; OnPC(); } }
    public bool IsStand { get => _isStand; set { _isStand = value; OnPC(); } }    // Стойка
    public bool IsString { get => _isString; set { _isString = value; OnPC(); } } // Ригель

    public SetConfigItem Clone() => new()
    {
        SetName = _setName,
        IsStand = _isStand,
        IsString = _isString
    };

    public event PropertyChangedEventHandler PropertyChanged;
    private void OnPC([CallerMemberName] string n = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
