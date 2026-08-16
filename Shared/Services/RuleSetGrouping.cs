using System;
using System.Collections.Generic;
using System.Linq;
using Amber.Shared.Models;

namespace Amber.Shared.Services;

/// <summary>
/// Логика порядка и группировки наборов правил (общий код StageFiller + LinearCut).
/// Владеет списком порядка групп (<see cref="GroupOrder"/>) и мутацией Group/OrderInGroup;
/// хосты сами обновляют свою ObservableCollection, view и персистентность.
/// Методы мутации возвращают "changed" — хост решает, что делать (RefreshView, MarkDirty, автосохранение).
/// </summary>
public sealed class RuleSetGrouping
{
    private readonly Func<IEnumerable<RuleSet>> _items;
    private readonly List<string> _groupOrder = new();

    public RuleSetGrouping(Func<IEnumerable<RuleSet>> items)
    {
        _items = items ?? throw new ArgumentNullException(nameof(items));
    }

    // --- Порядок групп ---

    public IList<string> GroupOrder => _groupOrder;

    // ponytail: keep _groupOrder in sync — collect all level prefixes, drop gone, append new ones
    public void SyncGroupOrder()
    {
        var needed = new HashSet<string>();
        foreach (var rs in _items())
        {
            var g = rs.Group ?? "";
            if (g.Length == 0) { needed.Add(""); continue; }
            var parts = g.Split('/');
            for (int i = 1; i <= parts.Length; i++)
                needed.Add(string.Join("/", parts.Take(i)));
        }
        _groupOrder.RemoveAll(p => !needed.Contains(p));
        foreach (var p in needed.Where(p => !_groupOrder.Contains(p)).OrderBy(p => p))
            _groupOrder.Add(p);
    }

    public int GroupOrderIndex(string g)
    {
        var idx = _groupOrder.IndexOf(g);
        return idx >= 0 ? idx : _groupOrder.Count;
    }

    public List<string> GetGroups()
    {
        SyncGroupOrder();
        return _groupOrder.Where(g => !string.IsNullOrEmpty(g)).ToList();
    }

    public void AddRuleSet(RuleSet rs)
    {
        rs.OrderInGroup = NextOrderInGroup(rs.Group ?? "", _items());
    }

    // --- Path helpers. Group stored as "/"-path; depth limited by RuleSet.MaxGroupDepth. ---

    public static string PathAtLevel(string group, int level)
    {
        var g = group ?? "";
        if (g.Length == 0) return "";
        var parts = g.Split('/');
        if (level >= parts.Length) return g;
        return string.Join("/", parts.Take(level + 1));
    }

    public static string ParentOf(string path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        var idx = path.LastIndexOf('/');
        return idx < 0 ? "" : path[..idx];
    }

    public static int DepthOf(string path)
    {
        if (string.IsNullOrEmpty(path)) return 0;
        return path.Split('/', StringSplitOptions.RemoveEmptyEntries).Length;
    }

    public static int NextOrderInGroup(string group, IEnumerable<RuleSet> ruleSets) =>
        ruleSets.Where(r => (r.Group ?? "") == (group ?? ""))
                .Select(r => r.OrderInGroup)
                .DefaultIfEmpty(-1)
                .Max() + 1;

    // --- Мутации (возвращают true, если что-то изменилось) ---

    public bool AssignGroup(IEnumerable<RuleSet> items, string path)
    {
        path = RuleSet.NormalizeGroup(path);
        var changed = items.Where(i => (i.Group ?? "") != path).ToList();
        if (changed.Count == 0) return false;
        var baseOrder = NextOrderInGroup(path, _items());
        for (int i = 0; i < changed.Count; i++)
        {
            changed[i].Group = path;
            changed[i].OrderInGroup = baseOrder + i;
        }
        return true;
    }

    // ponytail: nested group move. Siblings = groups with same ParentOf, swap within siblings.
    public bool MoveGroups(List<string> groupPaths, int direction)
    {
        SyncGroupOrder();
        var changed = false;
        foreach (var parent in groupPaths.Select(ParentOf).Distinct())
        {
            var siblings = _groupOrder.Where(p => ParentOf(p) == parent).OrderBy(GroupOrderIndex).ToList();
            var movers = groupPaths.Where(p => ParentOf(p) == parent)
                                   .OrderBy(GroupOrderIndex).ToList();
            if (direction > 0) movers.Reverse();
            foreach (var g in movers)
            {
                var idx = siblings.IndexOf(g);
                var newIdx = idx + direction;
                if (newIdx < 0 || newIdx >= siblings.Count) continue;
                if (groupPaths.Contains(siblings[newIdx])) continue;
                var gi = _groupOrder.IndexOf(g);
                var ti = _groupOrder.IndexOf(siblings[newIdx]);
                (_groupOrder[gi], _groupOrder[ti]) = (_groupOrder[ti], _groupOrder[gi]);
                (siblings[idx], siblings[newIdx]) = (siblings[newIdx], siblings[idx]);
                changed = true;
            }
        }
        return changed;
    }

    public bool MoveItems(List<RuleSet> selected, int direction)
    {
        var all = _items().ToList();
        var changed = false;
        foreach (var grp in selected.GroupBy(i => i.Group ?? ""))
        {
            var groupItems = all
                .Where(rs => (rs.Group ?? "") == grp.Key)
                .OrderBy(rs => rs.OrderInGroup)
                .ToList();

            var ordered = direction < 0
                ? grp.OrderBy(i => i.OrderInGroup).ToList()
                : grp.OrderByDescending(i => i.OrderInGroup).ToList();

            foreach (var item in ordered)
            {
                var idx = groupItems.IndexOf(item);
                var newIdx = idx + direction;
                if (newIdx < 0 || newIdx >= groupItems.Count) continue;
                if (selected.Contains(groupItems[newIdx])) continue;
                (item.OrderInGroup, groupItems[newIdx].OrderInGroup) =
                    (groupItems[newIdx].OrderInGroup, item.OrderInGroup);
                (groupItems[idx], groupItems[newIdx]) = (groupItems[newIdx], groupItems[idx]);
                changed = true;
            }
        }
        return changed;
    }

    public bool ReparentGroup(string sourcePath, string targetParentPath)
    {
        SyncGroupOrder();
        var allGroups = _items().Select(rs => rs.Group ?? "").Distinct();
        if (!CanReparent(sourcePath, targetParentPath, allGroups)) return false;
        var leaf = sourcePath[(sourcePath.LastIndexOf('/') + 1)..];
        var newSrcPath = RuleSet.NormalizeGroup(
            string.IsNullOrEmpty(targetParentPath) ? leaf : targetParentPath + "/" + leaf);
        var oldPrefix = sourcePath + "/";
        foreach (var rs in _items())
        {
            var g = rs.Group ?? "";
            if (g == sourcePath) rs.Group = newSrcPath;
            else if (g.StartsWith(oldPrefix, StringComparison.Ordinal))
                rs.Group = newSrcPath + g[sourcePath.Length..];
        }
        return true;
    }

    // ponytail: can source move under targetParent? rejects cycles + depth overflow (> MaxGroupDepth).
    public static bool CanReparent(string sourcePath, string targetParentPath, IEnumerable<string> allGroups)
    {
        if (string.IsNullOrEmpty(sourcePath) || sourcePath == targetParentPath) return false;
        if (targetParentPath == sourcePath ||
            targetParentPath.StartsWith(sourcePath + "/", StringComparison.Ordinal))
            return false;
        var newSrcDepth = DepthOf(targetParentPath) + 1;
        int maxChildDepth = 0;
        foreach (var g in allGroups)
        {
            if (g == null) continue;
            if (g == sourcePath || g.StartsWith(sourcePath + "/", StringComparison.Ordinal))
                maxChildDepth = System.Math.Max(maxChildDepth, DepthOf(g) - DepthOf(sourcePath));
        }
        return newSrcDepth + maxChildDepth <= RuleSet.MaxGroupDepth;
    }

    // Сравнение для CollectionView.CustomSort: по префиксам уровня, затем OrderInGroup.
    public System.Collections.IComparer CreateComparer() => new RuleSetComparer(this);

    private sealed class RuleSetComparer(RuleSetGrouping g) : System.Collections.IComparer
    {
        public int Compare(object x, object y)
        {
            if (x is not RuleSet a || y is not RuleSet b) return 0;
            for (int lvl = 0; lvl < RuleSet.MaxGroupDepth; lvl++)
            {
                var pa = PathAtLevel(a.Group, lvl);
                var pb = PathAtLevel(b.Group, lvl);
                if (pa == pb) continue;
                return g.GroupOrderIndex(pa).CompareTo(g.GroupOrderIndex(pb));
            }
            return a.OrderInGroup.CompareTo(b.OrderInGroup);
        }
    }
}
