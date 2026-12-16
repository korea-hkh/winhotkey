using System.Runtime.InteropServices;

namespace WinHotKey.Native;

/// <summary>
/// Zero-WinRT 방식으로 현재 프로세스가 MSIX(Microsoft Store) 패키지 신원으로 실행 중인지와
/// Package Family Name(PFN)을 판별합니다.
/// (비패키지: APPMODEL_ERROR_NO_PACKAGE=15700 -> false / MSIX 패키지: ERROR_INSUFFICIENT_BUFFER=122 -> true)
/// </summary>
internal static class PackageIdentityInterop
{
    private const int ErrorInsufficientBuffer = 122;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, char[]? packageFullName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetCurrentPackageFamilyName(ref uint packageFamilyNameLength, [Out] char[]? packageFamilyName);

    public static bool IsPackaged { get; } = DetectIsPackaged();

    public static string? PackageFamilyName { get; } = DetectPackageFamilyName();

    private static bool DetectIsPackaged()
    {
        try
        {
            uint length = 0;
            var result = GetCurrentPackageFullName(ref length, null);
            return result == ErrorInsufficientBuffer || (result == 0 && length > 0);
        }
        catch
        {
            return false;
        }
    }

    private static string? DetectPackageFamilyName()
    {
        try
        {
            uint length = 0;
            var result = GetCurrentPackageFamilyName(ref length, null);
            if (result != ErrorInsufficientBuffer || length == 0)
                return null;

            var buffer = new char[length];
            result = GetCurrentPackageFamilyName(ref length, buffer);
            if (result != 0 || length == 0)
                return null;

            var actualLen = (int)length;
            while (actualLen > 0 && buffer[actualLen - 1] == '\0')
                actualLen--;

            return actualLen > 0 ? new string(buffer, 0, actualLen) : null;
        }
        catch
        {
            return null;
        }
    }
}
