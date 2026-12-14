using System.ComponentModel;
using System.Diagnostics;
using WinHotKey.Core;
using WinHotKey.Core.Localization;

namespace WinHotKey.Services;

public sealed class ShellExecuteLaunchStrategy : IFolderLaunchStrategy
{
    public LaunchResult Launch(string expandedPath)
    {
        if (string.IsNullOrWhiteSpace(expandedPath))
            return new LaunchResult(false, PathStatus.Missing, ErrorMessage: Strings.Get("Launch.EmptyPath"));

        try
        {
            // 워커 내부 디렉터리 검증:
            // 1) 삭제된 폴더 자리에 동명 .exe/.bat가 있을 때 오실행 방지
            // 2) 없는 경로에서 Windows 블로킹 에러 메시지창이 뜨는 현상 방지
            if (!Directory.Exists(expandedPath))
            {
                return new LaunchResult(
                    false,
                    PathStatus.Missing,
                    Win32ErrorCode: 2,
                    ErrorMessage: Strings.Get("Launch.FolderNotFound"));
            }

            var attrs = File.GetAttributes(expandedPath);
            if ((attrs & FileAttributes.Directory) == 0)
            {
                return new LaunchResult(
                    false,
                    PathStatus.Missing,
                    ErrorMessage: Strings.Get("Launch.NotAFolder"));
            }

            var folderWithSlash = PathNormalizer.EnsureTrailingSeparator(expandedPath);
            var psi = new ProcessStartInfo
            {
                FileName = folderWithSlash,
                UseShellExecute = true,
                Verb = "open",
            };

            using var process = Process.Start(psi);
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
