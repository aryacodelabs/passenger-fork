using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Passenger.Core;
using Passenger.ExtensionProtocol;

namespace Passenger.App.Extensions;

/// <summary>The extension host processes, one for each extension that has run a command, started as it first does. The host
/// is not this repository's: it is carried beside the app, and a build without it runs no extension code.</summary>
public static class ExtensionHosts
{
    /// <summary>How long a command may take before its host is ended.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    private static readonly Dictionary<string, Host> Running = new(StringComparer.Ordinal);

    /// <summary>The host's assembly: beside the app, or where <see cref="Variable"/> names one.</summary>
    public static string HostPath => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } named
        ? named
        : Path.Combine(AppContext.BaseDirectory, "extension-host", "Passenger.ExtensionHost.dll");

    public const string Variable = "PASSENGER_EXTENSION_HOST";

    public static bool Present => File.Exists(HostPath);

    /// <summary>Runs a command in the extension's host; why not where the host cannot start, ends or does not answer.</summary>
    public static async Task<(ExecuteResponse? Answer, Words? Why)> ExecuteAsync(string extension, string name, string assembly, ExecuteRequest request)
    {
        Host host;
        lock (Running)
        {
            if (!Running.TryGetValue(extension, out Host? known) || known.Ended)
            {
                Running[extension] = known = new Host(assembly);
            }
            host = known;
        }
        try
        {
            ExecuteResponse answer = await host.AskAsync(request);
            return answer.Error is { } error ? (null, ExtensionWords.CommandFailed(name: name, why: Words.Verbatim(error))) : (answer, null);
        }
        catch (Exception error) when (error is IOException or JsonException or OperationCanceledException or InvalidOperationException or ObjectDisposedException
            or System.ComponentModel.Win32Exception)
        {
            IdeErrors.Write($"Extensions: {extension}'s host stopped: {error.Message}");
            Stop(extension);
            return (null, ExtensionWords.HostStopped(name));
        }
    }

    /// <summary>Ends an extension's host, waiting for it, so its files can be replaced or removed.</summary>
    public static void Stop(string extension)
    {
        Host? host;
        lock (Running)
        {
            Running.Remove(extension, out host);
        }
        host?.End();
    }

    /// <summary>The process of an extension's host, where one runs.</summary>
    public static int? ProcessOf(string extension)
    {
        lock (Running)
        {
            return Running.TryGetValue(extension, out Host? host) ? host.Id : null;
        }
    }

    private sealed class Host(string assembly)
    {
        private readonly SemaphoreSlim turn = new(1, 1);
        private Process? process;
        private volatile bool ended;

        public bool Ended => ended;

        public int? Id => ended ? null : process?.Id;

        [VerbatimWords("why a host stopped, which the log alone reads: the person is told HostStopped")]
        public async Task<ExecuteResponse> AskAsync(ExecuteRequest request)
        {
            using CancellationTokenSource limit = new(Longest);
            await turn.WaitAsync(limit.Token);
            try
            {
                Process started = process ??= Start();
                await started.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request, Wire.Options).AsMemory(), limit.Token);
                await started.StandardInput.FlushAsync(limit.Token);
                string line = await ChildProcesses.Output(started).ReadLineAsync(limit.Token)
                    ?? throw new IOException("the host ended without answering");
                return JsonSerializer.Deserialize<ExecuteResponse>(line, Wire.Options) is { } answer && answer.Id == request.Id
                    ? answer
                    : throw new IOException("the host answered something else");
            }
            finally
            {
                turn.Release();
            }
        }

        private Process Start()
        {
            ProcessStartInfo start = ChildProcesses.HelperCommand(HostPath, [assembly]);
            start.RedirectStandardInput = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            start.StandardOutputEncoding = new UTF8Encoding(false);
            start.StandardErrorEncoding = new UTF8Encoding(false);
            Process started = ChildProcesses.Start(start);
            // A host that ends by itself gives way to a new one at the next command.
            started.EnableRaisingEvents = true;
            started.Exited += (_, _) => ended = true;
            IdeErrors.Observe(ChildProcesses.Hear(started, errors: line => IdeErrors.Write($"Extensions: {line}"), longest: 4096));
            return started;
        }

        public void End()
        {
            ended = true;
            if (process is { } running)
            {
                ChildProcesses.Kill(running);
                running.WaitForExit(TimeSpan.FromSeconds(5));
            }
        }
    }
}
