using System.Reflection;

namespace WinHotKey.Core;

/// <summary>
/// 어셈블리 메타데이터(.csproj &lt;Version&gt;)에서 앱 버전을 단일 출처로 조회합니다.
/// </summary>
public static class AppVersionInfo
{
    public static string Current { get; } = ResolveVersion();

    private static string ResolveVersion()
    {
        var assembly = typeof(AppVersionInfo).Assembly;
        var infoAttr = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoAttr))
        {
            var plusIndex = infoAttr.IndexOf('+');
            var clean = plusIndex > 0 ? infoAttr[..plusIndex] : infoAttr;
            if (!string.IsNullOrWhiteSpace(clean))
                return clean.Trim();
        }

        var version = assembly.GetName().Version;
        return version is not null
            ? $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}"
            : "1.3.2";
    }
}
