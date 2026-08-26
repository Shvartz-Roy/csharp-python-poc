# C# / Python process interoperability POC

This console application starts one long-running Python process and exchanges
newline-delimited JSON (NDJSON) request/response messages over stdin and stdout.

## Requirements

- .NET 10 SDK
- Python 3.9 or newer installed separately

## Run the demo

```powershell
dotnet run -- --python "C:\Python312\python.exe" --demo
```

If `python.exe` is on `PATH`:

```powershell
dotnet run -- --demo
```

## Interactive mode

```powershell
dotnet run -- --python "C:\Python312\python.exe"
```

Then enter requests such as:

```json
{"method":"echo","params":{"message":"hello"}}
{"method":"add","params":{"a":10,"b":20}}
{"method":"fail","params":{}}
```

Enter `exit` to stop. The C# application sends a final `shutdown` request before
disposing the Python process.

## Protocol rules

- Each request and response occupies exactly one line.
- C# adds a unique `id` to every request and validates the response `id`.
- Python stdout is reserved for protocol responses.
- Python diagnostics and tracebacks are written to stderr.
- Only one request is in flight at a time.
- A timeout or canceled request terminates the worker because stream framing can
  no longer be assumed to be synchronized.
