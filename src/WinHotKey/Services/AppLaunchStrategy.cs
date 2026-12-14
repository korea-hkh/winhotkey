using System.ComponentModel;
using System.Diagnostics;
using WinHotKey.Core;
using WinHotKey.Core.Config;

namespace WinHotKey.Services;

public sealed class AppLaunchStrategy : IFolderLaunchStrategy
{
    public LaunchResult Launch(string expandedPath)
    {
        if (string.IsNullOrWhiteSpace(expandedPath))
            return new LaunchResult(false, PathStatus.Missing, ErrorMessage: "응용프로그램 경로가 비어 있습니다.");

        try
        {
            if (expandedPath.StartsWith(HotkeyItemModel.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var aumid = expandedPath[HotkeyItemModel.AppsFolderPrefix.Length..].Trim();
                if (string.IsNullOrWhiteSpace(aumid))
                    return new LaunchResult(false, PathStatus.Missing, ErrorMessage: "앱 식별자가 올바르지 않습니다.");

                var psi = new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    UseShellExecute = false,
                };
                psi.ArgumentList.Add(HotkeyItemModel.AppsFolderPrefix + aumid);

                using var process = Process.Start(psi);
                return new LaunchResult(true, PathStatus.Ok);
            }

            if (!File.Exists(expandedPath))
            {
                return new LaunchResult(
                    false,
                    PathStatus.Missing,
                    Win32ErrorCode: 2,
                    ErrorMessage: "응용프로그램을 찾을 수 없습니다.");
            }

            var workingDir = Path.GetDirectoryName(expandedPath) ?? string.Empty;
            var directPsi = new ProcessStartInfo
            {
                FileName = expandedPath,
                WorkingDirectory = workingDir,
                UseShellExecute = true,
            };
            using var directProc = Process.Start(directPsi);
            return new LaunchResult(true, PathStatus.Ok);
        }
        catch (Win32Exception ex)
        {
            return new LaunchResult(
                false,
                PathStatus.Missing,
                Win32ErrorCode: ex.NativeErrorCode,
                ErrorMessage: ex.Message);
        }
        catch (Exception ex)
        {
            return new LaunchResult(
                false,
                PathStatus.Missing,
                ErrorMessage: ex.Message);
        }
    }
}
