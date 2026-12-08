using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace TxSemanticLab.App.Win;

internal sealed class CudaLibrarySearch
{
    // The approved launcher passes local directories to both the desktop process and its CUDA worker.
    private readonly List<string> directories = [];
    private readonly List<object> registrationErrors = [];

    internal static CudaLibrarySearch Register()
    {
        var search = new CudaLibrarySearch();
        foreach (var key in new[] { "TXSEMANTICLAB_CUDA_BIN", "TXSEMANTICLAB_CUDNN_BIN" })
        {
            if (Environment.GetEnvironmentVariable(key) is not { Length: > 0 } path) continue;
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || !Directory.Exists(path))
            {
                search.registrationErrors.Add(new { Directory = path, Error = "Local directory unavailable" });
                continue;
            }
            if (search.directories.Contains(path, StringComparer.OrdinalIgnoreCase)) continue;
            if (AddDllDirectory(path) != IntPtr.Zero) search.directories.Add(path);
            else search.registrationErrors.Add(new { Directory = path, Error = LastError() });
        }
        if (search.directories.Count > 0)
        {
            // CUDA components can also use the standard PATH search for libraries loaded at runtime.
            var inheritedPath = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
            Environment.SetEnvironmentVariable("PATH",
                string.Join(Path.PathSeparator, search.directories.Concat(inheritedPath).Distinct(StringComparer.OrdinalIgnoreCase)));
        }
        return search;
    }

    internal void WriteDiagnostic()
    {
        var native = Path.Combine(AppContext.BaseDirectory, "runtimes", "win-x64", "native");
        var bundled = new[] { native, AppContext.BaseDirectory };
        var external = bundled.Concat(directories).Append(Environment.SystemDirectory).ToArray();
        var checks = new List<LibraryCheck>();

        // These names belong to this distribution's ORT/GenAI and CUDA/cuDNN major versions.
        foreach (var name in new[] { "onnxruntime.dll", "onnxruntime-genai.dll", "onnxruntime-genai-cuda.dll",
                     "onnxruntime_providers_shared.dll" })
            checks.Add(Check(name, bundled));
        // ORT initializes the CUDA provider through its own loader. Its DLL cannot be initialized standalone.
        checks.Add(Check("onnxruntime_providers_cuda.dll", bundled, load: false));
        foreach (var name in new[] { "nvcuda.dll", "cublasLt64_13.dll", "cublas64_13.dll", "cudart64_13.dll", "cudnn64_9.dll",
                     "cudnn_adv64_9.dll", "cudnn_cnn64_9.dll", "cudnn_engines_precompiled64_9.dll",
                     "cudnn_engines_runtime_compiled64_9.dll", "cudnn_engines_tensor_ir64_9.dll", "cudnn_graph64_9.dll",
                     "cudnn_heuristic64_9.dll", "cudnn_ops64_9.dll" })
            checks.Add(Check(name, external));

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            SearchPaths = external,
            RegisteredDirectories = directories,
            RegistrationErrors = registrationErrors,
            MissingDlls = checks.Where(c => c.Path is null).Select(c => c.Name),
            LoadFailures = checks.Where(c => c.Error is not null),
            Ready = registrationErrors.Count == 0 && checks.All(c => c.Path is not null && c.Error is null)
        }));
    }

    private static LibraryCheck Check(string name, IEnumerable<string> paths, bool load = true)
    {
        var path = paths.Select(directory => Path.Combine(directory, name)).FirstOrDefault(File.Exists);
        if (path is null || !load) return new(name, path, null);
        const uint dllLoadDirectoryAndDefaultDirectories = 0x00001100;
        using var handle = LoadLibraryExW(path, IntPtr.Zero, dllLoadDirectoryAndDefaultDirectories);
        return new(name, path, handle.IsInvalid ? LastError() : null);
    }

    private static string LastError()
    {
        var error = Marshal.GetLastPInvokeError();
        return $"Win32 {error}: {new Win32Exception(error).Message}";
    }

    private sealed record LibraryCheck(string Name, string? Path, string? Error);

    private sealed class LibraryHandle : SafeHandle
    {
        public LibraryHandle() : base(IntPtr.Zero, ownsHandle: true) { }
        public override bool IsInvalid => handle == IntPtr.Zero;
        protected override bool ReleaseHandle() => FreeLibrary(handle);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr AddDllDirectory(string directory);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern LibraryHandle LoadLibraryExW(string fileName, IntPtr file, uint flags);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr module);
}
