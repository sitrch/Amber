using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Amber.Shared.Models;

public class Rule : INotifyPropertyChanged
{
    private string _plane = "";
    private string _floorStart = "";
    private string _floorEnd = "";
    private string _rackStart = "";
    private string _rackEnd = "";
    private string _placements = "";
    private string _placementType = "";
    private string _sets = "";
    private string _setPlacementTypes = "";

    public string Plane { get => _plane; set { _plane = value; OnPC(); } }
    public string FloorStart { get => _floorStart; set { _floorStart = value; OnPC(); } }
    public string FloorEnd { get => _floorEnd; set { _floorEnd = value; OnPC(); } }
    public string RackStart { get => _rackStart; set { _rackStart = value; OnPC(); } }
    public string RackEnd { get => _rackEnd; set { _rackEnd = value; OnPC(); } }

    // ponytail: joined by "/", parsed for checkboxes
    public string Placements { get => _placements; set { _placements = value; OnPC(); } }

    // ponytail: тип размещения — "Стойка"/"Ригель", slash-joined. AND-комбинируется с Placements
    // в RuleFilter (placement IN (...)). Пусто = без фильтра по типу.
    public string PlacementType { get => _placementType; set { _placementType = value; OnPC(); } }

    // ponytail: joined by "/", split for filtering. Empty = match all.
    public string Sets { get => _sets; set { _sets = value; OnPC(); } }

    // ponytail: пер-сетовый фильтр размещения из пресета: "Набор:Типы" через "|".
    // В RuleFilter пересекается с глобальным Placements/PlacementType по каждому набору.
    public string SetPlacementTypes { get => _setPlacementTypes; set { _setPlacementTypes = value; OnPC(); } }

    public Rule Clone() => new()
    {
        Plane = _plane,
        FloorStart = _floorStart,
        FloorEnd = _floorEnd,
        RackStart = _rackStart,
        RackEnd = _rackEnd,
        Placements = _placements,
        PlacementType = _placementType,
        Sets = _sets,
        SetPlacementTypes = _setPlacementTypes
    };

    // Диапазоны: «до» не может быть меньше «от» (оба значения — числа). Пустые = ок.
    public List<string> ValidateRanges()
    {
        var errors = new List<string>();
        if (int.TryParse(FloorStart?.Trim(), out int fs) && int.TryParse(FloorEnd?.Trim(), out int fe) && fe < fs)
            errors.Add($"Этаж: «до» ({fe}) меньше «от» ({fs})");
        if (int.TryParse(RackStart?.Trim(), out int rs) && int.TryParse(RackEnd?.Trim(), out int re) && re < rs)
            errors.Add($"Стойка: «до» ({re}) меньше «от» ({rs})");
        return errors;
    }

    // --- Текстовое представление правила (шаблон, не сериализуется) ---

    // Полное описание: «Плоскость (2-13 эт), ст 3-17 (только Стойка), Наборы: Тип 8, Тип 10».
    [JsonIgnore]
    public string Description => GetDescription();

    // Часть «плоскость + этажи» — если одинакова для следующих правил набора, не повторяется.
    [JsonIgnore]
    public string Prefix => BuildPrefix();

    // Часть «стойки + размещения + наборы» — остаток после Prefix.
    [JsonIgnore]
    public string Rest => BuildRest();

    public string GetDescription() => GetDescription(null);

    // Название правила с учётом пресета: «Плоскость (2-13 эт), ст 3-17, тип: Стойка,
    // Наборы: Тип 8 (Имя пресета)». presetName добавляется в скобках к набору.
    public string GetDescription(string presetName)
    {
        var parts = new List<string>();
        var prefix = BuildPrefix();
        if (!string.IsNullOrEmpty(prefix)) parts.Add(prefix);
        var rest = BuildRest(presetName);
        if (!string.IsNullOrEmpty(rest)) parts.Add(rest);
        return string.Join(", ", parts);
    }

    private string BuildPrefix()
    {
        var seg = new List<string>();
        if (!string.IsNullOrWhiteSpace(Plane)) seg.Add(Plane.Trim());
        var floor = FloorText();
        if (!string.IsNullOrEmpty(floor)) seg.Add(floor);
        return string.Join(" ", seg);
    }

    private string BuildRest(string presetName = null)
    {
        var seg = new List<string>();
        var rack = RackText();
        if (!string.IsNullOrEmpty(rack)) seg.Add(rack);
        var pt = TypeText();
        if (!string.IsNullOrEmpty(pt)) seg.Add(pt);
        var sets = SetsText(presetName);
        if (!string.IsNullOrEmpty(sets)) seg.Add(sets);
        return string.Join(", ", seg);
    }

    internal string BuildRestWithPreset(string presetName = null) => BuildRest(presetName);

    // ponytail: тип размещения (Стойка/Ригель) для отображения в описании правила.
    // Источник — PlacementType; если он пуст (старые правила), тип берётся из Placements.
    private string TypeText()
    {
        var vals = Split(PlacementType);
        if (vals.Count == 0) vals = Split(Placements);
        return vals.Count > 0 ? $"тип: {string.Join("/", vals)}" : "";
    }

    private string FloorText()
    {
        var s = FloorStart?.Trim() ?? "";
        var e = FloorEnd?.Trim() ?? "";
        if (s.Length > 0 && e.Length > 0) return s == e ? $"({s} эт)" : $"({s}-{e} эт)";
        if (s.Length > 0) return $"(от {s} эт)";
        if (e.Length > 0) return $"(до {e} эт)";
        return "";
    }

    // «ст 3-17» — тип размещения указывается отдельным сегментом «тип: …».
    private string RackText()
    {
        var s = RackStart?.Trim() ?? "";
        var e = RackEnd?.Trim() ?? "";
        string range;
        if (s.Length > 0 && e.Length > 0) range = s == e ? $"ст {s}" : $"ст {s}-{e}";
        else if (s.Length > 0) range = $"ст от {s}";
        else if (e.Length > 0) range = $"ст до {e}";
        else return "";
        return range;
    }

    // Наборы через запятую; пусто = все наборы, перечисление не нужно.
    // presetName (если есть) добавляется в скобках: «Наборы: Тип 8, Тип 10 (Пресет)».
    private string SetsText(string presetName = null)
    {
        var names = Split(Sets);
        if (names.Count == 0) return "";
        var text = $"Наборы: {string.Join(", ", names)}";
        if (!string.IsNullOrEmpty(presetName)) text += $" ({presetName})";
        return text;
    }

    private static List<string> Split(string value)
        => string.IsNullOrWhiteSpace(value)
            ? new()
            : value.Split('/', StringSplitOptions.RemoveEmptyEntries)
                   .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

    public event PropertyChangedEventHandler PropertyChanged;
    private void OnPC([CallerMemberName] string n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

public class RuleSet : INotifyPropertyChanged
{
    private string _name = "";
    private string _description = "";
    private string _group = "";
    private int _orderInGroup;
    private bool _isEnabled;

    public string Name { get => _name; set { _name = value; OnPC(); } }
    public string Description { get => _description; set { _description = value; OnPC(); } }
    public string Group { get => _group; set { _group = value; OnPC(); } }
    public int OrderInGroup { get => _orderInGroup; set { _orderInGroup = value; OnPC(); } }

    // ponytail: Group - slash-path (max MaxGroupDepth levels): "Этаж/Север/1 подача".
    // GroupN exposes the Nth segment for WPF DataGrid multi-level grouping;
    // missing levels return NoGroupSentinel so the GroupStyle hides empty levels.
    public const int MaxGroupDepth = 3;
    public const string NoGroupSentinel = "\uE000";

    [JsonIgnore]
    public string Group0 => GroupSegment(0);
    [JsonIgnore]
    public string Group1 => GroupSegment(1);
    [JsonIgnore]
    public string Group2 => GroupSegment(2);

    private string GroupSegment(int i)
    {
        var g = _group ?? "";
        if (g.Length == 0) return i == 0 ? "" : NoGroupSentinel;
        var parts = g.Split('/');
        return i < parts.Length ? parts[i] : NoGroupSentinel;
    }

    // ponytail: clamp a typed path to MaxGroupDepth segments, trim, drop empties.
    public static string NormalizeGroup(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        var parts = path.Split('/', System.StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => s.Trim()).Where(s => s.Length > 0)
                        .Take(MaxGroupDepth).ToList();
        return string.Join("/", parts);
    }

    [JsonIgnore]
    public bool IsEnabled { get => _isEnabled; set { _isEnabled = value; OnPC(); } }

    public List<Rule> Rules { get; set; } = new();

    // Автосгенерированное название набора фильтров: текст каждого правила,
    // общий «плоскость+этажи» префикс повторяется только при смене.
    [JsonIgnore]
    public string AutoName => GetAutoName();

    // Полное название: «Название_<автоназвание>»; пустые части не дают лишних "_".
    [JsonIgnore]
    public string FullName
    {
        get
        {
            var name = Name?.Trim() ?? "";
            var auto = AutoName;
            if (name.Length == 0) return auto;
            if (auto.Length == 0) return name;
            return $"{name}_{auto}";
        }
    }

    public string GetAutoName() => BuildAutoName(Rules);

    public static string BuildAutoName(IEnumerable<Rule> rules, IReadOnlyList<SetConfig> presets = null)
    {
        var parts = new List<string>();
        string lastPrefix = null;
        foreach (var rule in rules)
        {
            if (rule == null) continue;
            var presetName = presets?.FirstOrDefault(p => p.Matches(rule))?.Name;
            var prefix = rule.Prefix;
            var rest = rule.BuildRestWithPreset(presetName);
            if (string.IsNullOrEmpty(rest))
            {
                if (!string.IsNullOrEmpty(prefix)) parts.Add(prefix);
                lastPrefix = prefix;
            }
            else
            {
                parts.Add(prefix != lastPrefix && !string.IsNullOrEmpty(prefix)
                    ? $"{prefix}: {rest}"
                    : rest);
                lastPrefix = prefix;
            }
        }
        return string.Join(" + ", parts);
    }

    public RuleSet Clone() => new()
    {
        Name = _name,
        Description = _description,
        Group = _group,
        OrderInGroup = _orderInGroup,
        IsEnabled = _isEnabled,
        Rules = Rules.ConvertAll(r => r.Clone())
    };

    public event PropertyChangedEventHandler PropertyChanged;
    private void OnPC([CallerMemberName] string n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
