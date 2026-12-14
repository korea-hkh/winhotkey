using System.ComponentModel;
using System.Diagnostics;
using WinHotKey.Core;

namespace WinHotKey.Services;

public sealed class UrlLaunchStrategy : IFolderLaunchStrategy
{
    public LaunchResult Launch(string rawUrl)
    {
        if (!UrlNormalizer.TryNormalize(rawUrl, out var safeUrl, out var error))
        {
            return new LaunchResult(
                false,
                PathStatus.Missing,
                ErrorMessage: error ?? "유효하지 않은 웹사이트 주소입니다.",
                ActionKind: LaunchActionKind.Failed);
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = safeUrl,
                UseShellExecute = true,
            };

            using var process = Process.Start(psi);
            return new LaunchResult(true, PathStatus.Ok, ActionKind: LaunchActionKind.Opened);
        }
        catch (Win32Exception ex)
        {
            return new LaunchResult(
                false,
                PathStatus.Missing,
                Win32ErrorCode: ex.NativeErrorCode,
                ErrorMessage: ex.Message,
                ActionKind: LaunchActionKind.Failed);
        }
        catch (Exception ex)
        {
            return new LaunchResult(
                false,
                PathStatus.Missing,
                ErrorMessage: ex.Message,
                ActionKind: LaunchActionKind.Failed);
        }
    }
}
