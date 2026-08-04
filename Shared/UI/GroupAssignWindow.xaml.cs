using System.Collections.Generic;
using System.Windows;

namespace Amber.Shared.UI;

public partial class GroupAssignWindow : Window
{
    public string SelectedGroup { get; private set; } = "";

    public GroupAssignWindow(string currentGroup, List<string> existingGroups)
    {
        InitializeComponent();
        GroupCombo.ItemsSource = existingGroups;
        GroupCombo.Text = currentGroup ?? "";
        GroupCombo.Focus();
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        SelectedGroup = (GroupCombo.Text ?? "").Trim();
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
