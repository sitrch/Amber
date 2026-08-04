using System.Collections.Generic;
using System.ComponentModel;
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
    private string _sets = "";

    public string Plane { get => _plane; set { _plane = value; OnPC(); } }
    public string FloorStart { get => _floorStart; set { _floorStart = value; OnPC(); } }
    public string FloorEnd { get => _floorEnd; set { _floorEnd = value; OnPC(); } }
    public string RackStart { get => _rackStart; set { _rackStart = value; OnPC(); } }
    public string RackEnd { get => _rackEnd; set { _rackEnd = value; OnPC(); } }

    // ponytail: joined by "/", parsed for checkboxes
    public string Placements { get => _placements; set { _placements = value; OnPC(); } }

    // ponytail: joined by "/", split for filtering. Empty = match all.
    public string Sets { get => _sets; set { _sets = value; OnPC(); } }

    public Rule Clone() => new()
    {
        Plane = _plane,
        FloorStart = _floorStart,
        FloorEnd = _floorEnd,
        RackStart = _rackStart,
        RackEnd = _rackEnd,
        Placements = _placements,
        Sets = _sets
    };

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

    [JsonIgnore]
    public bool IsEnabled { get => _isEnabled; set { _isEnabled = value; OnPC(); } }

    public List<Rule> Rules { get; set; } = new();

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
