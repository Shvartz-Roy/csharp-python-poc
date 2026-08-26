using System.Text.Json.Serialization;

namespace PythonInteropPoc;

public sealed record PythonRequest(
    string Id,
    string Method,
    [property: JsonPropertyName("params")] object? Parameters);

public sealed record PythonError(string Code, string Message);

public sealed record PythonResponse<T>(
    string Id,
    bool Success,
    T? Result,
    PythonError? Error);

public sealed class PythonWorkerException(string code, string message)
    : Exception($"Python error '{code}': {message}")
{
    public string Code { get; } = code;
}
