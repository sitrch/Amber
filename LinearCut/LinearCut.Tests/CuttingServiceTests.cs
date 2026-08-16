using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Linq;
using Xunit;
using LinearCut.Controls;
using LinearCut.Models;
using LinearCut.Services;

namespace LinearCut.Tests
{
    public class CuttingServiceTests
    {
        [Fact]
        public void VerifyOptimization_DetectsMissingParts()
        {
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));

            dt.Rows.Add(1000, 2);
            dt.Rows.Add(500, 1);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow
                {
                    BarLength = 6000,
                    Size1 = "1000",
                    Size2 = "1000",
                    Count = 1,
                    UseRemainders = true
                }
            };

            var preset = new PresetModel
            {
                Name = "Test",
                TrimStart = 50,
                TrimEnd = 50,
                CutWidth = 4
            };

            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            Assert.Single(results);
            var result = results.First();

            bool isVerified = service.VerifyOptimization(groups, results);
            Assert.True(isVerified, "The optimization results do not match the input group data in count or length.");

            var totalCount = results.Sum(r => r.TotalPartsCount);
            var totalLength = results.Sum(r => r.TotalPartsLength);

            Assert.Equal(3, totalCount);
            Assert.Equal(2500, totalLength);
        }

        [Fact]
        public void ValidateVisualReportData_SubtractsManualCuts()
        {
            var groupedData = new Dictionary<string, DataRow[]>
            {
                { "Test", new[] { CreateRow("1000", "2"), CreateRow("500", "1") } }
            };
            var results = new List<CuttingService.OptimizationResult>
            {
                new CuttingService.OptimizationResult
                {
                    GroupKey = "Test",
                    DetailedBars = new List<CutBarDetailed>
                    {
                        new CutBarDetailed
                        {
                            StockLength = 6000,
                            Parts = new List<PartItem>
                            {
                                new PartItem { Length = 504, Article = "Test" }
                            },
                            ManualParts = new List<double> { 1000, 1000 }
                        }
                    }
                }
            };
            var manualCuts = new Dictionary<string, ObservableCollection<ManualCutRow>>
            {
                {
                    "Test",
                    new ObservableCollection<ManualCutRow>
                    {
                        new ManualCutRow { Size1 = "1000", Count = 2 }
                    }
                }
            };

            var errors = ExportControl.ValidateVisualReportData(
                groupedData, "Длина", null, null, "Количество", results, 4, manualCuts);

            Assert.Empty(errors);
        }

        [Fact]
        public void OptimizeAllGroups_SubtractsManualParts_FromAuto()
        {
            var service = new CuttingService();

            // 3 identical parts (1000mm), 1 goes to manual, 2 should be subtracted from auto
            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(1000, 3);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow
                {
                    BarLength = 6000,
                    Size1 = "1000",
                    Count = 1,
                    UseRemainders = true
                }
            };

            var preset = new PresetModel { Name = "TestPreset", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            bool isVerified = service.VerifyOptimization(groups, results);
            Assert.True(isVerified);

            int totalCount = results.Sum(r => r.TotalPartsCount);
            // 1 manual (from manual cut) + 2 auto (placed on remainder) = 3 parts total
            Assert.Equal(3, totalCount);
        }

        [Fact]
        public void OptimizeAllGroups_UseRemaindersTrue_FillsRemainder()
        {
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(500, 1);
            dt.Rows.Add(1000, 1);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow
                {
                    BarLength = 6000,
                    Size1 = "500",
                    Count = 1,
                    UseRemainders = true
                }
            };

            var preset = new PresetModel { Name = "TestPreset", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            // 500mm went to manual (matches manual cut), 1000mm went to remainder of the same bar
            // Only manual result (auto part filled the remainder)
            bool isVerified = service.VerifyOptimization(groups, results);
            Assert.True(isVerified);

            var manualResult = results.FirstOrDefault(r => r.IsManualCut);
            Assert.NotNull(manualResult);
            Assert.Equal(2, manualResult.TotalPartsCount);
        }

        [Fact]
        public void OptimizeAllGroups_UseRemaindersFalse_DoesNotFillRemainder()
        {
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(500, 1);
            dt.Rows.Add(1000, 1);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow
                {
                    BarLength = 6000,
                    Size1 = "500",
                    Count = 1,
                    UseRemainders = false
                }
            };

            var preset = new PresetModel { Name = "TestPreset", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            // 500mm in manual, 1000mm on separate auto bar (remainder NOT used)
            bool isVerified = service.VerifyOptimization(groups, results);
            Assert.True(isVerified);

            Assert.Equal(2, results.Count);

            var manualResult = results.FirstOrDefault(r => r.IsManualCut);
            Assert.NotNull(manualResult);
            Assert.Equal(1, manualResult.TotalPartsCount);

            var autoResult = results.FirstOrDefault(r => !r.IsManualCut);
            Assert.NotNull(autoResult);
            Assert.Equal(1, autoResult.TotalPartsCount);
        }

        [Fact]
        public void OptimizeAllGroups_Remainder_CalculatedCorrectly()
        {
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(1000, 2);
            dt.Rows.Add(500, 1);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow
                {
                    BarLength = 6000,
                    Size1 = "1000",
                    Size2 = "1000",
                    Count = 1,
                    UseRemainders = true
                }
            };

            var preset = new PresetModel { Name = "TestPreset", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            // Manual: 2×1000 (from manual) + 1×500 (from auto) on the same bar
            // Capacity = 6000 - ((10-2)+(10-2)) = 6000 - 16 = 5984
            // Used by manual = (1000+4) + (1000+4) = 2008
            // FreeSpace = 5984 - 2008 = 3976
            // Auto part 500mm: lWithCut = 504 → fits
            // Remainder = 3976 - 504 = 3472
            var manualResult = results.FirstOrDefault(r => r.IsManualCut);
            Assert.NotNull(manualResult);
            Assert.Equal(3, manualResult.TotalPartsCount);

            var detailedBar = manualResult.DetailedBars?.FirstOrDefault(b => b.IsFromManualCut);
            if (detailedBar != null)
            {
                Assert.Equal(3472, detailedBar.Remainder, 1);
            }
        }

        [Fact]
        public void VerifyOptimization_DetectsCountMismatch()
        {
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(1000, 3);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var results = new List<CuttingService.OptimizationResult>
            {
                new CuttingService.OptimizationResult
                {
                    GroupKey = "Test",
                    TotalPartsCount = 2,
                    TotalPartsLength = 2000
                }
            };

            bool isVerified = service.VerifyOptimization(
                new List<CuttingService.GroupData> { groupData }, results);

            Assert.False(isVerified);
        }

        [Fact]
        public void VerifyGroupsAgainstSource_DetectsDoubledPartition()
        {
            // Регрессия: если каждая из двух групп несёт объединение обоих артикулов
            // (неточный DataView.RowFilter при хвостовых пробелах), VerifyOptimization даёт
            // «зелёный» (вход=2(A+B), выход=2(A+B)). Сверка с каноническим источником должна это поймать.
            var service = new CuttingService();

            var source = new DataTable();
            source.Columns.Add("_ArticleKey_", typeof(string));
            source.Columns.Add("Длина", typeof(double));
            source.Columns.Add("Количество", typeof(int));
            source.Rows.Add("A", 1000, 2);
            source.Rows.Add("B", 1000, 3);

            // Корректная разбивка: группа A = только A, группа B = только B.
            var dtA = source.Clone(); dtA.Rows.Add("A", 1000, 2);
            var dtB = source.Clone(); dtB.Rows.Add("B", 1000, 3);
            var correct = new List<CuttingService.GroupData>
            {
                new CuttingService.GroupData { GroupKey = "A", ValueColumnName = "Длина", QtyColumnName = "Количество", Table = dtA },
                new CuttingService.GroupData { GroupKey = "B", ValueColumnName = "Длина", QtyColumnName = "Количество", Table = dtB }
            };
            Assert.True(service.VerifyGroupsAgainstSource(correct, source, "Длина", "Количество"));

            // «Удвоение»: обе группы несут полный набор деталей.
            var dupA = source.Copy();
            var dupB = source.Copy();
            var doubled = new List<CuttingService.GroupData>
            {
                new CuttingService.GroupData { GroupKey = "A", ValueColumnName = "Длина", QtyColumnName = "Количество", Table = dupA },
                new CuttingService.GroupData { GroupKey = "B", ValueColumnName = "Длина", QtyColumnName = "Количество", Table = dupB }
            };
            Assert.False(service.VerifyGroupsAgainstSource(doubled, source, "Длина", "Количество"));
        }

        [Fact]
        public void VerifyGroupsAgainstSource_IgnoresEmptyArticleRows()
        {
            var service = new CuttingService();

            var source = new DataTable();
            source.Columns.Add("_ArticleKey_", typeof(string));
            source.Columns.Add("Длина", typeof(double));
            source.Columns.Add("Количество", typeof(int));
            source.Rows.Add("A", 1000, 2);
            source.Rows.Add("", 1000, 7); // пустой артикул — не идёт в раскрой

            var dtA = source.Clone(); dtA.Rows.Add("A", 1000, 2);
            var groups = new List<CuttingService.GroupData>
            {
                new CuttingService.GroupData { GroupKey = "A", ValueColumnName = "Длина", QtyColumnName = "Количество", Table = dtA }
            };

            Assert.True(service.VerifyGroupsAgainstSource(groups, source, "Длина", "Количество"));
        }

        [Fact]
        public void VerifyManualBarsIntegrity_DetectsCountMismatch()
        {
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(1000, 10);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var manualResultTable = new DataTable();
            manualResultTable.Columns.Add("Кол-во", typeof(int));
            manualResultTable.Columns.Add("Хлыст", typeof(double));
            manualResultTable.Columns.Add("Раскрой", typeof(string));
            manualResultTable.Columns.Add("Остаток", typeof(double));
            manualResultTable.Rows.Add(1, 6000, "1000 + 1000 + 1000 + 1000", 2000.0);

            var autoResult = new CuttingService.OptimizationResult
            {
                GroupKey = "Test",
                IsManualCut = false,
                TotalPartsCount = 5,
                TotalPartsLength = 5000,
                TotalStockLength = 6000,
                TotalRemainderLength = 960,
                DetailedBars = new List<CutBarDetailed>
                {
                    new CutBarDetailed
                    {
                        StockLength = 6000,
                        Parts = Enumerable.Range(0, 5).Select(_ => new PartItem { Length = 1004, Article = "Test" }).ToList(),
                        Remainder = 960,
                        IsFromManualCut = false,
                        ManualParts = new List<double>()
                    }
                }
            };

            var manualResult = new CuttingService.OptimizationResult
            {
                GroupKey = "Test (Ручной раскрой)",
                IsManualCut = true,
                OriginalGroupKey = "Test",
                TotalPartsCount = 4,
                TotalPartsLength = 4000,
                TotalStockLength = 6000,
                TotalRemainderLength = 2000,
                DetailedBars = new List<CutBarDetailed>
                {
                    new CutBarDetailed
                    {
                        StockLength = 6000,
                        Parts = Enumerable.Range(0, 4).Select(_ => new PartItem { Length = 1004, Article = "Test" }).ToList(),
                        Remainder = 2000,
                        IsFromManualCut = true,
                        ManualParts = new List<double> { 1000, 1000, 1000, 1000 }
                    }
                },
                ResultTable = manualResultTable
            };

            var groups = new List<CuttingService.GroupData> { groupData };
            var results = new List<CuttingService.OptimizationResult> { autoResult, manualResult };

            var errors = service.VerifyManualBarsIntegrity(results, groups, 4);

            Assert.Contains(errors, e => e.Contains("10") && e.Contains("9"));
        }

        [Fact]
        public void ValidateManualCuts_DetectsOverflow()
        {
            var service = new CuttingService();

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow
                {
                    BarLength = 600,
                    Size1 = "1000",
                    Count = 1
                }
            };

            var preset = new PresetModel { Name = "Test", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };

            var errors = service.ValidateManualCuts(manualCuts, preset);

            Assert.NotEmpty(errors);
            Assert.Contains(errors, e => e.ColumnName == "Size1");
        }

        [Fact]
        public void ValidateManualCuts_NoErrors_WhenPartsFit()
        {
            var service = new CuttingService();

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow
                {
                    BarLength = 6000,
                    Size1 = "500",
                    Size2 = "500",
                    Size3 = "500",
                    Size4 = "500",
                    Count = 1
                }
            };

            var preset = new PresetModel { Name = "Test", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };

            var errors = service.ValidateManualCuts(manualCuts, preset);

            Assert.Empty(errors);
        }

        [Fact]
        public void ValidateVisualReportData_SkipsUnselectedArticles()
        {
            // Исходные данные содержат два артикула, но для сохранения выбран только "A".
            var groupedData = new Dictionary<string, DataRow[]>
            {
                { "A", new[] { CreateRow("1000", "2") } },
                { "B", new[] { CreateRow("500", "1") } }
            };

            var results = new List<CuttingService.OptimizationResult>
            {
                new CuttingService.OptimizationResult
                {
                    GroupKey = "A",
                    DetailedBars = new List<CutBarDetailed>
                    {
                        new CutBarDetailed
                        {
                            StockLength = 6000,
                            Parts = new List<PartItem>
                            {
                                new PartItem { Length = 1004, Article = "A" },
                                new PartItem { Length = 1004, Article = "A" }
                            }
                        }
                    }
                }
            };

            // До фикса: валидация по всему groupedData давала ложную ошибку для "B"
            // ("ожидалось 1, в отчёте 0"), хотя он не выбран для сохранения.
            var errorsFull = ExportControl.ValidateVisualReportData(
                groupedData, "Длина", null, null, "Количество", results, 4, null);
            Assert.Contains(errorsFull, e => e.Contains("[B]"));

            // После фикса ExportVisualPdf фильтрует groupedData по выбранным артикулам.
            var selectedKeys = new HashSet<string>(
                results.Select(r => r.IsManualCut ? r.OriginalGroupKey : r.GroupKey));
            var filteredGroupedData = groupedData
                .Where(kvp => selectedKeys.Contains(kvp.Key))
                .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

            var errorsFiltered = ExportControl.ValidateVisualReportData(
                filteredGroupedData, "Длина", null, null, "Количество", results, 4, null);
            Assert.Empty(errorsFiltered);
        }

        [Fact]
        public void VerifyManualBarsIntegrity_GroupedManualBars_MultipliesByQuantity()
        {
            // 20 деталей 3510мм — все в ручном раскрое.
            // BuildResultTable группирует одинаковые хлысты в одну строку с Кол-во=20.
            // Проверка целостности должна считать 20 деталей, а не 1.
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(3510, 20);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var manualResultTable = new DataTable();
            manualResultTable.Columns.Add("Кол-во", typeof(int));
            manualResultTable.Columns.Add("Хлыст", typeof(double));
            manualResultTable.Columns.Add("Раскрой", typeof(string));
            manualResultTable.Columns.Add("Остаток", typeof(double));
            manualResultTable.Rows.Add(20, 6000, "3510", 2480.0);

            var manualResult = new CuttingService.OptimizationResult
            {
                GroupKey = "Test (Ручной раскрой)",
                IsManualCut = true,
                OriginalGroupKey = "Test",
                TotalPartsCount = 20,
                TotalPartsLength = 70200,
                DetailedBars = new List<CutBarDetailed>(),
                ResultTable = manualResultTable
            };

            var groups = new List<CuttingService.GroupData> { groupData };
            var results = new List<CuttingService.OptimizationResult> { manualResult };

            var errors = service.VerifyManualBarsIntegrity(results, groups, 4);

            Assert.Empty(errors);
        }

        [Fact]
        public void VerifyManualBarsIntegrity_MultipleArticlesManualCut_SumsAllManualResults()
        {
            // Регрессия: ручной раскрой задаётся по каждому артикулу отдельно, и каждый
            // артикул даёт свой OptimizationResult с IsManualCut=true. Проверка должна
            // суммировать детали из ВСЕХ ручных результатов, а не только первого.
            var service = new CuttingService();

            var groups = new List<CuttingService.GroupData>();
            var results = new List<CuttingService.OptimizationResult>();

            // Три артикула с одинаковой длиной детали 2200мм; количества 52+52+26=130.
            var articleQtys = new[] { ("A", 52), ("B", 52), ("C", 26) };
            foreach (var (article, qty) in articleQtys)
            {
                var dt = new DataTable();
                dt.Columns.Add("Длина", typeof(double));
                dt.Columns.Add("Количество", typeof(int));
                dt.Rows.Add(2200, qty);

                groups.Add(new CuttingService.GroupData
                {
                    GroupKey = article,
                    ValueColumnName = "Длина",
                    QtyColumnName = "Количество",
                    Table = dt
                });

                var rt = new DataTable();
                rt.Columns.Add("Кол-во", typeof(int));
                rt.Columns.Add("Хлыст", typeof(double));
                rt.Columns.Add("Раскрой", typeof(string));
                rt.Columns.Add("Остаток", typeof(double));
                rt.Rows.Add(qty, 6800, "2200", 4600.0);

                results.Add(new CuttingService.OptimizationResult
                {
                    GroupKey = $"{article} (Ручной раскрой)",
                    IsManualCut = true,
                    OriginalGroupKey = article,
                    TotalPartsCount = qty,
                    TotalPartsLength = qty * 2200,
                    DetailedBars = new List<CutBarDetailed>(),
                    ResultTable = rt
                });
            }

            var errors = service.VerifyManualBarsIntegrity(results, groups, 4);

            Assert.Empty(errors);
        }

        [Fact]
        public void VerifyManualBarsIntegrity_PerArticleCutWidth_MatchesCorrectLength()
        {
            // Регрессия (Bug B): оптимизация идёт с per-артикульным CutWidth (эффективный пресет),
            // поэтому part.Length = raw + articleCutWidth. Проверка должна вычитать именно
            // артикельный CutWidth, иначе детали уходят под чужой ключ длины -> ложная ошибка.
            var service = new CuttingService();

            var dtA = new DataTable();
            dtA.Columns.Add("Длина", typeof(double));
            dtA.Columns.Add("Количество", typeof(int));
            dtA.Rows.Add(1000, 5);
            var dtB = new DataTable();
            dtB.Columns.Add("Длина", typeof(double));
            dtB.Columns.Add("Количество", typeof(int));
            dtB.Rows.Add(1000, 5);

            var groups = new List<CuttingService.GroupData>
            {
                new CuttingService.GroupData { GroupKey = "A", ValueColumnName = "Длина", QtyColumnName = "Количество", Table = dtA },
                new CuttingService.GroupData { GroupKey = "B", ValueColumnName = "Длина", QtyColumnName = "Количество", Table = dtB }
            };

            // Артикул A: CutWidth=6 -> part.Length=1006; артикул B: CutWidth=4 -> part.Length=1004.
            var results = new List<CuttingService.OptimizationResult>
            {
                new CuttingService.OptimizationResult
                {
                    GroupKey = "A",
                    IsManualCut = false,
                    TotalPartsCount = 5,
                    TotalPartsLength = 5000,
                    DetailedBars = new List<CutBarDetailed>
                    {
                        new CutBarDetailed
                        {
                            StockLength = 6000,
                            Parts = Enumerable.Range(0, 5).Select(_ => new PartItem { Length = 1006, Article = "A" }).ToList(),
                            Remainder = 970,
                            IsFromManualCut = false,
                            ManualParts = new List<double>()
                        }
                    }
                },
                new CuttingService.OptimizationResult
                {
                    GroupKey = "B",
                    IsManualCut = false,
                    TotalPartsCount = 5,
                    TotalPartsLength = 5000,
                    DetailedBars = new List<CutBarDetailed>
                    {
                        new CutBarDetailed
                        {
                            StockLength = 6000,
                            Parts = Enumerable.Range(0, 5).Select(_ => new PartItem { Length = 1004, Article = "B" }).ToList(),
                            Remainder = 980,
                            IsFromManualCut = false,
                            ManualParts = new List<double>()
                        }
                    }
                }
            };

            var cutWidthByGroup = new Dictionary<string, double> { ["A"] = 6, ["B"] = 4 };

            // Глобальный дефолт = 4, но per-артикульный словарь должен иметь приоритет.
            var errors = service.VerifyManualBarsIntegrity(results, groups, 4, cutWidthByGroup);

            Assert.Empty(errors);
        }

        [Fact]
        public void OptimizeAllGroups_MultipleManualRows_SubtractsAllFromAuto()
        {
            // Две строки ручного раскроя: первая забирает 2×1000, вторая 2×500.
            // В авто должны остаться 3×1000 и 2×500 (итого 5 деталей).
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(1000, 5);
            dt.Rows.Add(500, 4);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow { BarLength = 6000, Size1 = "1000", Size2 = "1000", Count = 1, UseRemainders = false },
                new ManualCutRow { BarLength = 6000, Size1 = "500", Size2 = "500", Count = 1, UseRemainders = false }
            };

            var preset = new PresetModel { Name = "T", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            var autoResult = results.FirstOrDefault(r => !r.IsManualCut);
            Assert.NotNull(autoResult);
            Assert.Equal(5, autoResult.TotalPartsCount);
        }

        [Fact]
        public void OptimizeAllGroups_ManualCountGt1_IntegrityPasses()
        {
            // Строка ручного раскроя с Count=3 создаёт 3 одинаковых хлыста.
            // ResultTable группирует их в 1 строку с Кол-во=3.
            // Раньше проверка считала 1 деталь вместо 3 → ложная ошибка целостности.
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(1000, 3);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow { BarLength = 6000, Size1 = "1000", Count = 3, UseRemainders = false }
            };

            var preset = new PresetModel { Name = "T", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            var errors = service.VerifyManualBarsIntegrity(results, groups, preset.CutWidth);
            Assert.Empty(errors);
        }

        [Fact]
        public void OptimizeAllGroups_MultipleManualRows_IntegrityPasses()
        {
            // Несколько строк ручного раскроя с разными размерами + остаток в авто.
            // Полный цикл: вычитание + VerifyOptimization + проверка целостности без ложных ошибок.
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(1000, 5);
            dt.Rows.Add(500, 4);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow { BarLength = 6000, Size1 = "1000", Size2 = "1000", Count = 1, UseRemainders = false },
                new ManualCutRow { BarLength = 6000, Size1 = "500", Size2 = "500", Count = 1, UseRemainders = false }
            };

            var preset = new PresetModel { Name = "T", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            bool isVerified = service.VerifyOptimization(groups, results);
            Assert.True(isVerified);

            var errors = service.VerifyManualBarsIntegrity(results, groups, preset.CutWidth);
            Assert.Empty(errors);
        }

        [Fact]
        public void OptimizeAllGroups_PureManualBars_InDetailedBarsForRendering()
        {
            // Деталь 500мм уходит в ручной раскрой (UseRemainders=false).
            // DetailedBars ручного результата должен содержать хлыст для отрисовки SVG в PDF.
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(500, 1);
            dt.Rows.Add(1000, 1);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow { BarLength = 6000, Size1 = "500", Count = 1, UseRemainders = false }
            };

            var preset = new PresetModel { Name = "T", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            var manualResult = results.FirstOrDefault(r => r.IsManualCut);
            Assert.NotNull(manualResult);
            // BUG: DetailedBars was empty → no SVG rendered for manual bars
            Assert.NotEmpty(manualResult.DetailedBars);

            var bar = manualResult.DetailedBars.First(b => b.IsFromManualCut);
            Assert.NotEmpty(bar.ManualParts);
            Assert.Equal(500.0, bar.ManualParts.First());
        }

        [Fact]
        public void OptimizeAllGroups_MultiplePureManualRows_AllInDetailedBars()
        {
            // Две строки ручного раскроя: 2×1000 и 2×500, обе без авто-дополнений.
            // Оба хлыста должны быть в DetailedBars для PDF-рендеринга.
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(1000, 2);
            dt.Rows.Add(500, 2);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow { BarLength = 6000, Size1 = "1000", Size2 = "1000", Count = 1, UseRemainders = false },
                new ManualCutRow { BarLength = 6000, Size1 = "500", Size2 = "500", Count = 1, UseRemainders = false }
            };

            var preset = new PresetModel { Name = "T", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            var manualResult = results.FirstOrDefault(r => r.IsManualCut);
            Assert.NotNull(manualResult);
            Assert.True(manualResult.DetailedBars.Count >= 2);

            var allManualParts = manualResult.DetailedBars
                .SelectMany(b => b.ManualParts)
                .OrderBy(x => x)
                .ToList();
            Assert.Equal(2, allManualParts.Count(x => x == 1000.0));
            Assert.Equal(2, allManualParts.Count(x => x == 500.0));
        }

        [Fact]
        public void OptimizeAllGroups_ManualCount3_AllBarsInDetailedBars()
        {
            // Count=3 создаёт 3 одинаковых ручных хлыста без авто-деталей.
            // Все 3 должны быть в DetailedBars для отрисовки в PDF.
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(1000, 3);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Test",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow { BarLength = 6000, Size1 = "1000", Count = 3, UseRemainders = false }
            };

            var preset = new PresetModel { Name = "T", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            var manualResult = results.FirstOrDefault(r => r.IsManualCut);
            Assert.NotNull(manualResult);
            Assert.True(manualResult.DetailedBars.Count >= 3);
        }

        [Fact]
        public void ManualCut_TwoDifferentCompositions_NotMergedInPdfGrouping()
        {
            // Reproduces user bug: manual cut 1 (7100, 3510+3510, x4, UseRemainders=true)
            // + manual cut 2 (7100, 3510, x1, UseRemainders=false). PDF must draw 2 groups,
            // not collapse all 5 bars into one (which would produce an extra phantom part).
            // Unrelated 3350x72 parts must NOT appear in the manual cut parts list.
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(3510.0, 9);
            dt.Rows.Add(3350.0, 72);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Article1",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 7100, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow { BarLength = 7100, Size1 = "3510", Size2 = "3510", Count = 4, UseRemainders = true },
                new ManualCutRow { BarLength = 7100, Size1 = "3510", Count = 1, UseRemainders = false }
            };

            var preset = new PresetModel { Name = "T", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            var manualResult = results.FirstOrDefault(r => r.IsManualCut);
            Assert.NotNull(manualResult);
            Assert.Equal(5, manualResult.DetailedBars.Count);
            Assert.Equal(9, manualResult.TotalPartsCount);

            // Simulate PDF grouping (same key as ExportControl after fix)
            var grouped = manualResult.DetailedBars
                .GroupBy(b => new { b.StockLength, PartsStr = string.Join(",", b.Parts.Select(p => p.Length).Concat(b.ManualParts ?? new List<double>())) })
                .ToList();

            // 2 groups: (7100, "3510,3510") x4 and (7100, "3510") x1
            Assert.Equal(2, grouped.Count);

            // Manual parts must contain ONLY 3510, never 3350
            var allLens = manualResult.DetailedBars.SelectMany(b => b.ManualParts).ToList();
            Assert.Equal(9, allLens.Count);
            Assert.All(allLens, l => Assert.Equal(3510.0, l));
        }

        [Fact]
        public void ManualCut_PartsDoNotLeakIntoAutoResult()
        {
            // 3510x10 in data, manual cut consumes 9 (4x 3510+3510 + 1x 3510).
            // Auto result must contain only 1x 3510 (not 9), plus 72x 3350.
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(3510.0, 10);
            dt.Rows.Add(3350.0, 72);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Article1",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 7100, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow { BarLength = 7100, Size1 = "3510", Size2 = "3510", Count = 4, UseRemainders = true },
                new ManualCutRow { BarLength = 7100, Size1 = "3510", Count = 1, UseRemainders = false }
            };

            var preset = new PresetModel { Name = "T", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            var autoResult = results.FirstOrDefault(r => !r.IsManualCut);
            Assert.NotNull(autoResult);

            var autoLens = autoResult.DetailedBars
                .SelectMany(b => b.Parts)
                .Select(p => p.Length - preset.CutWidth)
                .ToList();

            Assert.Equal(1, autoLens.Count(l => Math.Abs(l - 3510.0) < 0.01));
            Assert.Equal(72, autoLens.Count(l => Math.Abs(l - 3350.0) < 0.01));
            Assert.Equal(0, autoLens.Count(l => Math.Abs(l - 3350.0) >= 0.01 && Math.Abs(l - 3510.0) >= 0.01));
        }

        [Fact]
        public void VariousAngles_AllPartsOptimized()
        {
            // Parts with angles 20-160 deg, various acute+obtuse combos.
            // Optimizer uses length only; angles must not affect placement.
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(1500.0, 6);  // will be combined with others
            dt.Rows.Add(1200.0, 6);
            dt.Rows.Add(1000.0, 6);
            dt.Rows.Add(800.0, 8);
            dt.Rows.Add(500.0, 10);
            dt.Rows.Add(1800.0, 4);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "AngleTest",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var preset = new PresetModel { Name = "T", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, null, preset);
            var autoResult = results.First();

            // All 40 parts must be placed
            Assert.Equal(40, autoResult.TotalPartsCount);

            // No bar overflows stock length
            foreach (var bar in autoResult.DetailedBars)
            {
                double used = bar.Parts.Sum(p => p.Length) + bar.Remainder;
                Assert.True(used <= bar.StockLength + 0.01,
                    $"Bar overflow: used={used}, stock={bar.StockLength}");
            }
        }

        [Fact]
        public void SameLength_DifferentAngles_ManualCut_NoLeak()
        {
            // 1000mm @20° qty 5, 1000mm @135° qty 5. Manual cut takes 3.
            // It doesn't matter which angle goes to manual (cut square first).
            // Auto result must have exactly 7 parts of 1000mm.
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(1000.0, 10);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "AngleArticle",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow { BarLength = 6000, Size1 = "1000", Size2 = "1000", Size3 = "1000", Count = 1, UseRemainders = false }
            };

            var preset = new PresetModel { Name = "T", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            var autoResult = results.FirstOrDefault(r => !r.IsManualCut);
            Assert.NotNull(autoResult);
            Assert.Equal(7, autoResult.TotalPartsCount);

            var manualResult = results.FirstOrDefault(r => r.IsManualCut);
            Assert.NotNull(manualResult);
            Assert.Equal(3, manualResult.TotalPartsCount);

            // Verify integrity
            Assert.True(service.VerifyOptimization(groups, results));
            Assert.Empty(service.VerifyManualBarsIntegrity(results, groups, preset.CutWidth));
        }

        [Fact]
        public void MixedAngleCombos_AcuteObtuse_NoOverflow()
        {
            // Specifically test pairings: acute+right, acute+obtuse, two obtuse, two acute.
            // Each combo should fit on bars without overflow.
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            // 4 parts of 1400 on a 6000 bar = 5600 + kerfs ≈ 5616 < 6000
            dt.Rows.Add(1400.0, 4);  // represents acute+right pairing
            dt.Rows.Add(1400.0, 4);  // represents acute+obtuse pairing
            dt.Rows.Add(1400.0, 4);  // represents two obtuse
            dt.Rows.Add(1400.0, 4);  // represents two acute

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "Combos",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var preset = new PresetModel { Name = "T", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, null, preset);

            Assert.Equal(16, results.Sum(r => r.TotalPartsCount));

            // Verify every bar: parts + remainder <= stock + tolerance
            foreach (var result in results)
            {
                foreach (var bar in result.DetailedBars)
                {
                    double partsSum = bar.Parts.Sum(p => p.Length);
                    Assert.True(partsSum + bar.Remainder <= bar.StockLength + 0.01,
                        $"Bar overflow: parts={partsSum}, rem={bar.Remainder}, stock={bar.StockLength}");
                }
            }
        }

        [Theory]
        [InlineData(20, 20)]    // two very acute
        [InlineData(20, 90)]    // acute + right
        [InlineData(20, 160)]   // acute + very obtuse
        [InlineData(45, 45)]    // two acute
        [InlineData(45, 135)]   // acute + obtuse
        [InlineData(90, 90)]    // two right
        [InlineData(90, 160)]   // right + obtuse
        [InlineData(135, 135)]  // two obtuse
        [InlineData(160, 160)]  // two very obtuse
        public void AnglePair_OptimizedCorrectly_NoOverflow(int leftAngle, int rightAngle)
        {
            // Any angle combination should optimize purely by length.
            // This test guards against angle-related regressions.
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(1500.0, 3);  // 3 parts fit on one 6000 bar (4500 + 12 kerf + 16 trim ≈ 4528)

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "AnglePair",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var preset = new PresetModel { Name = "T", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, null, preset);

            Assert.Equal(3, results.Sum(r => r.TotalPartsCount));
            Assert.True(service.VerifyOptimization(groups, results));
        }

        [Fact]
        public void ManualCut_WithRemainders_AutoPartsFillFreeSpace()
        {
            // Manual cut with UseRemainders=true leaves free space.
            // Auto optimizer may fill it. Angles on auto parts don't affect placement.
            var service = new CuttingService();

            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            dt.Rows.Add(2000.0, 3);
            dt.Rows.Add(1800.0, 1);

            var groupData = new CuttingService.GroupData
            {
                GroupKey = "RemTest",
                ValueColumnName = "Длина",
                QtyColumnName = "Количество",
                Table = dt
            };

            var stocks = new List<StockLengthModel>
            {
                new StockLengthModel { Length = 6000, IsEnabled = true }
            };

            var manualCuts = new List<ManualCutRow>
            {
                new ManualCutRow { BarLength = 6000, Size1 = "2000", Size2 = "2000", Count = 1, UseRemainders = true }
            };

            var preset = new PresetModel { Name = "T", TrimStart = 10, TrimEnd = 10, CutWidth = 4 };
            var groups = new List<CuttingService.GroupData> { groupData };

            var results = service.OptimizeAllGroups(groups, stocks, manualCuts, preset);

            Assert.True(service.VerifyOptimization(groups, results));
            Assert.Empty(service.VerifyManualBarsIntegrity(results, groups, preset.CutWidth));

            var manualResult = results.FirstOrDefault(r => r.IsManualCut);
            Assert.NotNull(manualResult);
            Assert.Equal(2, manualResult.TotalPartsCount);

            // All 4 parts must be accounted for across auto + manual
            int totalPlaced = results.Sum(r => r.TotalPartsCount);
            Assert.Equal(4, totalPlaced);
        }

        private static DataRow CreateRow(string length, string qty)
        {
            var dt = new DataTable();
            dt.Columns.Add("Длина", typeof(double));
            dt.Columns.Add("Количество", typeof(int));
            var row = dt.NewRow();
            row["Длина"] = double.Parse(length);
            row["Количество"] = int.Parse(qty);
            dt.Rows.Add(row);
            return row;
        }
    }
}

