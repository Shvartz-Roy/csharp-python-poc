using System.Diagnostics;
using System.Text.Json;

namespace PythonInteropPoc;

public sealed record PythonWorkerOptions(
    string PythonExecutable,
    string ScriptPath,
    TimeSpan RequestTimeout);

public sealed class PythonWorker : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly Process _process;
    private readonly TimeSpan _requestTimeout;
    private readonly SemaphoreSlim _requestLock = new(1, 1);
    private readonly Task _stderrPump;
    private bool _disposed;

    private PythonWorker(Process process, TimeSpan requestTimeout, Action<string>? onError)
    {
        _process = process;
        _requestTimeout = requestTimeout;
        _stderrPump = PumpStandardErrorAsync(process.StandardError, onError);
    }

    public static Task<PythonWorker> StartAsync(
        PythonWorkerOptions options,
        Action<string>? onError = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var scriptPath = Path.GetFullPath(options.ScriptPath);
        if (!File.Exists(scriptPath))
        {
            throw new FileNotFoundException("The Python worker script was not found.", scriptPath);
        }

        if (options.RequestTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), "The request timeout must be greater than zero.");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = options.PythonExecutable,
            WorkingDirectory = Path.GetDirectoryName(scriptPath)!,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        startInfo.ArgumentList.Add("-u");
        startInfo.ArgumentList.Add(scriptPath);

        var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("Python failed to start.");
            }
        }
        catch
        {
            process.Dispose();
            throw;
        }

        return Task.FromResult(new PythonWorker(process, options.RequestTimeout, onError));
    }

    public async Task<T?> SendAsync<T>(
        string method,
        object? parameters,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _requestLock.WaitAsync(cancellationToken);
        try
        {
            EnsureRunning();

            var id = Guid.NewGuid().ToString("N");
            var request = new PythonRequest(id, method, parameters);
            var requestJson = JsonSerializer.Serialize(request, JsonOptions);

            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            readCts.CancelAfter(_requestTimeout);

            try
            {
                await _process.StandardInput.WriteLineAsync(
                    requestJson.AsMemory(), readCts.Token);
                await _process.StandardInput.FlushAsync(readCts.Token);

                var responseJson = await _process.StandardOutput.ReadLineAsync(readCts.Token);
                if (responseJson is null)
                {
                    throw new EndOfStreamException(
                        $"Python closed stdout unexpectedly (exit code: {GetExitCode()}).");
                }

                var response = JsonSerializer.Deserialize<PythonResponse<T>>(
                    responseJson, JsonOptions)
                    ?? throw new InvalidDataException("Python returned an empty JSON response.");

                if (!string.Equals(response.Id, id, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Response id '{response.Id}' did not match request id '{id}'.");
                }

                if (!response.Success)
                {
                    var error = response.Error
                        ?? new PythonError("UNKNOWN", "Python returned an unspecified error.");
                    throw new PythonWorkerException(error.Code, error.Message);
                }

                return response.Result;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                TryKill();
                throw new TimeoutException(
                    $"Python did not respond within {_requestTimeout.TotalSeconds:g} seconds.");
            }
            catch (OperationCanceledException)
            {
                // A canceled read leaves request/response framing uncertain, so the worker
                // cannot safely be reused.
                TryKill();
                throw;
            }
        }
        finally
        {
            _requestLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        if (!_process.HasExited)
        {
            try
            {
                using var shutdownCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await SendAsync<JsonElement>("shutdown", new { }, shutdownCts.Token);
                await _process.WaitForExitAsync(shutdownCts.Token);
            }
            catch (Exception)
            {
                if (!_process.HasExited)
                {
                    TryKill();
                }
            }
        }

        _disposed = true;
        _process.StandardInput.Dispose();
        _process.StandardOutput.Dispose();
        _process.StandardError.Dispose();
        await _stderrPump.ConfigureAwait(false);
        _process.Dispose();
        _requestLock.Dispose();
    }

    private void EnsureRunning()
    {
        if (_process.HasExited)
        {
            throw new InvalidOperationException(
                $"The Python process has exited with code {_process.ExitCode}.");
        }
    }

    private int? GetExitCode() => _process.HasExited ? _process.ExitCode : null;

    private void TryKill()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // The process exited between the check and Kill.
        }
    }

    private static async Task PumpStandardErrorAsync(
        StreamReader reader,
        Action<string>? onError)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            onError?.Invoke(line);
        }
    }
}
