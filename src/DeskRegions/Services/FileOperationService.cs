using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace DeskRegions.Services;

public sealed class FileOperationService : IFileOperationService
{
    private readonly DatabaseService? _database;
    public FileOperationService(DatabaseService? database = null) => _database = database;

    public async Task MoveFileAsync(string sourcePath, string destinationFolder, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath) && !Directory.Exists(sourcePath)) throw new FileNotFoundException("源文件不存在。", sourcePath);
        if (Path.GetExtension(sourcePath).Equals(".exe", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("为保护已安装应用，不允许移动可执行文件。");
        Directory.CreateDirectory(destinationFolder);
        var target = Path.Combine(destinationFolder, Path.GetFileName(sourcePath));
        if (File.Exists(target) || Directory.Exists(target)) throw new IOException("目标位置已存在同名项目。");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Directory.Exists(sourcePath)) Directory.Move(sourcePath, target); else File.Move(sourcePath, target);
            if (_database is not null) await _database.RecordFileOperationAsync("move", sourcePath, target, "success", cancellationToken);
        }
        catch (Exception ex)
        {
            if (_database is not null) await _database.RecordFileOperationAsync("move", sourcePath, target, "failed: " + ex.Message, CancellationToken.None);
            throw;
        }
    }

    public async Task MoveToRecycleBinAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        foreach (var path in paths.Where(p => File.Exists(p) || Directory.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var operation = new ShellFileMethods.SHFILEOPSTRUCT
                {
                    wFunc = ShellFileMethods.FO_DELETE,
                    pFrom = path + "\0\0",
                    fFlags = ShellFileMethods.FOF_ALLOWUNDO | ShellFileMethods.FOF_NOCONFIRMATION | ShellFileMethods.FOF_SILENT
                };
                var result = ShellFileMethods.SHFileOperation(ref operation);
                if (result != 0 || operation.fAnyOperationsAborted) throw new IOException($"无法将项目移入回收站：{path}，错误码 {result}。");
                if (_database is not null) await _database.RecordFileOperationAsync("recycle", path, null, "success", cancellationToken);
            }
            catch (Exception ex)
            {
                if (_database is not null) await _database.RecordFileOperationAsync("recycle", path, null, "failed: " + ex.Message, CancellationToken.None);
                throw;
            }
        }
    }

    public bool IsSafeShortcut(string path) => Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".url", StringComparison.OrdinalIgnoreCase);
}

internal static class ShellFileMethods
{
    public const uint FO_DELETE = 3;
    public const ushort FOF_SILENT = 0x0004;
    public const ushort FOF_NOCONFIRMATION = 0x0010;
    public const ushort FOF_ALLOWUNDO = 0x0040;
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHFileOperation([In] ref SHFILEOPSTRUCT lpFileOp);
}
