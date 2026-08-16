using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;

namespace Amber.Shared.UI;

public partial class PromptWindow : Window
{
    private string _prompt = "Введите имя:";
    private string _name = "";

    public string Prompt
    {
        get => _prompt;
        set { _prompt = value; OnPropertyChanged(); }
    }

    public string Name
    {
        get => _name;
        set { _name = value; OnPropertyChanged(); }
    }

    public PromptWindow()
    {
        InitializeComponent();
        DataContext = this;
        Loaded += (_, _) => NameBox?.Focus();
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    public static string? Show(string prompt, string? defaultValue, Window? owner)
    {
        var w = new PromptWindow { Prompt = prompt, Name = defaultValue ?? "" };
        if (owner != null) w.Owner = owner;
        return w.ShowDialog() == true ? w.Name : null;
    }

    public event PropertyChangedEventHandler PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
