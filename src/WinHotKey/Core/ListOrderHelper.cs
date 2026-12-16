namespace WinHotKey.Core;

public sealed record ReorderResult<T>(IReadOnlyList<T> Items, bool Changed);

/// <summary>
/// F-18 목록 순서 변경(드래그 앤 드롭 및 키보드 Alt+↑/↓ 1칸 이동)의 순수 로직.
/// </summary>
public static class ListOrderHelper
{
    /// <summary>
    /// selectedIndices에 해당하는 항목들의 상대 순서를 유지한 채 insertBeforeIndex(0..items.Count) 위치로 이동합니다.
    /// </summary>
    public static ReorderResult<T> MoveItems<T>(
        IReadOnlyList<T> items,
        IEnumerable<int> selectedIndices,
        int insertBeforeIndex)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(selectedIndices);

        var count = items.Count;
        if (count <= 1)
            return new ReorderResult<T>(items.ToList(), Changed: false);

        var selectedSet = new HashSet<int>();
        foreach (var idx in selectedIndices)
        {
            if (idx >= 0 && idx < count)
                selectedSet.Add(idx);
        }

        if (selectedSet.Count == 0 || selectedSet.Count == count)
            return new ReorderResult<T>(items.ToList(), Changed: false);

        var sortedSelected = selectedSet.OrderBy(i => i).ToList();
        var clampedTarget = Math.Clamp(insertBeforeIndex, 0, count);

        var removedBeforeTarget = 0;
        foreach (var idx in sortedSelected)
        {
            if (idx < clampedTarget)
                removedBeforeTarget++;
        }

        var remainingIndices = new List<int>(count - sortedSelected.Count);
        for (var i = 0; i < count; i++)
        {
            if (!selectedSet.Contains(i))
                remainingIndices.Add(i);
        }

        var insertAt = Math.Clamp(clampedTarget - removedBeforeTarget, 0, remainingIndices.Count);
        var newOrder = new List<int>(count);
        for (var i = 0; i < insertAt; i++)
            newOrder.Add(remainingIndices[i]);
        newOrder.AddRange(sortedSelected);
        for (var i = insertAt; i < remainingIndices.Count; i++)
            newOrder.Add(remainingIndices[i]);

        var changed = false;
        for (var i = 0; i < count; i++)
        {
            if (newOrder[i] != i)
            {
                changed = true;
                break;
            }
        }

        if (!changed)
            return new ReorderResult<T>(items.ToList(), Changed: false);

        var reordered = new List<T>(count);
        foreach (var origIdx in newOrder)
            reordered.Add(items[origIdx]);

        return new ReorderResult<T>(reordered, Changed: true);
    }

    /// <summary>
    /// 키보드 Alt+↑(stepDelta &lt; 0) / Alt+↓(stepDelta &gt; 0)로 선택된 항목을 1칸씩 인접 스왑 이동합니다.
    /// 연속 선택 묶음은 통째로 1칸 이동하고, 비연속 선택은 각 항목의 상대 간격을 보존하며 이동 가능한 항목만 1칸 이동합니다.
    /// </summary>
    public static ReorderResult<T> MoveByStep<T>(
        IReadOnlyList<T> items,
        IEnumerable<int> selectedIndices,
        int stepDelta)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(selectedIndices);

        var count = items.Count;
        if (stepDelta == 0 || count <= 1)
            return new ReorderResult<T>(items.ToList(), Changed: false);

        var selectedSet = new HashSet<int>();
        foreach (var idx in selectedIndices)
        {
            if (idx >= 0 && idx < count)
                selectedSet.Add(idx);
        }

        if (selectedSet.Count == 0 || selectedSet.Count == count)
            return new ReorderResult<T>(items.ToList(), Changed: false);

        var working = items.ToList();
        var changed = false;

        if (stepDelta < 0)
        {
            var ascending = selectedSet.OrderBy(i => i).ToList();
            foreach (var idx in ascending)
            {
                if (idx > 0 && !selectedSet.Contains(idx - 1))
                {
                    (working[idx - 1], working[idx]) = (working[idx], working[idx - 1]);
                    selectedSet.Remove(idx);
                    selectedSet.Add(idx - 1);
                    changed = true;
                }
            }
        }
        else
        {
            var descending = selectedSet.OrderByDescending(i => i).ToList();
            foreach (var idx in descending)
            {
                if (idx < count - 1 && !selectedSet.Contains(idx + 1))
                {
                    (working[idx + 1], working[idx]) = (working[idx], working[idx + 1]);
                    selectedSet.Remove(idx);
                    selectedSet.Add(idx + 1);
                    changed = true;
                }
            }
        }

        return new ReorderResult<T>(working, changed);
    }
}
