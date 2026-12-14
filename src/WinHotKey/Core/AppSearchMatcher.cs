namespace WinHotKey.Core;

public static class AppSearchMatcher
{
    private const char HangulBase = '\uAC00';
    private const char HangulEnd = '\uD7A3';

    private static readonly char[] ChoseongTable =
    [
        'ㄱ', 'ㄲ', 'ㄴ', 'ㄷ', 'ㄸ', 'ㄹ', 'ㅁ', 'ㅂ', 'ㅃ',
        'ㅅ', 'ㅆ', 'ㅇ', 'ㅈ', 'ㅉ', 'ㅊ', 'ㅋ', 'ㅌ', 'ㅍ', 'ㅎ',
    ];

    /// <summary>
    /// 일반 부분 일치(대소문자 무시) 및 한글 초성 검색(예: "ㄱㅅㄱ" -> "계산기")을 지원합니다.
    /// </summary>
    public static bool IsMatch(string appName, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return true;

        if (string.IsNullOrWhiteSpace(appName))
            return false;

        var trimmed = query.Trim();
        if (appName.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            return true;

        // 공백 제거 부분 일치 (예: "vscode" -> "Visual Studio Code"는 아니지만 "googlechrome" -> "Google Chrome")
        var compactQuery = RemoveSpaces(trimmed);
        var compactName = RemoveSpaces(appName);
        if (compactName.Contains(compactQuery, StringComparison.OrdinalIgnoreCase))
            return true;

        // 한글 초성 검색 (쿼리가 초성 문자로만 구성된 경우)
        if (IsAllChoseong(compactQuery))
        {
            var nameChoseong = ExtractChoseong(compactName);
            if (nameChoseong.Contains(compactQuery, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    public static string ExtractChoseong(string text)
    {
        var chars = new char[text.Length];
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is >= HangulBase and <= HangulEnd)
            {
                var index = (c - HangulBase) / (21 * 28);
                chars[i] = ChoseongTable[index];
            }
            else
            {
                chars[i] = c;
            }
        }
        return new string(chars);
    }

    private static bool IsAllChoseong(string text)
    {
        if (text.Length == 0) return false;
        foreach (var c in text)
        {
            if (Array.IndexOf(ChoseongTable, c) < 0)
                return false;
        }
        return true;
    }

    private static string RemoveSpaces(string text) =>
        text.Replace(" ", string.Empty, StringComparison.Ordinal);
}
