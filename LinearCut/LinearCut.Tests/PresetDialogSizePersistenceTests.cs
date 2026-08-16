using LinearCut.Services;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Тест сохранения/загрузки размера окна редактирования пресета
/// (CutSettingsProvider.SavePresetDialogSize / LoadPresetDialogSize).
/// </summary>
public class PresetDialogSizePersistenceTests
{
    [Fact]
    public void PresetDialogSize_RoundTrip_AndOverwrite()
    {
        CutSettingsProvider.SavePresetDialogSize(620, 480);

        var loaded = CutSettingsProvider.LoadPresetDialogSize();
        Assert.Equal(620, loaded.Width);
        Assert.Equal(480, loaded.Height);

        CutSettingsProvider.SavePresetDialogSize(600, 400);

        loaded = CutSettingsProvider.LoadPresetDialogSize();
        Assert.Equal(600, loaded.Width);
        Assert.Equal(400, loaded.Height);
    }
}
