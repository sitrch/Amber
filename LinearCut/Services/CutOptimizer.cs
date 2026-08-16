using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using LinearCut.Models;

namespace LinearCut.Services
{
    /// <summary>
    /// Прогресс оптимизации (для индикатора UI).
    /// </summary>
    public struct OptimizationProgress
    {
        /// <summary>Число уже построенных хлыстов.</summary>
        public int BarsProduced;
        /// <summary>Оценка общего числа хлыстов (для прогресс-бара); 0 — неизвестно.</summary>
        public int BarsEstimated;
        /// <summary>Число сгенерированных паттернов (фаза DFS).</summary>
        public int PatternsGenerated;
        /// <summary>Прошло миллисекунд с начала текущей фазы.</summary>
        public long ElapsedMs;
        /// <summary>Оценка оставшегося времени (мс); 0 — неизвестно.</summary>
        public long EtaMs;
        /// <summary>Человекочитаемая стадия (например, "генерация паттернов").</summary>
        public string Stage;
    }

    /// <summary>
    /// Предоставляет алгоритмы для оптимизации линейного раскроя хлыстов.
    /// Использует "жадный" алгоритм (First Fit Decreasing) для распределения деталей по хлыстам.
    /// </summary>
    public static class CutOptimizer
    {
        /// <summary>
        /// Базовый метод оптимизации раскроя (упрощенный вариант).
        /// </summary>
        /// <param name="parts">Список длин деталей (с учетом ширины реза).</param>
        /// <param name="stocks">Список доступных длин хлыстов.</param>
        /// <param name="reduction">Суммарный торцевой припуск на хлыст.</param>
        /// <param name="cutWidth">Ширина реза (диска).</param>
        /// <returns>Список сгенерированных раскройных карт (хлыстов с деталями).</returns>
        public static List<CutBar> Optimize(List<double> parts, List<double> stocks, double reduction, double cutWidth)
        {
            var results = new List<CutBar>();
            var remainingParts = parts.OrderByDescending(p => p).ToList();

            while (remainingParts.Any())
            {
                double bestStock = stocks.OrderByDescending(x => x).FirstOrDefault(s => (s - reduction) >= remainingParts[0]);
                if (bestStock == 0) { remainingParts.RemoveAt(0); continue; }

                double capacity = bestStock - reduction;
                var currentBarParts = new List<double>();

                if (remainingParts[0] > capacity / 2)
                {
                    currentBarParts.Add(remainingParts[0]);
                    remainingParts.RemoveAt(0);
                }

                for (int i = 0; i < remainingParts.Count; i++)
                {
                    if (remainingParts[i] <= (capacity - currentBarParts.Sum()))
                    {
                        currentBarParts.Add(remainingParts[i]);
                        remainingParts.RemoveAt(i);
                        i--;
                    }
                }

                results.Add(new CutBar
                {
                    StockLength = bestStock,
                    Parts = string.Join(" + ", currentBarParts.Select(p => p - cutWidth)),
                    Remainder = Math.Round(capacity - currentBarParts.Sum(), 2)
                });
            }
            return results;
        }

        /// <summary>
        /// Расширенный метод оптимизации с учетом конечных и бесконечных остатков.
        /// </summary>
        /// <param name="parts">Список длин деталей.</param>
        /// <param name="infiniteStocks">Список доступных длин целых хлыстов (бесконечное кол-во).</param>
        /// <param name="finiteStocks">Список конечных остатков.</param>
        /// <param name="tStart">Торцевой припуск в начале.</param>
        /// <param name="tEnd">Торцевой припуск в конце.</param>
        /// <param name="cWidth">Ширина реза (диска).</param>
        /// <returns>Список сгенерированных раскройных карт.</returns>
        public static List<CutBar> Optimize(List<double> parts, List<double> infiniteStocks, List<double> finiteStocks, double tStart, double tEnd, double cWidth)
        {
            var results = new List<CutBar>();
            var remaining = parts.OrderByDescending(p => p).ToList();
            double reduction = (tStart - cWidth / 2) + (tEnd - cWidth / 2);
            
            var availableFiniteStocks = finiteStocks?.OrderByDescending(x => x).ToList() ?? new List<double>();

            while (remaining.Any())
            {
                double bestS = 0;
                bool useFinite = false;
                int finiteIdx = -1;
                double capacity = 0;

                // Сначала пытаемся использовать конечные остатки (они уже уменьшены на reduction в CuttingService, но для простоты добавим логику)
                // Остатки передаются сюда как реальная длина остатка. Так как это кусок профиля, ему нужны новые припуски? 
                // В текущей логике мы будем относиться к ним как к обычным хлыстам, чтобы не усложнять, но они конечны.
                for (int i = 0; i < availableFiniteStocks.Count; i++)
                {
                    double s = availableFiniteStocks[i];
                    if (s >= remaining[0]) // Остаток уже чистая вместимость (capacity) без припусков
                    {
                        bestS = s;
                        capacity = s; // capacity равна самому остатку
                        useFinite = true;
                        finiteIdx = i;
                        break;
                    }
                }

                if (!useFinite)
                {
                    bestS = infiniteStocks.OrderByDescending(x => x).FirstOrDefault(s => (s - reduction) >= remaining[0]);
                    if (bestS == 0) { remaining.RemoveAt(0); continue; }
                    capacity = bestS - reduction;
                }
                else
                {
                    availableFiniteStocks.RemoveAt(finiteIdx);
                }

                var currentBarParts = new List<double>();

                if (remaining[0] > capacity / 2)
                {
                    currentBarParts.Add(remaining[0]);
                    remaining.RemoveAt(0);
                }

                for (int i = 0; i < remaining.Count; i++)
                {
                    if (remaining[i] <= (capacity - currentBarParts.Sum()))
                    {
                        currentBarParts.Add(remaining[i]);
                        remaining.RemoveAt(i);
                        i--;
                    }
                }

                results.Add(new CutBar
                {
                    StockLength = bestS,
                    Parts = string.Join(" + ", currentBarParts.Select(p => p - cWidth)),
                    Remainder = Math.Round(capacity - currentBarParts.Sum(), 2)
                });
            }
            return results;
        }

        /// <summary>
        /// Перегрузка расширенного метода оптимизации без учета конечных остатков.
        /// </summary>
        public static List<CutBar> Optimize(List<double> parts, List<double> stocks, double tStart, double tEnd, double cWidth)
        {
            return Optimize(parts, stocks, null, tStart, tEnd, cWidth);
        }

        /// <summary>
        /// Детализированная оптимизация раскроя, возвращающая объекты деталей, а не только их длины.
        /// Учитывает конечные остатки.
        /// </summary>
        /// <param name="parts">Список объектов деталей (PartItem).</param>
        /// <param name="infiniteStocks">Список доступных длин целых хлыстов (бесконечное кол-во).</param>
        /// <param name="finiteStocks">Список конечных остатков.</param>
        /// <param name="tStart">Торцевой припуск в начале.</param>
        /// <param name="tEnd">Торцевой припуск в конце.</param>
        /// <param name="cWidth">Ширина реза (диска).</param>
        /// <returns>Список сгенерированных детализированных раскройных карт.</returns>
        public static List<CutBarDetailed> Optimize(List<PartItem> parts, List<double> infiniteStocks, List<double> finiteStocks, double tStart, double tEnd, double cWidth)
        {
            // Конвертируем старый формат finiteStocks в PreFilledBar для обратной совместимости
            var preFilledBars = finiteStocks?.Select(f => new PreFilledBar
            {
                StockLength = f,
                FreeSpace = f,
                ManualParts = new List<double>()
            }).ToList();
            return Optimize(parts, infiniteStocks, preFilledBars, tStart, tEnd, cWidth);
        }

        /// <summary>
        /// Детализированная оптимизация раскроя с поддержкой частично заполнённых хлыстов (ручной раскрой).
        /// </summary>
        /// <param name="parts">Список объектов деталей (PartItem).</param>
        /// <param name="infiniteStocks">Список доступных длин целых хлыстов (бесконечное кол-во).</param>
        /// <param name="preFilledBars">Список частично заполненных хлыстов из ручного раскроя.</param>
        /// <param name="tStart">Торцевой припуск в начале.</param>
        /// <param name="tEnd">Торцевой припуск в конце.</param>
        /// <param name="cWidth">Ширина реза (диска).</param>
        /// <returns>Список сгенерированных детализированных раскройных карт.</returns>
        public static List<CutBarDetailed> Optimize(List<PartItem> parts, List<double> infiniteStocks, List<PreFilledBar> preFilledBars, double tStart, double tEnd, double cWidth)
        {
            var results = new List<CutBarDetailed>();
            var remaining = parts.OrderByDescending(p => p.Length).ToList();
            double reduction = (tStart - cWidth / 2) + (tEnd - cWidth / 2);
            
            var availablePreFilled = preFilledBars?.OrderByDescending(x => x.FreeSpace).ToList() ?? new List<PreFilledBar>();

            while (remaining.Any())
            {
                double bestS = 0;
                bool usePreFilled = false;
                int pfIdx = -1;
                double capacity = 0;
                List<double> manualParts = null;

                // Сначала пытаемся использовать частично заполненные хлысты (ручной раскрой)
                for (int i = 0; i < availablePreFilled.Count; i++)
                {
                    if (availablePreFilled[i].FreeSpace >= remaining[0].Length)
                    {
                        bestS = availablePreFilled[i].StockLength;
                        capacity = availablePreFilled[i].FreeSpace;
                        manualParts = availablePreFilled[i].ManualParts;
                        usePreFilled = true;
                        pfIdx = i;
                        break;
                    }
                }

                if (!usePreFilled)
                {
                    bestS = infiniteStocks.OrderByDescending(x => x).FirstOrDefault(s => (s - reduction) >= remaining[0].Length);
                    if (bestS == 0) { remaining.RemoveAt(0); continue; }
                    capacity = bestS - reduction;
                }
                else
                {
                    availablePreFilled.RemoveAt(pfIdx);
                }

                var currentBarParts = new List<PartItem>();
                double currentUsed = 0;

                if (remaining[0].Length > capacity / 2)
                {
                    currentBarParts.Add(remaining[0]);
                    currentUsed += remaining[0].Length;
                    remaining.RemoveAt(0);
                }

                for (int i = 0; i < remaining.Count; i++)
                {
                    if (remaining[i].Length <= (capacity - currentUsed))
                    {
                        currentBarParts.Add(remaining[i]);
                        currentUsed += remaining[i].Length;
                        remaining.RemoveAt(i);
                        i--;
                    }
                }

                results.Add(new CutBarDetailed
                {
                    StockLength = bestS,
                    Parts = currentBarParts,
                    Remainder = Math.Round(capacity - currentUsed, 2),
                    IsFromManualCut = usePreFilled,
                    ManualParts = usePreFilled ? new List<double>(manualParts) : new List<double>()
                });
            }
            return results;
        }

        // ponytail: диспетчер алгоритмов. Один switch — единственное место выбора.
        // FFD по умолчанию сохраняет поведение всех существующих overload'ов.
        /// <summary>
        /// Диспетчер: маршрутизирует вызов на FFD или перебор паттернов в зависимости от алгоритма пресета.
        /// </summary>
        /// <param name="algorithm">Алгоритм раскроя.</param>
        /// <param name="parts">Детали (длина уже включает CutWidth, как в CuttingService).</param>
        /// <param name="infiniteStocks">Доступные новые хлысты (любое количество).</param>
        /// <param name="preFilledBars">Ручные/остаточные хлысты с уже занятым местом.</param>
        /// <param name="tStart">Припуск в начале.</param>
        /// <param name="tEnd">Припуск в конце.</param>
        /// <param name="cWidth">Толщина реза (пропил).</param>
        /// <param name="progress">Прогресс (необязательно).</param>
        /// <param name="ct">Токен отмены (необязательно).</param>
        public static List<CutBarDetailed> OptimizeDispatch(
            CutAlgorithm algorithm,
            List<PartItem> parts,
            List<double> infiniteStocks,
            List<PreFilledBar> preFilledBars,
            double tStart, double tEnd, double cWidth,
            IProgress<OptimizationProgress> progress = null,
            CancellationToken ct = default)
        {
            if (algorithm == CutAlgorithm.PatternEnumeration)
                return OptimizeByPatterns(parts, infiniteStocks, preFilledBars, tStart, tEnd, cWidth, allowFallback: true, progress, ct);
            if (algorithm == CutAlgorithm.PatternEnumerationStrict)
                return OptimizeByPatterns(parts, infiniteStocks, preFilledBars, tStart, tEnd, cWidth, allowFallback: false, progress, ct);
            return Optimize(parts, infiniteStocks, preFilledBars, tStart, tEnd, cWidth);
        }

        /// <summary>
        /// Перебор допустимых паттернов упаковки + жадное покрытие спроса.
        /// На небольших наборах уникальных длин даёт оптимум, на больших — откатывается на FFD
        /// (когда allowFallback=true и число паттернов превышает cap).
        /// </summary>
        public static List<CutBarDetailed> OptimizeByPatterns(
            List<PartItem> parts,
            List<double> infiniteStocks,
            List<PreFilledBar> preFilledBars,
            double tStart, double tEnd, double cWidth, bool allowFallback,
            IProgress<OptimizationProgress> progress = null,
            CancellationToken ct = default)
        {
            // Нет деталей — отдаём FFD: он корректно обработает пустые preFilled (если есть).
            if (parts == null || parts.Count == 0)
                return Optimize(parts ?? new List<PartItem>(), infiniteStocks, preFilledBars, tStart, tEnd, cWidth);

            // 1) Ручные/остаточные хысты обрабатываем FFD — их мало, важна совместимость с текущим UI.
            //    Остаток пойдёт в перебор паттернов.
            double reduction = (tStart - cWidth / 2) + (tEnd - cWidth / 2);
            var results = new List<CutBarDetailed>();
            var sortedParts = parts.OrderByDescending(p => p.Length).ToList();
            var consumed = new HashSet<PartItem>();
            var availablePreFilled = preFilledBars?.OrderByDescending(x => x.FreeSpace).ToList() ?? new List<PreFilledBar>();

            foreach (var pf in availablePreFilled)
            {
                var barParts = new List<PartItem>();
                double used = 0;
                for (int i = 0; i < sortedParts.Count; i++)
                {
                    if (consumed.Contains(sortedParts[i])) continue;
                    if (used + sortedParts[i].Length > pf.FreeSpace) continue;
                    barParts.Add(sortedParts[i]);
                    consumed.Add(sortedParts[i]);
                    used += sortedParts[i].Length;
                }
                results.Add(new CutBarDetailed
                {
                    StockLength = pf.StockLength,
                    Parts = barParts,
                    Remainder = Math.Round(pf.FreeSpace - used, 2),
                    IsFromManualCut = true,
                    ManualParts = new List<double>(pf.ManualParts)
                });
            }

            var remaining = sortedParts.Where(p => !consumed.Contains(p)).ToList();
            if (remaining.Count == 0)
            {
                progress?.Report(new OptimizationProgress { BarsProduced = results.Count, BarsEstimated = results.Count, Stage = "готово" });
                return results;
            }

            // 2) Группировка по длинам + спрос.
            var byLength = remaining.GroupBy(p => p.Length).OrderByDescending(g => g.Key).ToList();
            var uniqueLengths = byLength.Select(g => g.Key).ToList();
            var demand = byLength.Select(g => g.Count()).ToList();
            var demandItems = byLength.Select(g => g.ToList()).ToList();
            int k = uniqueLengths.Count;

            // 3) Лучший сток = максимальная доступная длина. Иначе FFD.
            var bestStock = infiniteStocks?.OrderByDescending(x => x).FirstOrDefault() ?? 0;
            if (bestStock <= 0)
                return Optimize(remaining, infiniteStocks ?? new List<double>(), (List<PreFilledBar>)null, tStart, tEnd, cWidth);
            double capacity = bestStock - reduction;

            // 4) Генерация паттернов (DFS с приоритетом длинных длин).
            //    Cap защищает от комбинаторного взрыва при allowFallback.
            const int MaxPatternsWithFallback = 5000;
            int maxPatterns = allowFallback ? MaxPatternsWithFallback : int.MaxValue;
            var patterns = new List<int[]>(Math.Min(1000, maxPatterns == int.MaxValue ? 1000 : maxPatterns + 1));
            var current = new int[k];
            bool cancelled = false;
            bool overflowed = false;
            var sw = Stopwatch.StartNew();
            long lastDfsReportMs = 0;
            int genCallCount = 0;

            void Gen(int idx, double used)
            {
                if (cancelled || overflowed) return;
                if (patterns.Count >= maxPatterns) { overflowed = true; return; }
                if ((ct.IsCancellationRequested)) { cancelled = true; return; }

                // ponytail: таймер только раз в 4096 вызовов — накладные расходы ~0, обновление раз в 100мс.
                if ((++genCallCount & 4095) == 0)
                {
                    long ms = sw.ElapsedMilliseconds;
                    if (ms - lastDfsReportMs >= 100)
                    {
                        lastDfsReportMs = ms;
                        progress?.Report(new OptimizationProgress { PatternsGenerated = patterns.Count, ElapsedMs = ms, Stage = "генерация паттернов" });
                    }
                }

                if (idx == k)
                {
                    if (used > 0)
                        patterns.Add((int[])current.Clone());
                    return;
                }

                int maxN = (int)((capacity - used) / uniqueLengths[idx]);
                for (int n = maxN; n >= 0; n--)
                {
                    current[idx] = n;
                    Gen(idx + 1, used + n * uniqueLengths[idx]);
                    if (cancelled || overflowed) return;
                }
            }
            Gen(0, 0);

            if (cancelled)
            {
                ct.ThrowIfCancellationRequested();
            }

            // Превысили cap → откат на FFD (только для allowFallback). Для strict падаем не сюда:
            // overflowed при allowFallback=false невозможен (cap = MaxValue).
            if (overflowed && allowFallback)
            {
                progress?.Report(new OptimizationProgress { Stage = "откат на FFD" });
                return Optimize(remaining, new List<double> { bestStock }, (List<PreFilledBar>)null, tStart, tEnd, cWidth);
            }

            progress?.Report(new OptimizationProgress { BarsProduced = 0, BarsEstimated = EstimateBars(demand, uniqueLengths, capacity), Stage = "раскрой" });

            // 5) Жадное покрытие: на каждой итерации выбираем паттерн с максимальным заполнением,
            //    тай-брейк — паттерн, применимый больше раз (меньше итераций).
            int barsProduced = 0;
            int barsEstimated = EstimateBars(demand, uniqueLengths, capacity);

            // ponytail: ETA по доле потреблённой длины деталей (стабильнее, чем по числу хлыстов:
            // оценка снизу расходится с фактом из-за остатков). Обновляем оценку хлыстов на лету.
            double totalPartLength = 0;
            for (int i = 0; i < k; i++)
                totalPartLength += demand[i] * uniqueLengths[i];
            sw.Restart();

            while (demand.Any(d => d > 0))
            {
                if (ct.IsCancellationRequested)
                    ct.ThrowIfCancellationRequested();

                int[] best = null;
                double bestFill = -1;
                int bestApply = 0;

                foreach (var p in patterns)
                {
                    bool feasible = true;
                    for (int i = 0; i < k; i++)
                        if (p[i] > demand[i]) { feasible = false; break; }
                    if (!feasible) continue;

                    double fill = 0;
                    int apply = int.MaxValue;
                    for (int i = 0; i < k; i++)
                    {
                        if (p[i] == 0) continue;
                        fill += p[i] * uniqueLengths[i];
                        int r = demand[i] / p[i];
                        if (r < apply) apply = r;
                    }
                    if (fill == 0 || apply == 0) continue;

                    if (fill > bestFill || (fill == bestFill && apply > bestApply))
                    {
                        bestFill = fill;
                        bestApply = apply;
                        best = p;
                    }
                }

                if (best == null)
                {
                    // Не нашли — ставим по одной детали. Не должно случиться при наличии single-part паттернов.
                    for (int i = 0; i < k; i++)
                    {
                        while (demand[i] > 0)
                        {
                            var bp = new List<PartItem>();
                            if (demandItems[i].Count > 0)
                            {
                                bp.Add(demandItems[i][demandItems[i].Count - 1]);
                                demandItems[i].RemoveAt(demandItems[i].Count - 1);
                            }
                            demand[i]--;
                            results.Add(new CutBarDetailed
                            {
                                StockLength = bestStock,
                                Parts = bp,
                                Remainder = Math.Round(capacity - (bp.Count > 0 ? bp[0].Length : 0), 2),
                                IsFromManualCut = false,
                                ManualParts = new List<double>()
                            });
                            barsProduced++;
                        }
                    }
                    break;
                }

                for (int t = 0; t < bestApply; t++)
                {
                    var bp = new List<PartItem>();
                    for (int i = 0; i < k; i++)
                    {
                        for (int j = 0; j < best[i]; j++)
                        {
                            if (demandItems[i].Count > 0)
                            {
                                bp.Add(demandItems[i][demandItems[i].Count - 1]);
                                demandItems[i].RemoveAt(demandItems[i].Count - 1);
                            }
                            demand[i]--;
                        }
                    }
                    double used = bp.Sum(p => p.Length);
                    results.Add(new CutBarDetailed
                    {
                        StockLength = bestStock,
                        Parts = bp,
                        Remainder = Math.Round(capacity - used, 2),
                        IsFromManualCut = false,
                        ManualParts = new List<double>()
                    });
                    barsProduced++;
                }

                double remainingPartLength = 0;
                for (int i = 0; i < k; i++)
                    remainingPartLength += demand[i] * uniqueLengths[i];
                double frac = totalPartLength > 0 ? 1.0 - remainingPartLength / totalPartLength : 1.0;
                long elapsedMs = sw.ElapsedMilliseconds;
                long etaMs = frac > 0.02 ? (long)(elapsedMs * (1.0 - frac) / frac) : 0;
                int dynEstimate = barsProduced + EstimateBars(demand, uniqueLengths, capacity);
                progress?.Report(new OptimizationProgress
                {
                    BarsProduced = barsProduced,
                    BarsEstimated = Math.Max(dynEstimate, barsEstimated),
                    ElapsedMs = elapsedMs,
                    EtaMs = etaMs,
                    Stage = "раскрой"
                });
            }

            return results;
        }

        // ponytail: грубая оценка снизу — Σ(длина*спрос) / ёмкость. Только для прогресс-бара.
        private static int EstimateBars(List<int> demand, List<double> uniqueLengths, double capacity)
        {
            double totalLen = 0;
            for (int i = 0; i < demand.Count; i++)
                totalLen += demand[i] * uniqueLengths[i];
            return capacity > 0 ? Math.Max(1, (int)Math.Ceiling(totalLen / capacity)) : 1;
        }
    }
}

