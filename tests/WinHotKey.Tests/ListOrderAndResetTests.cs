using WinHotKey.Core;
using WinHotKey.Core.Localization;
using Xunit;

namespace WinHotKey.Tests;

public sealed class ListOrderAndResetTests
{
    [Fact]
    public void MoveItems_SingleItemDown_MovesToExpectedIndex()
    {
        var items = new[] { "A", "B", "C", "D" };

        var result = ListOrderHelper.MoveItems(items, [0], insertBeforeIndex: 3);

        Assert.True(result.Changed);
        Assert.Equal(["B", "C", "A", "D"], result.Items);
    }

    [Fact]
    public void MoveItems_SingleItemUp_MovesToTop()
    {
        var items = new[] { "A", "B", "C", "D" };

        var result = ListOrderHelper.MoveItems(items, [3], insertBeforeIndex: 0);

        Assert.True(result.Changed);
        Assert.Equal(["D", "A", "B", "C"], result.Items);
    }

    [Fact]
    public void MoveItems_DropOnSamePosition_ReturnsUnchanged()
    {
        var items = new[] { "A", "B", "C", "D" };

        var beforeSelf = ListOrderHelper.MoveItems(items, [1], insertBeforeIndex: 1);
        var afterSelf = ListOrderHelper.MoveItems(items, [1], insertBeforeIndex: 2);

        Assert.False(beforeSelf.Changed);
        Assert.Equal(items, beforeSelf.Items);
        Assert.False(afterSelf.Changed);
        Assert.Equal(items, afterSelf.Items);
    }

    [Fact]
    public void MoveItems_MultiNonContiguousSelection_PreservesRelativeOrder()
    {
        var items = new[] { "A", "B", "C", "D", "E" };

        // Select D(3) and A(0) in scrambled input order -> must preserve A then D
        var result = ListOrderHelper.MoveItems(items, [3, 0, 0], insertBeforeIndex: 5);

        Assert.True(result.Changed);
        Assert.Equal(["B", "C", "E", "A", "D"], result.Items);
    }

    [Fact]
    public void MoveItems_MultiContiguousBlock_DropInsideOwnRange_ReturnsUnchanged()
    {
        var items = new[] { "A", "B", "C", "D" };

        var r1 = ListOrderHelper.MoveItems(items, [1, 2], insertBeforeIndex: 1);
        var r2 = ListOrderHelper.MoveItems(items, [1, 2], insertBeforeIndex: 2);
        var r3 = ListOrderHelper.MoveItems(items, [1, 2], insertBeforeIndex: 3);

        Assert.False(r1.Changed);
        Assert.False(r2.Changed);
        Assert.False(r3.Changed);
    }

    [Fact]
    public void MoveItems_EdgeCases_EmptySingleAllOrOutOfRange_AreSafe()
    {
        var empty = ListOrderHelper.MoveItems(Array.Empty<string>(), [0], 0);
        Assert.False(empty.Changed);
        Assert.Empty(empty.Items);

        var single = ListOrderHelper.MoveItems(["A"], [0], 1);
        Assert.False(single.Changed);
        Assert.Equal(["A"], single.Items);

        var allSelected = ListOrderHelper.MoveItems(["A", "B", "C"], [0, 1, 2], 0);
        Assert.False(allSelected.Changed);

        var outOfRange = ListOrderHelper.MoveItems(["A", "B"], [-1, 99], 0);
        Assert.False(outOfRange.Changed);
    }

    [Fact]
    public void MoveByStep_ContiguousBlockUpAndDown_MovesTogetherByOneSlot()
    {
        var items = new[] { "A", "B", "C", "D" };

        var up = ListOrderHelper.MoveByStep(items, [1, 2], -1);
        Assert.True(up.Changed);
        Assert.Equal(["B", "C", "A", "D"], up.Items);

        var down = ListOrderHelper.MoveByStep(items, [1, 2], +1);
        Assert.True(down.Changed);
        Assert.Equal(["A", "D", "B", "C"], down.Items);
    }

    [Fact]
    public void MoveByStep_NonContiguousSelection_PreservesGapAndMovesAvailableItems()
    {
        var items = new[] { "A", "B", "C", "D" };

        // A(0) is already at top, C(2) moves up 1 slot to index 1
        var upWithTopLocked = ListOrderHelper.MoveByStep(items, [0, 2], -1);
        Assert.True(upWithTopLocked.Changed);
        Assert.Equal(["A", "C", "B", "D"], upWithTopLocked.Items);

        // B(1) and D(3) both move up 1 slot preserving gap
        var upWithGap = ListOrderHelper.MoveByStep(items, [1, 3], -1);
        Assert.True(upWithGap.Changed);
        Assert.Equal(["B", "A", "D", "C"], upWithGap.Items);

        // A(0) and C(2) move down 1 slot preserving gap
        var downWithGap = ListOrderHelper.MoveByStep(items, [0, 2], +1);
        Assert.True(downWithGap.Changed);
        Assert.Equal(["B", "A", "D", "C"], downWithGap.Items);
    }

    [Fact]
    public void MoveByStep_AtBoundaryOrZeroDelta_ReturnsUnchanged()
    {
        var items = new[] { "A", "B", "C" };

        Assert.False(ListOrderHelper.MoveByStep(items, [0, 1], -1).Changed);
        Assert.False(ListOrderHelper.MoveByStep(items, [1, 2], +1).Changed);
        Assert.False(ListOrderHelper.MoveByStep(items, [1], 0).Changed);
        Assert.False(ListOrderHelper.MoveByStep(items, [], -1).Changed);
    }

    [Fact]
    public void BatchDeletePreviewFormatter_UpToFiveItems_ListsAllWithoutOverflow()
    {
        var names = new[] { "Docs", "Downloads", "GitHub", "Calculator", "Click 1" };

        var ko = BatchDeletePreviewFormatter.Format(names, AppLanguage.Korean);
        Assert.Contains("선택한 5개 항목을 삭제할까요?", ko);
        foreach (var n in names)
            Assert.Contains($"• {n}", ko);
        Assert.DoesNotContain("외 ", ko);

        var en = BatchDeletePreviewFormatter.Format(names, AppLanguage.English);
        Assert.Contains("Delete 5 selected items?", en);
        Assert.DoesNotContain("more", en);
    }

    [Fact]
    public void BatchDeletePreviewFormatter_MoreThanFiveItems_TruncatesWithOverflowCount()
    {
        var names = new[] { "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight" };

        var ko = BatchDeletePreviewFormatter.Format(names, AppLanguage.Korean);
        Assert.Contains("선택한 8개 항목을 삭제할까요?", ko);
        Assert.Contains("• One", ko);
        Assert.Contains("• Five", ko);
        Assert.DoesNotContain("• Six", ko);
        Assert.Contains("• 외 3개", ko);

        var en = BatchDeletePreviewFormatter.Format(names, AppLanguage.English);
        Assert.Contains("Delete 8 selected items?", en);
        Assert.Contains("• and 3 more", en);
    }

    [Fact]
    public void BatchDeletePreviewFormatter_BlankItemName_UsesLocalizedUntitledFallback()
    {
        var ko = BatchDeletePreviewFormatter.Format(["", "Docs"], AppLanguage.Korean);
        Assert.Contains("• (이름 없음)", ko);

        var en = BatchDeletePreviewFormatter.Format(["   ", "Docs"], AppLanguage.English);
        Assert.Contains("• (Untitled)", en);
    }

    [Theory]
    [InlineData("\"C:\\Tools\\WinHotKey\\WinHotKey.exe\" --minimized", @"C:\Tools\WinHotKey\WinHotKey.exe", true)]
    [InlineData("\"c:\\tools\\winhotkey\\winhotkey.exe\" --minimized", @"C:\Tools\WinHotKey\WinHotKey.exe", true)]
    [InlineData(@"C:\Tools\WinHotKey\WinHotKey.exe --minimized", @"C:\Tools\WinHotKey\WinHotKey.exe", true)]
    [InlineData("\"C:\\Users\\user\\AppData\\Local\\Programs\\WinHotKey\\WinHotKey.exe\" --minimized", @"C:\Tools\WinHotKey\WinHotKey.exe", false)]
    [InlineData(null, @"C:\Tools\WinHotKey\WinHotKey.exe", false)]
    [InlineData("", @"C:\Tools\WinHotKey\WinHotKey.exe", false)]
    public void StartupDecision_IsOwnedByCurrentPath_ProtectsOtherInstallations(
        string? runValue,
        string currentPath,
        bool expected)
    {
        Assert.Equal(expected, StartupDecision.IsOwnedByCurrentPath(runValue, currentPath));
    }

    [Fact]
    public void AppVersionInfo_MatchesProjectVersion()
    {
        Assert.Equal("1.3.3", AppVersionInfo.Current);
    }
}
