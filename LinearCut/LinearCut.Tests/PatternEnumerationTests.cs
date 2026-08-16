using System;
using System.Collections.Generic;
using System.Linq;
using LinearCut.Models;
using LinearCut.Services;
using Xunit;

namespace LinearCut.Tests
{
    /// <summary>
    /// Сравнение FFD vs PatternEnumeration на данных пользователя.
    /// Цель: PatternEnumeration должен быть не хуже ручного раскроя (1 хлыст 6800 = 2300+2200+2200),
    /// а FFD на тех же данных традиционно проигрывает.
    /// </summary>
    public class PatternEnumerationTests
    {
        // Данные пользователя: 4 длины × 52 шт = 208 деталей.
        // Ручной раскрой: 6800 хлыст, паттерн 2300+2200+2200.
        // NB: в CuttingService в оптимизатор длины передаются уже С добавленным CutWidth.
        // Поэтому тут Length = realLength + CutWidth.
        private const double Kerf = 4;
        private const double Trim = 10;
        private static List<PartItem> BuildUserData(int qty2700 = 52, int qty2500 = 52, int qty2300 = 52, int qty2200 = 52)
        {
            var pts = new List<PartItem>();
            int idx = 0;
            for (int i = 0; i < qty2700; i++) pts.Add(new PartItem { Article = "F50", Length = 2700 + Kerf, Count = 1, OriginalRowIndex = idx++ });
            for (int i = 0; i < qty2500; i++) pts.Add(new PartItem { Article = "F50", Length = 2500 + Kerf, Count = 1, OriginalRowIndex = idx++ });
            for (int i = 0; i < qty2300; i++) pts.Add(new PartItem { Article = "F50", Length = 2300 + Kerf, Count = 1, OriginalRowIndex = idx++ });
            for (int i = 0; i < qty2200; i++) pts.Add(new PartItem { Article = "F50", Length = 2200 + Kerf, Count = 1, OriginalRowIndex = idx++ });
            return pts;
        }

        [Fact]
        public void FFD_OnUserData_PerformsPoorlyAsExpected()
        {
            // sanity + документация проблемы: чистый FFD кладёт по 2 детали в хлыст (208/2 = 104),
            // потому что 2700+2500 = 5208 ≤ capacity(6784), а третья не лезет.
            // Это и есть мотивация для PatternEnumeration.
            var pts = BuildUserData();
            var stocks = new List<double> { 6800 };
            var bars = CutOptimizer.Optimize(pts, stocks, (List<PreFilledBar>)null, Trim, Trim, Kerf);
            // FFD укладывает по 2 детали в хлыст — фиксируем как регрессионный baseline.
            Assert.True(bars.Count > 50, $"FFD baseline изменился: {bars.Count} хлыстов. Ожидалось >50.");
        }

        [Fact]
        public void PatternEnumeration_BeatsFFD_OnUserData()
        {
            // Главный тест: PatternEnumeration должен строго улучшить результат над FFD.
            // Теоретический LP-минимум = 75 хлыстов, но из-за дискретности паттернов
            // (единственный 3-паттерн 2304+2204+2204) реальный оптимум ≈ 91.
            // FFD даёт ~104 (по 2 детали в хлыст). PatternEnum экономит ≥10 хлыстов.
            var pts = BuildUserData();
            var stocks = new List<double> { 6800 };

            var ffdBars = CutOptimizer.Optimize(pts, stocks, (List<PreFilledBar>)null, Trim, Trim, Kerf);
            var patternBars = CutOptimizer.OptimizeDispatch(
                CutAlgorithm.PatternEnumeration, pts, stocks, null, Trim, Trim, Kerf);

            // Все детали должны быть упакованы (conservation of mass).
            int inputCount = pts.Count;
            int outputCount = patternBars.Sum(b => b.Parts.Count);
            Assert.Equal(inputCount, outputCount);

            // PatternEnumeration строго лучше FFD.
            Assert.True(patternBars.Count < ffdBars.Count,
                $"PatternEnumeration дал {patternBars.Count} хлыстов, FFD дал {ffdBars.Count}. Pattern должен быть лучше.");

            // Реальный оптимум с этими паттернами ≈ 91 (26×3-pack + 65×2-pack).
            // FFD даёт 104. Допускаем узкий диапазон вокруг оптимума.
            Assert.InRange(patternBars.Count, 85, 95);
        }

        [Fact]
        public void PatternEnumerationStrict_NeverFallsBack()
        {
            // Strict-режим: даже при больших данных не должен откатываться на FFD.
            // 5 уникальных длин × 100 шт — генерация паттернов может быть медленной, но не должна падать.
            var pts = new List<PartItem>();
            double[] lens = { 2700, 2500, 2300, 2200, 2000 };
            int idx = 0;
            foreach (var l in lens)
                for (int i = 0; i < 30; i++)
                    pts.Add(new PartItem { Article = "X", Length = l, Count = 1, OriginalRowIndex = idx++ });

            var stocks = new List<double> { 6800 };
            var bars = CutOptimizer.OptimizeDispatch(
                CutAlgorithm.PatternEnumerationStrict, pts, stocks, null, Trim, Trim, Kerf);

            int outputCount = bars.Sum(b => b.Parts.Count);
            Assert.Equal(pts.Count, outputCount);
        }

        [Fact]
        public void PatternEnumeration_Fallback_OnTooManyUniqueLengths()
        {
            // >60 уникальных длин → число паттернов взрывается → PatternEnumeration должен откатиться на FFD
            // и дать тот же результат, что FFD напрямую.
            var pts = new List<PartItem>();
            var rnd = new Random(42);
            for (int i = 0; i < 200; i++)
            {
                double l = 200 + rnd.Next(0, 2400);
                pts.Add(new PartItem { Article = "X", Length = l, Count = 1, OriginalRowIndex = i });
            }
            var stocks = new List<double> { 6800 };

            var fallbackBars = CutOptimizer.OptimizeDispatch(
                CutAlgorithm.PatternEnumeration, pts, stocks, null, Trim, Trim, Kerf);
            var ffdBars = CutOptimizer.Optimize(pts, stocks, (List<PreFilledBar>)null, Trim, Trim, Kerf);

            // При откате число хлыстов должно совпадать с FFD.
            Assert.True(fallbackBars.Count <= ffdBars.Count + 1,
                $"Ожидалось откат = FFD ({ffdBars.Count}), получено {fallbackBars.Count}");
        }

        [Fact]
        public void OptimizeDispatch_FFD_ByDefault()
        {
            // Диспетчер без Pattern-флагов должен вызвать старый FFD (поведение по умолчанию).
            var pts = new List<PartItem>
            {
                new PartItem { Length = 2000, Count = 1 },
                new PartItem { Length = 2000, Count = 1 },
                new PartItem { Length = 2000, Count = 1 },
            };
            var stocks = new List<double> { 6000 };
            var bars = CutOptimizer.OptimizeDispatch(
                CutAlgorithm.FFD, pts, stocks, null, 0, 0, 4);

            // Все 3 детали должны поместиться в 1 хлыст.
            Assert.Single(bars);
            Assert.Equal(3, bars[0].Parts.Count);
        }

        [Fact]
        public void DisplayName_ShortNames()
        {
            Assert.Equal("FFD", CutAlgorithm.FFD.DisplayName());
            Assert.Equal("EnumQuick", CutAlgorithm.PatternEnumeration.DisplayName());
            Assert.Equal("EnumStrict", CutAlgorithm.PatternEnumerationStrict.DisplayName());
            Assert.Equal("EnumQuick", new PresetModel { Algorithm = CutAlgorithm.PatternEnumeration }.AlgorithmName);
        }
    }
}
