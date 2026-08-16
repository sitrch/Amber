using System.Windows;
using Amber.Shared.UI;
using LinearCut.Services;

namespace LinearCut
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            PresetsWindow.SaveSize = CutSettingsProvider.SavePresetDialogSize;
            PresetsWindow.LoadSize = () =>
            {
                var s = CutSettingsProvider.LoadPresetDialogSize();
                return (s.Width, s.Height);
            };
            MainWindow mainWindow = new MainWindow();
            mainWindow.Show();
        }
    }
}
