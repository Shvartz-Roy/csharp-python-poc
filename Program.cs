using System.Text.Json;
using PythonInteropPoc;

var options = CommandLineOptions.Parse(args);
if (options.ShowHelp)
{
    CommandLineOptions.PrintHelp();
    return;
}

var workerOptions = new PythonWorkerOptions(
    options.PythonExecutable,
    options.ScriptPath,
    TimeSpan.FromSeconds(options.TimeoutSeconds));

Console.WriteLine($"Starting Python: {options.PythonExecutable}");
Console.WriteLine($"Worker script:  {Path.GetFullPath(options.ScriptPath)}");

try
{
    await using var worker = await PythonWorker.StartAsync(
        workerOptions,
        message => Console.Error.WriteLine($"[python] {message}"));

    if (options.RunDemo)
    {
        await RunDemoAsync(worker);
    }
    else
    {
        await RunInteractiveAsync(worker);
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Fatal error: {ex.Message}");
    Environment.ExitCode = 1;
}

static async Task RunDemoAsync(PythonWorker worker)
{
    await ShowResultAsync(worker, "echo", new { message = "Hello from C#!" });
    await ShowResultAsync(worker, "add", new { a = 30, b = 20 });

    try
    {
        await ShowResultAsync(worker, "fail", new { });
    }
    catch (PythonWorkerException ex)
    {
        Console.WriteLine($"Expected Python error: {ex.Message}");
    }
}

static async Task RunInteractiveAsync(PythonWorker worker)
{
    Console.WriteLine("Enter one JSON request per line, or 'exit'.");
    Console.WriteLine("Example: {\"method\":\"add\",\"params\":{\"a\":10,\"b\":20}}");

    while (true)
    {
        Console.Write("> ");
        var input = Console.ReadLine();
        if (input is null || input.Equals("exit", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(input);
            var root = document.RootElement;
            var method = root.GetProperty("method").GetString()
                ?? throw new JsonException("'method' cannot be null.");
            object? parameters = root.TryGetProperty("params", out var paramsElement)
                ? paramsElement.Clone()
                : null;

            await ShowResultAsync(worker, method, parameters);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
        }
    }
}

static async Task ShowResultAsync(PythonWorker worker, string method, object? parameters)
{
    var result = await worker.SendAsync<JsonElement>(method, parameters);
    Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions
    {
        WriteIndented = true
    }));
}

internal sealed record CommandLineOptions(
    string PythonExecutable,
    string ScriptPath,
    double TimeoutSeconds,
    bool RunDemo,
    bool ShowHelp)
{
    public static CommandLineOptions Parse(string[] args)
    {
        var python = "python";
        var script = Path.Combine(AppContext.BaseDirectory, "python", "worker.py");
        var timeout = 30d;
        var demo = false;
        var help = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--python":
                    python = NextValue(args, ref i, "--python");
                    break;
                case "--script":
                    script = NextValue(args, ref i, "--script");
                    break;
                case "--timeout-seconds":
                    var value = NextValue(args, ref i, "--timeout-seconds");
                    if (!double.TryParse(value, out timeout) || timeout <= 0)
                    {
                        throw new ArgumentException("--timeout-seconds must be a positive number.");
                    }
                    break;
                case "--demo":
                    demo = true;
                    break;
                case "--help" or "-h":
                    help = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown option: {args[i]}");
            }
        }

        return new CommandLineOptions(python, script, timeout, demo, help);
    }

    public static void PrintHelp()
    {
        Console.WriteLine("""
            PythonInteropPoc

            Options:
              --python <path>          Python executable (default: python)
              --script <path>          Worker script (default: bundled worker.py)
              --timeout-seconds <n>    Per-request timeout (default: 30)
              --demo                   Run three sample requests and exit
              --help, -h               Show this help
            """);
    }

    private static string NextValue(string[] args, ref int index, string option)
    {
        if (++index >= args.Length)
        {
            throw new ArgumentException($"Missing value for {option}.");
        }

        return args[index];
    }
}
