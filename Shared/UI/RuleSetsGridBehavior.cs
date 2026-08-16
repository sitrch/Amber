using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Amber.Shared.Models;
using Amber.Shared.Services;

namespace Amber.Shared.UI;

/// <summary>
/// Поведение таблицы наборов правил (общий код StageFiller + LinearCut):
/// drag&drop строк и ветвей, автопрокрутка при перетаскивании, подавление
/// прокрутки при клике, горизонтальный align-left, выделение ветвей.
/// Хосты вешают XAML-хендлеры и форвардят сюда (методы OnGroupHeader* / OnRuleSetsGrid*),
/// либо просто вызывают <see cref="Attach"/>. Бизнес-действия (AssignGroup/ReparentGroup/
/// CanReparent) задаются колбэками; порядок групп — через RuleSetGrouping.
/// </summary>
public sealed class RuleSetsGridBehavior : IDisposable
{
    // Автопрокрутка при перетаскивании: невидимая зона вокруг таблицы, полоса AutoScrollEdge,
    // поделённая на 3 равные трети. Скорость — число строк за номинальный такт AutoScrollMs (20 мс):
    // внутренняя → InnerRows, средняя → MiddleRows, внешняя → OuterRows.
    private const double AutoScrollEdge = 40;
    private const int AutoScrollMs = 20;
    private const int InnerRows = 1;
    private const int MiddleRows = 3;
    private const int OuterRows = 7;

    private const double DragThreshold = 3.0;

    private readonly DataGrid _grid;
    private readonly DispatcherTimer _clickScrollSuppress = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer _groupHoverExpand = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly ScrollChangedEventHandler _scrollChangedHandler;

    private readonly HashSet<string> _selectedGroups = new();
    private readonly Dictionary<string, Border> _groupHeaderBorders = new();

    private Window _window;
    private bool _attached;
    private bool _isDragging;
    private Point? _dragStart;
    private bool _suppressRowScroll;
    private bool _restoreScroll;
    private bool _alignLeftEdge;
    private double _clickScrollOffset;
    private DateTime _lastAutoScroll = DateTime.UtcNow;
    private Border _hoverExpandBorder;

    public Brush SelectedGroupBrush { get; set; } = new SolidColorBrush(Color.FromRgb(0xCA, 0xE5, 0xFF));
    public Brush GroupHeaderBrush { get; set; } = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0));

    // --- Колбэки (задаются хостом) ---

    public Func<IEnumerable<RuleSet>> SelectedItems { get; set; }
    public Func<IEnumerable<string>> AllGroups { get; set; }
    public Func<string, string, IEnumerable<string>, bool> CanReparent { get; set; } = RuleSetGrouping.CanReparent;
    public Action<List<RuleSet>, string> AssignGroup { get; set; }
    public Action<string, string> ReparentGroup { get; set; }

    public int SelectedGroupsCount => _selectedGroups.Count;
    public IReadOnlyCollection<string> SelectedGroups => _selectedGroups;

    public RuleSetsGridBehavior(DataGrid grid)
    {
        _grid = grid ?? throw new ArgumentNullException(nameof(grid));
        _scrollChangedHandler = OnRuleSetsScrollChanged;
        _clickScrollSuppress.Tick += OnClickScrollSuppressTick;
        _groupHoverExpand.Tick += OnGroupHoverExpandTick;
        SelectedItems = () => _grid.SelectedItems.Cast<RuleSet>().ToList();
    }

    public void Attach(Window window)
    {
        if (window == null || ReferenceEquals(window, _window)) return;
        if (_attached) Detach();
        _window = window;
        _attached = true;

        _grid.SelectionChanged += OnRuleSetsSelectionChanged;
        _grid.RequestBringIntoView += OnRuleSetsRequestBringIntoView;
        _grid.PreviewMouseLeftButtonUp += OnRuleSetsGridPreviewLeftUp;
        _grid.AddHandler(ScrollViewer.ScrollChangedEvent, _scrollChangedHandler);

        // без AllowDrop на окне OLE не поднимает drag-события вне AllowDrop-элементов
        window.AllowDrop = true;
        window.PreviewDragOver += OnDragPreviewDragOver;
        DragDrop.AddQueryContinueDragHandler(window, OnQueryContinueDrag);
    }

    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _grid.SelectionChanged -= OnRuleSetsSelectionChanged;
        _grid.RequestBringIntoView -= OnRuleSetsRequestBringIntoView;
        _grid.PreviewMouseLeftButtonUp -= OnRuleSetsGridPreviewLeftUp;
        _grid.RemoveHandler(ScrollViewer.ScrollChangedEvent, _scrollChangedHandler);
        _window.PreviewDragOver -= OnDragPreviewDragOver;
        DragDrop.RemoveQueryContinueDragHandler(_window, OnQueryContinueDrag);
        _clickScrollSuppress.Stop();
        _groupHoverExpand.Stop();
        _window = null;
    }

    public void Dispose() => Detach();

    // --- Клик по строке не должен центрировать её (WPF BringIntoView) ---

    public void OnRuleSetsRequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        if (_suppressRowScroll)
            e.Handled = true;
    }

    private void OnClickScrollSuppressTick(object sender, EventArgs e)
    {
        _clickScrollSuppress.Stop();
        _suppressRowScroll = false;
    }

    // ponytail: флаг потребляется однократно при первом же ScrollChanged;
    // это закрывает и клик по строке, и залипание при драге бегунка.
    private void OnRuleSetsScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.HorizontalChange == 0) return;
        var wasAlign = _alignLeftEdge;
        _alignLeftEdge = false;
        if (!wasAlign) return;
        var sv = FindDescendant<ScrollViewer>(_grid);
        if (sv != null && sv.HorizontalOffset > 0)
            sv.ScrollToHorizontalOffset(0);
    }

    public void OnRuleSetsGridPreviewLeftDown(object sender, MouseButtonEventArgs e)
    {
        // ponytail: клик по скроллбару (thumb/стрелки/track) не должен запускать
        // ни подавление bring-into-view, ни восстановление скролла после клика,
        // ни перетаскивание строк — иначе thumb дёргается обратно или вообще
        // перехватывается DragDrop.DoDragDrop. ScrollBar живёт в визуальном дереве
        // DataGrid, поэтому preview-события доходят и сюда.
        if (FindAncestor<ScrollBar>(e.OriginalSource as DependencyObject) != null)
        {
            _dragStart = null;
            _restoreScroll = false;
            return;
        }
        _dragStart = e.GetPosition(null);
        _alignLeftEdge = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject) != null;
        // Подавляем bring-into-view при клике и запоминаем позицию скролла,
        // чтобы вернуть её после клика (скролл не должен центрировать строку).
        _suppressRowScroll = true;
        _clickScrollSuppress.Stop();
        _clickScrollSuppress.Start();
        var sv = FindDescendant<ScrollViewer>(_grid);
        _clickScrollOffset = sv?.VerticalOffset ?? 0;
        _restoreScroll = true;
    }

    // Подстраховка: если скролл всё же сместился при клике (путь мимо RequestBringIntoView),
    // возвращаем позицию после завершения обработки клика.
    public void OnRuleSetsGridPreviewLeftUp(object sender, MouseButtonEventArgs e)
    {
        _alignLeftEdge = false;
        if (!_restoreScroll) return;
        var sv = FindDescendant<ScrollViewer>(_grid);
        if (sv == null) return;
        var target = _clickScrollOffset;
        _grid.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_restoreScroll && sv.VerticalOffset != target)
                sv.ScrollToVerticalOffset(target);
        }), DispatcherPriority.ContextIdle);
    }

    // --- Перетаскивание строк ---

    public void OnRuleSetsGridMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragStart is not Point start) return;
        var pos = e.GetPosition(null);
        if (System.Math.Abs(pos.X - start.X) < DragThreshold &&
            System.Math.Abs(pos.Y - start.Y) < DragThreshold) return;
        var selected = (SelectedItems?.Invoke() ?? Enumerable.Empty<RuleSet>()).ToList();
        if (selected.Count == 0) return;
        _dragStart = null;
        _restoreScroll = false;
        var data = new DataObject();
        data.SetData("RuleSets", selected);
        StartDrag(data, _grid);
    }

    // --- Выделение ветвей ---

    public void OnGroupHeaderClick(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        if (sender is not Border border) return;
        if (IsArrowSource(e.OriginalSource as DependencyObject)) return;
        var path = GetGroupPath(border);

        e.Handled = true;

        _grid.SelectedItems.Clear();

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (!_selectedGroups.Remove(path))
                _selectedGroups.Add(path);
        }
        else
        {
            _selectedGroups.Clear();
            _selectedGroups.Add(path);
        }

        UpdateGroupVisuals();
    }

    public void OnRuleSetsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0 && _selectedGroups.Count > 0)
        {
            _selectedGroups.Clear();
            UpdateGroupVisuals();
        }
    }

    public void OnGroupHeaderBorderLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Border border) return;
        var path = GetGroupPath(border);
        _groupHeaderBorders[path] = border;
        border.Background = _selectedGroups.Contains(path) ? SelectedGroupBrush : GroupHeaderBrush;
        border.Unloaded += OnGroupHeaderBorderUnloaded;
    }

    public void OnGroupHeaderBorderUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Border border) return;
        var path = GetGroupPath(border);
        _groupHeaderBorders.Remove(path);
        border.Unloaded -= OnGroupHeaderBorderUnloaded;
    }

    private void UpdateGroupVisuals()
    {
        foreach (var (path, border) in _groupHeaderBorders)
            if (border != null)
                border.Background = _selectedGroups.Contains(path) ? SelectedGroupBrush : GroupHeaderBrush;
    }

    // --- Drag&drop ветвей ---

    public void OnGroupHeaderMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not Border border) return;
        if (e.LeftButton != MouseButtonState.Pressed || _dragStart is not Point start) return;
        var pos = e.GetPosition(null);
        if (System.Math.Abs(pos.X - start.X) < DragThreshold &&
            System.Math.Abs(pos.Y - start.Y) < DragThreshold) return;
        var path = GetGroupPath(border);
        if (string.IsNullOrEmpty(path)) return;
        _dragStart = null;
        var data = new DataObject();
        data.SetData("GroupPath", path);
        StartDrag(data, border);
    }

    public void OnGroupHeaderDragEnter(object sender, DragEventArgs e) => HandleDragOver(sender, e);
    public void OnGroupHeaderDragOver(object sender, DragEventArgs e) => HandleDragOver(sender, e);

    public void OnGroupHeaderDragLeave(object sender, DragEventArgs e)
    {
        if (ReferenceEquals(sender, _hoverExpandBorder))
        {
            _groupHoverExpand.Stop();
            _hoverExpandBorder = null;
        }
    }

    private void HandleDragOver(object sender, DragEventArgs e)
    {
        if (sender is not Border border || e.Data is null) { e.Effects = DragDropEffects.None; return; }
        // Задержка курсора на заголовке ветки (600 мс) → авторазворачивание.
        if (!ReferenceEquals(_hoverExpandBorder, border))
        {
            _hoverExpandBorder = border;
            _groupHoverExpand.Stop();
            _groupHoverExpand.Start();
        }
        var targetPath = GetGroupPath(border);
        if (e.Data.GetDataPresent("GroupPath"))
        {
            var src = (string)e.Data.GetData("GroupPath");
            var allGroups = AllGroups?.Invoke() ?? Enumerable.Empty<string>();
            e.Effects = CanReparent(src, targetPath, allGroups)
                ? DragDropEffects.Move : DragDropEffects.None;
        }
        else if (e.Data.GetDataPresent("RuleSets"))
        {
            e.Effects = DragDropEffects.Move;
        }
        else e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    public void OnGroupHeaderDrop(object sender, DragEventArgs e)
    {
        if (sender is not Border border || e.Data is null) return;
        var targetPath = GetGroupPath(border);
        if (e.Data.GetDataPresent("GroupPath"))
        {
            var src = (string)e.Data.GetData("GroupPath");
            ReparentGroup?.Invoke(src, targetPath);
            _selectedGroups.Clear();
            UpdateGroupVisuals();
        }
        else if (e.Data.GetDataPresent("RuleSets"))
        {
            var rows = e.Data.GetData("RuleSets") as List<RuleSet>;
            if (rows != null && rows.Count > 0)
                AssignGroup?.Invoke(rows, targetPath);
        }
        e.Handled = true;
    }

    private void StartDrag(DataObject data, DependencyObject source)
    {
        _isDragging = true;
        _lastAutoScroll = DateTime.UtcNow;
        _restoreScroll = false;
        try { DragDrop.DoDragDrop(source, data, DragDropEffects.Move); }
        finally
        {
            _isDragging = false;
            _groupHoverExpand.Stop();
            _hoverExpandBorder = null;
        }
    }

    // Авторазворачивание ветки при задержке курсора на её заголовке во время
    // перетаскивания: таймер сбрасывается при каждом движении мыши над заголовком,
    // поэтому разворачивается только та ветка, где курсор постоял неподвижно.
    private void OnGroupHoverExpandTick(object sender, EventArgs e)
    {
        _groupHoverExpand.Stop();
        var border = _hoverExpandBorder;
        _hoverExpandBorder = null;
        if (border == null) return;
        if (FindAncestor<Expander>(border) is not Expander exp || IsSentinelGroup(exp)) return;
        if (!exp.IsExpanded) exp.IsExpanded = true;
    }

    // --- Автопрокрутка при перетаскивании ---

    // DispatcherTimer в модальном цикле DoDragDrop не тикает, поэтому драйверов два:
    // - PreviewDragOver на окне — скролл при каждом движении мыши (и за пределами таблицы);
    // - DragDrop.QueryContinueDrag — OLE периодически (~100 мс) опрашивает drop source даже
    //   без движения мыши, поэтому удержание курсора у края продолжает скролл; число строк
    //   корректируется по прошедшему времени, чтобы держать номинальный темп.
    private void OnDragPreviewDragOver(object sender, DragEventArgs e)
    {
        if (_isDragging)
            AutoScroll(e.GetPosition(_grid));
    }

    private void OnQueryContinueDrag(object sender, QueryContinueDragEventArgs e)
    {
        if (!_isDragging) return;
        var rows = ZoneRows(Mouse.GetPosition(_grid), out var up);
        if (rows == 0) { _lastAutoScroll = DateTime.UtcNow; return; }
        var elapsed = (DateTime.UtcNow - _lastAutoScroll).TotalMilliseconds;
        if (elapsed < AutoScrollMs) return;
        var n = System.Math.Clamp((int)System.Math.Round(elapsed / AutoScrollMs), 1, 10);
        _lastAutoScroll = DateTime.UtcNow;
        ScrollRows(up, rows * n);
    }

    private void AutoScroll(Point p)
    {
        var rows = ZoneRows(p, out var up);
        if (rows == 0) { _lastAutoScroll = DateTime.UtcNow; return; }
        _lastAutoScroll = DateTime.UtcNow;
        ScrollRows(up, rows);
    }

    // Зона под курсором → число строк за такт (0 = вне зон). up = направление прокрутки.
    private int ZoneRows(Point p, out bool up)
    {
        up = false;
        var h = _grid.ActualHeight;
        var third = AutoScrollEdge / 3;
        if (p.Y < 0) // зона над таблицей: средняя и внешняя трети за границей
        {
            var d = -p.Y;
            if (d > 2 * third) return 0;
            up = true;
            return d < third ? MiddleRows : OuterRows;
        }
        if (p.Y <= h) // внутри таблицы: только внутренняя треть у краёв
        {
            if (p.Y < third) { up = true; return InnerRows; }
            if (h - p.Y < third) return InnerRows;
            return 0;
        }
        var dd = p.Y - h; // зона под таблицей
        if (dd > 2 * third) return 0;
        return dd < third ? MiddleRows : OuterRows;
    }

    private void ScrollRows(bool up, int rows)
    {
        var sv = FindDescendant<ScrollViewer>(_grid);
        if (sv == null) return;
        if (up) sv.ScrollToVerticalOffset(System.Math.Max(0, sv.VerticalOffset - rows));
        else sv.ScrollToVerticalOffset(sv.VerticalOffset + rows);
    }

    // --- Визуальное дерево / пути групп ---

    public static T FindAncestor<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null && d is not T)
            d = VisualTreeHelper.GetParent(d);
        return d as T;
    }

    private static T FindDescendant<T>(DependencyObject d) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var child = VisualTreeHelper.GetChild(d, i);
            if (child is T t) return t;
            var found = FindDescendant<T>(child);
            if (found != null) return found;
        }
        return null;
    }

    // ponytail: reconstruct full group path ("A/B/C") by walking GroupItem ancestors.
    public static string GetGroupPath(DependencyObject element)
    {
        var names = new List<string>();
        for (var d = element; d != null; d = VisualTreeHelper.GetParent(d))
        {
            if (d is GroupItem gi && gi.DataContext is CollectionViewGroup cvg)
            {
                var n = cvg.Name as string ?? "";
                if (n == RuleSet.NoGroupSentinel) continue;
                names.Insert(0, n);
            }
        }
        return string.Join("/", names);
    }

    public static bool IsSentinelGroup(Expander exp)
        => exp.DataContext is CollectionViewGroup cvg && (cvg.Name as string) == RuleSet.NoGroupSentinel;

    private static bool IsArrowSource(DependencyObject src)
    {
        for (var d = src; d != null; d = VisualTreeHelper.GetParent(d))
            if (d is ToggleButton) return true;
        return false;
    }
}
