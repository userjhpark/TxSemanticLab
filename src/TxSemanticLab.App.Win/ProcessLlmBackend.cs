using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Win;

// Keep the WinForms process free of CUDA state. Reuse the child for the same model,
// and wait for it to exit before a different model tries to allocate GPU memory.
internal sealed class ProcessLlmBackend(Action<GpuWorkerEvent>? observe = null) : ILlmBackend, IDisposable
{
    private readonly object sync = new();
    private GpuInferenceWorker? worker;
    private GenAiLlmBackend? cpu;
    private bool disposed;

    public LlmBackendOutput Generate(LocalModelDescriptor model, string prompt, LlmExecutionDevice device,
        LlmGenerationOptions options, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (device == LlmExecutionDevice.Cpu)
            {
                StopWorker();
                cpu ??= new GenAiLlmBackend(retainCpuModel: true);
                return cpu.Generate(model, prompt, device, options, cancellationToken);
            }

            try
            {
                cpu?.Dispose();
                cpu = null;
                if (worker?.Model != model)
                {
                    StopWorker();
                    var next = new GpuInferenceWorker(model);
                    worker = next;
                    observe?.Invoke(new("started", next.Pid, model.Model, DateTimeOffset.UtcNow));
                    next.Connect(cancellationToken);
                }

                var request = new GpuInferenceRequest(model, prompt, options.MaxNewTokens, options.MaxInputTokens,
                    options.CpuThreads, options.Timeout, options.JsonSchema);
                var response = worker!.Exchange(request, cancellationToken);
                return response.Output ?? throw ReadFailure(response);
            }
            catch (LlmException)
            {
                // The native backend releases its model on a generation error.
                throw;
            }
            catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException or
                JsonException or OperationCanceledException or LlmBackendException)
            {
                StopWorker(force: cancellationToken.IsCancellationRequested);
                cancellationToken.ThrowIfCancellationRequested();
                if (ex is LlmBackendException) throw;
                throw new LlmBackendException("GpuWorkerUnavailable", ex);
            }
        }
    }

    private static Exception ReadFailure(GpuInferenceResponse response) =>
        response.InputError is { } code
            ? new LlmException(code, response.InputErrorMessage ?? "로컬 모델 입력을 처리할 수 없습니다.")
            : new LlmBackendException(response.BackendError ?? "GpuWorkerUnavailable",
                new InvalidOperationException("GPU worker returned a failure."));

    private void StopWorker(bool force = false)
    {
        if (worker is not { } current) return;
        current.Stop(force);
        worker = null;
        observe?.Invoke(new("exited", current.Pid, current.Model.Model, DateTimeOffset.UtcNow));
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            StopWorker();
            cpu?.Dispose();
            disposed = true;
        }
    }
}

internal sealed record GpuWorkerEvent(string Stage, int Pid, LlmModel Model, DateTimeOffset At);

internal sealed class GpuInferenceWorker
{
    internal const string Command = "--local-gpu-worker";
    private readonly Process process;
    private readonly NamedPipeServerStream pipe;
    private readonly StreamWriter writer;
    private readonly StreamReader reader;

    internal GpuInferenceWorker(LocalModelDescriptor model)
    {
        Model = model;
        var name = "TxSemanticLab-" + Guid.NewGuid().ToString("N");
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Application path is unavailable.");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        start.ArgumentList.Add(Command);
        start.ArgumentList.Add(name);
        start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));

        pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        reader = new StreamReader(pipe, leaveOpen: true);
        writer = new StreamWriter(pipe, leaveOpen: true);
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException("GPU worker did not start.");
            Pid = process.Id;
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    internal LocalModelDescriptor Model { get; }
    internal int Pid { get; }

    internal void Connect(CancellationToken token)
    {
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(token);
        startup.CancelAfter(TimeSpan.FromSeconds(10));
        try { pipe.WaitForConnectionAsync(startup.Token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new IOException("GPU worker did not connect."); }
    }

    internal GpuInferenceResponse Exchange(GpuInferenceRequest request, CancellationToken token) =>
        ExchangeAsync(request, token).GetAwaiter().GetResult();

    private async Task<GpuInferenceResponse> ExchangeAsync(GpuInferenceRequest request, CancellationToken token)
    {
        await writer.WriteLineAsync(JsonSerializer.Serialize(request).AsMemory(), token).ConfigureAwait(false);
        await writer.FlushAsync(token).ConfigureAwait(false);
        var line = await reader.ReadLineAsync(token).ConfigureAwait(false);
        return line is null ? throw new EndOfStreamException() : JsonSerializer.Deserialize<GpuInferenceResponse>(line)
            ?? throw new JsonException("Empty GPU worker response.");
    }

    internal void Stop(bool force)
    {
        // Closing the pipe lets an idle worker dispose its native model and exit.
        // Cancellation can arrive inside a native call, so also bound the wait.
        pipe.Dispose();
        if (!process.WaitForExit(force ? 0 : 1500))
        {
            try { process.Kill(); }
            catch (InvalidOperationException) when (process.HasExited) { }
            if (!process.WaitForExit(10000)) throw new IOException("GPU worker did not exit.");
        }
        try { writer.Dispose(); }
        catch (ObjectDisposedException) { }
        reader.Dispose();
        process.Dispose();
    }

    internal static int Run(string name, string parentId)
    {
        if (name.Length != 46 || !name.StartsWith("TxSemanticLab-", StringComparison.Ordinal)
            || !Guid.TryParseExact(name.AsSpan(14), "N", out _)
            || !int.TryParse(parentId, NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
            return 1;
        try { return RunAsync(name, pid).GetAwaiter().GetResult(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return 1; }
    }

    private static async Task<int> RunAsync(string name, int pid)
    {
        using var parent = Process.GetProcessById(pid);
        using var lifetime = new CancellationTokenSource();
        var parentExit = parent.WaitForExitAsync(lifetime.Token);
        var requests = Task.Run(() => ServeAsync(name));
        // On an unexpected WinForms exit, main returns even during a native call on a pool thread.
        if (await Task.WhenAny(requests, parentExit).ConfigureAwait(false) != requests) return 0;
        await lifetime.CancelAsync().ConfigureAwait(false);
        await requests.ConfigureAwait(false);
        return 0;
    }

    private static async Task ServeAsync(string name)
    {
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await pipe.ConnectAsync(startup.Token).ConfigureAwait(false);
        using var reader = new StreamReader(pipe);
        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        using var backend = new GenAiLlmBackend(retainGpuModel: true);
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            var request = JsonSerializer.Deserialize<GpuInferenceRequest>(line) ?? throw new JsonException();
            var options = new LlmGenerationOptions(request.MaxNewTokens, request.MaxInputTokens, request.CpuThreads, request.Timeout);
            if (request.Schema is not null) options = options.WithJsonSchema(request.Schema);
            GpuInferenceResponse response;
            try { response = new(Output: backend.Generate(request.Model, request.Prompt, LlmExecutionDevice.Cuda, options, CancellationToken.None)); }
            catch (LlmException ex) { response = new(InputError: ex.Code, InputErrorMessage: ex.Message); }
            catch (LlmBackendException ex) { response = new(BackendError: ex.Code); }
            await writer.WriteLineAsync(JsonSerializer.Serialize(response)).ConfigureAwait(false);
        }
    }
}

internal sealed record GpuInferenceRequest(LocalModelDescriptor Model, string Prompt, int MaxNewTokens, int MaxInputTokens,
    int CpuThreads, TimeSpan Timeout, string? Schema);

internal sealed record GpuInferenceResponse(LlmBackendOutput? Output = null, string? InputError = null,
    string? InputErrorMessage = null, string? BackendError = null);
