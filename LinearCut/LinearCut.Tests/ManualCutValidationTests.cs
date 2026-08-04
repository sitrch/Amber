using System.Collections.ObjectModel;
using LinearCut.Models;
using LinearCut.ViewModels;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Валидация ручного раскроя (ManualCutViewModel.RefreshValidation).
/// </summary>
public class ManualCutValidationTests
{
    private static PresetModel Preset => new()
    {
        Name = "Стандарт",
        TrimStart = 10,
        TrimEnd = 10,
        CutWidth = 4,
    };

    private static ManualCutViewModel CreateVm(ManualCutRow row)
    {
        var vm = new ManualCutViewModel();
        var cuts = new ObservableCollection<ManualCutRow> { row };
        vm.Initialize(cuts, 6000, Preset, new List<string>(), new List<double> { 6000 });
        return vm;
    }

    [Fact]
    public void SinglePartExactlyFillingUsableLength_IsNotError()
    {
        // 6000 - 10 (TrimStart) - 10 (TrimEnd) = 5980. Одна деталь на всю длину — валидно.
        var row = new ManualCutRow { BarLength = 6000, Size1 = "5980" };

        var vm = CreateVm(row);

        Assert.False(vm.HasErrorsText, "Одна деталь, заполняющая хлыст до обрезков, не может быть ошибкой.");
    }

    [Fact]
    public void TwoPartsFittingWithSingleCut_IsNotError()
    {
        // 2980 + 2980 + 1 пропил (4) + торцы (20) = 5984 <= 5980? Нет: 5960 + 4 = 5964 <= 5980 — помещается.
        var row = new ManualCutRow { BarLength = 6000, Size1 = "2980", Size2 = "2980" };

        var vm = CreateVm(row);

        Assert.False(vm.HasErrorsText);
    }

    [Fact]
    public void PartsExceedingUsableLength_IsError()
    {
        // 2990 + 2990 + 1 пропил (4) + торцы (20) = 6004 > 6000 — не помещается.
        var row = new ManualCutRow { BarLength = 6000, Size1 = "2990", Size2 = "2990" };

        var vm = CreateVm(row);

        Assert.True(vm.HasErrorsText);
    }

    [Fact]
    public void AvailableSpaceForSinglePart_EqualsFullUsableLength()
    {
        // 6000 - 10 - 10 = 5980. Единственная деталь: пропилов нет, доступно всё 5980.
        // До фикса AvailableSpaceForSize было 5976 (лишний пропил 4мм).
        var row = new ManualCutRow { BarLength = 6000 };

        var vm = CreateVm(row);

        Assert.Equal(5980, row.AvailableSpaceForSize1);
    }

    [Fact]
    public void AvailableSpaceWithOneOtherPart_SubtractsSingleKerf()
    {
        // В колонке 1 введено 2000. Для колонки 2 доступно:
        // 5980 - 2000 - 1*4 (один пропил между деталями) = 3976.
        var row = new ManualCutRow { BarLength = 6000, Size1 = "2000" };

        var vm = CreateVm(row);

        Assert.Equal(3976, row.AvailableSpaceForSize2);
    }
}
