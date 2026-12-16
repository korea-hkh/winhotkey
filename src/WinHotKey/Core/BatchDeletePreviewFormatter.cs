using System.Text;
using WinHotKey.Core.Localization;

namespace WinHotKey.Core;

/// <summary>
/// F-19 2개 이상 일괄 삭제 확인 대화상자 본문(최대 5개 이름 미리보기 + 초과 시 '외 N개')을 생성하는 순수 포맷터.
/// </summary>
public static class BatchDeletePreviewFormatter
{
    public const int DefaultMaxPreviewCount = 5;

    public static string Format(
        IReadOnlyList<string> itemNames,
        AppLanguage? language = null,
        int maxPreviewCount = DefaultMaxPreviewCount)
    {
        var lang = language ?? Strings.Instance.CurrentLanguage;
        var untitled = Strings.Get("Dialog.BatchDelete.Untitled", lang);
        return Format(
            itemNames,
            count => Strings.FormatFor(lang, "Dialog.BatchDelete.Header", count),
            remaining => Strings.FormatFor(lang, "Dialog.BatchDelete.More", remaining),
            untitled,
            maxPreviewCount);
    }

    public static string Format(
        IReadOnlyList<string> itemNames,
        Func<int, string> formatHeader,
        Func<int, string> formatOverflow,
        string untitledFallback = "(Untitled)",
        int maxPreviewCount = DefaultMaxPreviewCount)
    {
        ArgumentNullException.ThrowIfNull(itemNames);
        ArgumentNullException.ThrowIfNull(formatHeader);
        ArgumentNullException.ThrowIfNull(formatOverflow);

        var limit = Math.Max(1, maxPreviewCount);
        var sb = new StringBuilder();
        sb.Append(formatHeader(itemNames.Count));

        if (itemNames.Count == 0)
            return sb.ToString();

        sb.AppendLine();
        sb.AppendLine();

        var shown = Math.Min(itemNames.Count, limit);
        for (var i = 0; i < shown; i++)
        {
            var displayName = string.IsNullOrWhiteSpace(itemNames[i]) ? untitledFallback : itemNames[i].Trim();
            sb.Append("• ").Append(displayName);
            if (i < shown - 1 || itemNames.Count > limit)
                sb.AppendLine();
        }

        var overflow = itemNames.Count - shown;
        if (overflow > 0)
        {
            sb.Append("• ").Append(formatOverflow(overflow));
        }

        return sb.ToString();
    }
}
