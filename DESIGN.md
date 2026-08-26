# Design and implementation decisions

## Goal

This proof of concept demonstrates how a C# console application can start a
Python script once, send multiple JSON requests to it, and receive one JSON
response for each request.

## Chosen approach

The C# application starts `python.exe -u worker.py` as a child process and keeps
that process alive until the application exits. C# writes requests to the
process's standard input and reads responses from its standard output.

Messages use newline-delimited JSON (NDJSON): every request and response is a
complete JSON object on one line. Each request has a unique ID, method, and
parameters. The matching response contains the same ID, a success flag, and
either a result or a structured error.

Only one request is allowed at a time in this POC. This avoids needing a
background response dispatcher while retaining request IDs for validation and
possible future concurrency.

Python stdout is reserved for protocol messages. Logs and tracebacks use stderr
so diagnostic text cannot be mistaken for a JSON response. The `-u` option and
explicit flushing prevent responses from being delayed by Python buffering.

The Python executable path is configurable because Python is installed
separately and its location can vary between computers. The worker script is
copied into the .NET build output, allowing C# to locate it relative to
`AppContext.BaseDirectory`.

Requests have a timeout. If a request is canceled or times out, the worker is
terminated because a late response could leave the input/output streams out of
sequence. Normal disposal sends a `shutdown` request first and kills the process
only if graceful shutdown fails.

## Alternatives considered

### Start Python for every request

This is simpler conceptually, but repeatedly starting Python adds latency and
loses any state or loaded modules between calls. A persistent process better
matches the requirement to handle multiple requests efficiently.

### Pass JSON through command-line arguments

Arguments work for a single small input but are awkward for repeated calls,
quoting, large objects, and structured responses. Standard streams provide a
continuous bidirectional channel.

### Use HTTP, named pipes, or sockets

These options support richer communication and independent services, but add
server setup, port or endpoint management, and more deployment complexity. They
are unnecessary for a local parent/child POC with strict request/response
communication.

### Package Python as a standalone executable

Tools such as PyInstaller can remove the requirement for a separate Python
installation, but increase build size and packaging complexity. The POC assumes
Python may be installed separately, so executing `worker.py` with a configurable
interpreter is simpler.

### Support concurrent requests immediately

Concurrency would require a continuous output reader and a dictionary of pending
requests keyed by ID. Serializing requests with a semaphore is easier to reason
about and satisfies the current requirements. The ID-based protocol leaves room
to add concurrency later.

## Result

The selected design is small, cross-language, easy to inspect, and requires no
network service or additional C# packages. It is appropriate for validating the
integration before deciding whether production requirements justify process
restarts, concurrency, binary data transfer, or a more sophisticated transport.
