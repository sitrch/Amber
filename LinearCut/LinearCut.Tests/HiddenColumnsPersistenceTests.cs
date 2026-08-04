using System.Linq;
using LinearCut.Services;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Тест сохранения/загрузки состояния скрытых столбцов таблицы предпросмотра
/// (CutSettingsProvider.SaveHiddenColumns / LoadHiddenColumns).
/// </summary>
public class HiddenColumnsPersistenceTests
{
    [Fact]
    public void HiddenColumns_RoundTrip_AndIsolationPerFile()
    {
        var fileA = $"C:\\test\\a{Guid.NewGuid():N}.xlsx";
        var fileB = $"C:\\test\\b{Guid.NewGuid():N}.xlsx";

        CutSettingsProvider.SaveHiddenColumns(fileA, new System.Collections.Generic.List<string> { "Примечание", "Цена" });
        CutSettingsProvider.SaveHiddenColumns(fileB, new System.Collections.Generic.List<string> { "Остаток" });

        var loadedA = CutSettingsProvider.LoadHiddenColumns(fileA);
        var loadedB = CutSettingsProvider.LoadHiddenColumns(fileB);

        Assert.Equal(new[] { "Примечание", "Цена" }, loadedA);
        Assert.Equal(new[] { "Остаток" }, loadedB);

        // Повторное сохранение перезаписывает состояние для этого файла
        CutSettingsProvider.SaveHiddenColumns(fileA, new System.Collections.Generic.List<string> { "Примечание" });
        Assert.Equal(new[] { "Примечание" }, CutSettingsProvider.LoadHiddenColumns(fileA));

        // Пустой список → пустой результат (не остаётся старых записей)
        CutSettingsProvider.SaveHiddenColumns(fileA, new System.Collections.Generic.List<string>());
        Assert.Empty(CutSettingsProvider.LoadHiddenColumns(fileA));
    }

    [Fact]
    public void HiddenColumns_UnknownFile_ReturnsEmpty()
    {
        Assert.Empty(CutSettingsProvider.LoadHiddenColumns($"C:\\test\\missing{Guid.NewGuid():N}.xlsx"));
    }
}
