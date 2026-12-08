using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TxSemanticLab.App.Base.AI;

public sealed partial class LocalModelCatalog
{
    // In a desktop session the proof can outlive a question only while the verified files
    // and the path the native worker will open are locked on a local NTFS volume.
    private sealed class RetainedValidation(string root, List<SafeFileHandle> ancestors) : IDisposable
    {
        internal string Root { get; } = root;
        internal ValidationScope Models { get; } = new(static () => { }, retainPaths: true);

        internal static RetainedValidation? TryOpen(string root)
        {
            var handles = new List<SafeFileHandle>();
            try
            {
                // The prepared workspace links its Models folder to the shared local model root.
                // Check and pin the actual directory, and give the same physical path to the worker.
                var directory = new DirectoryInfo(root);
                var physical = new DirectoryInfo(directory.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? root);
                var volume = new DriveInfo(physical.Root.FullName);
                if (volume.DriveType != DriveType.Fixed || !volume.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
                    return null;
                var path = new Stack<DirectoryInfo>();
                for (var part = physical; part is not null; part = part.Parent)
                    path.Push(part);
                foreach (var part in path)
                    handles.Add(OpenLockedPath(part.FullName, directory: true));
                return new(physical.FullName, handles);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                foreach (var handle in handles) handle.Dispose();
                return null;
            }
        }

        internal void CheckPath()
        {
            foreach (var handle in ancestors) CheckDirectPath(handle);
        }

        public void Dispose()
        {
            try { Models.Dispose(); }
            finally { foreach (var handle in ancestors) handle.Dispose(); }
        }
    }

    private static SafeFileHandle OpenLockedPath(string path, bool directory)
    {
        const uint genericRead = 0x80000000;
        const uint shareRead = 1;
        const uint openExisting = 3;
        const uint openReparsePoint = 0x00200000;
        const uint backupSemantics = 0x02000000;
        var handle = OpenWindowsPath(path, genericRead, shareRead, IntPtr.Zero, openExisting,
            openReparsePoint | (directory ? backupSemantics : 0), IntPtr.Zero);
        try
        {
            if (handle.IsInvalid) throw new IOException("The local model path could not be locked.", Marshal.GetHRForLastWin32Error());
            var attributes = File.GetAttributes(handle);
            if ((attributes & FileAttributes.ReparsePoint) != 0 || attributes.HasFlag(FileAttributes.Directory) != directory)
                throw new IOException("The local model path is not a direct file or directory.");
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static void CheckDirectPath(SafeFileHandle handle)
    {
        if ((File.GetAttributes(handle) & FileAttributes.ReparsePoint) != 0)
            throw new LlmException("ModelValidationLockFailed", "검증한 모델의 경로 속성이 바뀌었습니다.");
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle OpenWindowsPath(string path, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);
}
