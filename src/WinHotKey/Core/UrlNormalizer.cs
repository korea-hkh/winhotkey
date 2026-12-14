using WinHotKey.Core.Localization;

namespace WinHotKey.Core;

public static class UrlNormalizer
{
    /// <summary>
    /// 보안상 http:// 또는 https:// 스킴만 허용합니다.
    /// 스킴이 생략된 도메인 입력(예: "naver.com", "localhost:3000")에는 자동으로 "https://"를 붙입니다.
    /// </summary>
    public static bool TryNormalize(string? rawInput, out string normalizedUrl, out string? errorMessage)
    {
        normalizedUrl = string.Empty;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(rawInput))
        {
            errorMessage = Strings.Get("Url.Empty");
            return false;
        }

        var trimmed = rawInput.Trim();
        if (trimmed.Any(char.IsWhiteSpace))
        {
            errorMessage = Strings.Get("Url.NoWhitespace");
            return false;
        }

        // 명시적 스킴이 있는 경우 http/https 외 모든 스킴(file:, javascript:, ms-msdt: 등) 차단
        var candidate = trimmed;
        if (trimmed.Contains("://", StringComparison.Ordinal))
        {
            if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = Strings.Get("Url.HttpOnly");
                return false;
            }
        }
        else if (HasNonHttpColonScheme(trimmed))
        {
            errorMessage = Strings.Get("Url.HttpOnly");
            return false;
        }
        else
        {
            // localhost:3000 처럼 포트가 있는 로컬 호스트는 http://, 일반 도메인은 https:// 기본 적용
            var defaultScheme = trimmed.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) ||
                                trimmed.StartsWith("127.0.0.1", StringComparison.Ordinal)
                ? "http://"
                : "https://";
            candidate = defaultScheme + trimmed;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
        {
            errorMessage = Strings.Get("Url.InvalidFormat");
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = Strings.Get("Url.HttpOnly");
            return false;
        }

        if (string.IsNullOrWhiteSpace(uri.Host) || !IsValidHost(uri))
        {
            errorMessage = Strings.Get("Url.InvalidHost");
            return false;
        }

        normalizedUrl = uri.AbsoluteUri;
        return true;
    }

    public static string NormalizeForComparison(string url)
    {
        if (!TryNormalize(url, out var normalized, out _))
            return url.Trim();

        var uri = new Uri(normalized);
        var builder = new UriBuilder(uri)
        {
            Scheme = uri.Scheme.ToLowerInvariant(),
            Host = uri.Host.ToLowerInvariant(),
        };
        if (uri.IsDefaultPort)
            builder.Port = -1;

        var canonical = builder.Uri.AbsoluteUri;
        return uri.AbsolutePath == "/" && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
            ? canonical.TrimEnd('/')
            : canonical;
    }

    public static bool AreEqual(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        return string.Equals(
            NormalizeForComparison(left),
            NormalizeForComparison(right),
            StringComparison.OrdinalIgnoreCase);
    }

    public static string GetDefaultDisplayName(string url)
    {
        if (!TryNormalize(url, out var normalized, out _))
            return Strings.Get("Url.DefaultName");

        var uri = new Uri(normalized);
        var host = uri.Host;
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && host.Length > 4)
            host = host[4..];

        var hostPart = uri.IsDefaultPort ? host : $"{host}:{uri.Port}";
        var path = uri.AbsolutePath.TrimEnd('/');
        return string.IsNullOrEmpty(path) ? hostPart : $"{hostPart}{path}";
    }

    public static string? TryExtractUrlFromInternetShortcutContent(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
            return null;

        using var reader = new StringReader(content);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
            {
                var rawUrl = trimmed[4..].Trim();
                return TryNormalize(rawUrl, out var normalized, out _) ? normalized : null;
            }
        }
        return null;
    }

    private static bool HasNonHttpColonScheme(string value)
    {
        var colonIdx = value.IndexOf(':');
        if (colonIdx <= 0)
            return false;

        // "localhost:3000", "example.com:8080/path" 처럼 포트 번호인 경우는 스킴이 아님
        var afterColon = value[(colonIdx + 1)..];
        if (afterColon.Length > 0 && char.IsDigit(afterColon[0]))
            return false;

        // 스킴 문자 규칙에 맞는 "javascript:", "file:", "mailto:", "ms-msdt:" 등은 차단
        var prefix = value[..colonIdx];
        return prefix.All(c => char.IsLetterOrDigit(c) || c is '+' or '-' or '.');
    }

    private static bool IsValidHost(Uri uri)
    {
        if (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6)
            return true;

        if (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
            return true;

        return uri.Host.Contains('.') && !uri.Host.StartsWith('.') && !uri.Host.EndsWith('.');
    }
}
