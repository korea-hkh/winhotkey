using System.IO;

namespace WinHotKey.Services;

public sealed class AtomicFileWriter
{
    private const int HResultSharingViolation = unchecked((int)0x80070020);
    private const int HResultLockViolation = unchecked((int)0x80070021);

    private static readonly int[] DefaultBackoffMs = [100, 200, 400, 800, 1600];

    private readonly int[] _backoffMs;

    public AtomicFileWriter(int[]? backoffMs = null)
    {
        _backoffMs = backoffMs ?? DefaultBackoffMs;
    }

    public void Write(string targetPath, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tmpPath = targetPath + ".tmp";
        var bakPath = targetPath + ".bak";

        // 1. 임시 파일에 WriteThrough로 전체 기록
        using (var fs = new FileStream(
            tmpPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            4096,
            FileOptions.WriteThrough))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(flushToDisk: true);
        }

        // 2. 원자적 교체 (공유 위반 시 지수 백오프 재시도, File.Replace 미지원 시 대체 경로)
        Exception? lastError = null;
        for (var attempt = 0; attempt <= _backoffMs.Length; attempt++)
        {
            try
            {
                ReplaceOrMove(tmpPath, targetPath, bakPath);
                return;
            }
            catch (IOException ex) when (IsSharingOrLockViolation(ex) && attempt < _backoffMs.Length)
            {
                lastError = ex;
                Thread.Sleep(_backoffMs[attempt]);
            }
            catch (Exception ex)
            {
                lastError = ex;
                TryDeleteSilent(tmpPath);
                throw;
            }
        }

        TryDeleteSilent(tmpPath);
        throw lastError ?? new IOException("원자적 파일 저장에 실패했습니다.");
    }

    private static void ReplaceOrMove(string tmpPath, string targetPath, string bakPath)
    {
        if (!File.Exists(targetPath))
        {
            File.Move(tmpPath, targetPath, overwrite: true);
            return;
        }

        try
        {
            File.Replace(tmpPath, targetPath, bakPath, ignoreMetadataErrors: true);
        }
        catch (IOException ex) when (IsSharingOrLockViolation(ex))
        {
            // 공유 위반은 상위 백오프 루프에서 재시도
            throw;
        }
        catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            // 가상 드라이브(Google Drive 등)에서 File.Replace가 1176/1177 등으로 실패할 때의 대체 경로
            File.Copy(targetPath, bakPath, overwrite: true);
            File.Move(tmpPath, targetPath, overwrite: true);
        }
    }

    private static bool IsSharingOrLockViolation(IOException ex) =>
        ex.HResult == HResultSharingViolation || ex.HResult == HResultLockViolation;

    private static void TryDeleteSilent(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}
