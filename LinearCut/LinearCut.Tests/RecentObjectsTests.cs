using LinearCut.Services;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// История значений поля «Объект» (список сохранённых раскроев).
/// Требование: сохраняется до 10 имён, регистр (заглавная буква) не теряется.
/// </summary>
public class RecentObjectsTests
{
    [Fact]
    public void MaxRecentObjects_IsTen()
    {
        Assert.Equal(10, CutSettingsProvider.MaxRecentObjects);
    }

    [Fact]
    public void SaveRecentObjects_RoundTripsTenItems_PreservingCaseAndOrder()
    {
        var items = new[] { "Дом 2", "Коттедж", "дом", "Гараж", "Беседка", "Сарай", "Теплица", "Веранда", "Пристройка", "Мастерская" };

        CutSettingsProvider.SaveRecentObjects(new System.Collections.Generic.List<string>(items));

        var loaded = CutSettingsProvider.LoadRecentObjects();
        Assert.Equal(items, loaded);
    }
}
