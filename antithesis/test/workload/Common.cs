using System.Text.Json;
using Raven.Client.Documents;
using Raven.Client.Http;
using SdkRandom = Antithesis.SDK.Random;

namespace RavenAntithesis;

/// <summary>
/// Shared plumbing for test commands: document stores, randomness, logging and the ledger.
///
/// Every store sets <c>Conventions.RequestTimeout</c> to 15 s: the client's default is none (a 12 h
/// HttpClient timeout), so a paused server would otherwise hang a command. All randomness goes through
/// the Antithesis SDK so timelines replay deterministically. The ledger is a directory on the shared
/// <c>ledger</c> volume (mounted at /ledger) holding one append-only JSON-lines file per command instance;
/// each line is flushed before the next operation starts, and readers skip a torn last line.
///
/// Checks: none (helpers only).
/// </summary>
public static class Common
{
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    public static string LedgerRoot => Environment.GetEnvironmentVariable("LEDGER_DIR") ?? "/ledger";

    /// <summary>A store over all nodes with the client's built-in topology discovery and failover.</summary>
    /// <param name="configure">Runs before Initialize (events such as OnFailedRequest must be attached then).</param>
    public static IDocumentStore ClusterStore(ReadBalanceBehavior readBalance = ReadBalanceBehavior.None,
        Action<DocumentStore>? configure = null)
    {
        var store = new DocumentStore { Urls = Config.Nodes, Database = Config.Database };
        store.Conventions.RequestTimeout = RequestTimeout;
        store.Conventions.ReadBalanceBehavior = readBalance;
        configure?.Invoke(store);
        return store.Initialize();
    }

    /// <summary>A store that talks to exactly one node: topology updates off, so no failover.</summary>
    /// <param name="configure">Runs before Initialize (events such as OnFailedRequest must be attached then).</param>
    public static IDocumentStore NodeStore(string url, Action<DocumentStore>? configure = null)
    {
        var store = new DocumentStore { Urls = new[] { url }, Database = Config.Database };
        store.Conventions.RequestTimeout = RequestTimeout;
        store.Conventions.DisableTopologyUpdates = true;
        configure?.Invoke(store);
        return store.Initialize();
    }

    /// <summary>
    /// Guard for one client call: RequestTimeout should end every request after 15 s, but if a call
    /// still hasn't finished after <see cref="CallGuard"/> it is abandoned and reported as a
    /// <see cref="TimeoutException"/>, an unknown outcome (the request may still apply later).
    /// </summary>
    public static readonly TimeSpan CallGuard = TimeSpan.FromSeconds(60);

    public static async Task Bounded(Task call, string who, string what, SessionScope? scope = null)
    {
        try { await call.WaitAsync(CallGuard); }
        catch (TimeoutException) when (!call.IsCompleted)
        {
            Log(who, $"client call '{what}' still running after {CallGuard.TotalSeconds}s despite RequestTimeout; abandoned");
            // Observe the abandoned call's eventual exception so it can never surface later as an unobserved task exception.
            _ = call.ContinueWith(t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            // The session that issued the call still has it in flight: its owner must not dispose it now.
            scope?.MarkAbandoned(call);
            throw new CallAbandonedException($"client call '{what}' abandoned after {CallGuard.TotalSeconds}s (outcome unknown)", call);
        }
    }

    public static async Task<T> Bounded<T>(Task<T> call, string who, string what, SessionScope? scope = null)
    {
        await Bounded((Task)call, who, what, scope);
        return await call;
    }

    /// <summary>Open a session wrapped in a <see cref="SessionScope"/> (dispose-safe after an abandoned call).</summary>
    public static SessionScope OpenSession(IDocumentStore store, string who, Raven.Client.Documents.Session.SessionOptions? options = null) =>
        new(options is null ? store.OpenAsyncSession() : store.OpenAsyncSession(options), who);

    /// <summary>
    /// True for the client's own refusal to dispose a session that still has a call in flight
    /// ("Disposing session with active async task is forbidden"): the workload's doing after
    /// <see cref="Bounded"/> abandoned a call, never a server error.
    /// </summary>
    public static bool IsClientSessionInUse(Exception e)
    {
        for (var x = e; x is not null; x = x.InnerException)
            if (x is InvalidOperationException && x.Message.Contains("Disposing session with active async task is forbidden"))
                return true;
        return false;
    }

    /// <summary>Dispose a store, logging instead of throwing (disposing mid-fault, or with an abandoned call in flight, may throw).</summary>
    public static void SafeDispose(IDisposable? d, string who)
    {
        if (d is null)
            return;
        try { d.Dispose(); }
        catch (Exception e) { Log(who, $"dispose failed (ignored): {Brief(e)}"); }
    }

    public static T Pick<T>(params T[] items) => SdkRandom.RandomChoice<T>(items);

    public static string RandomHex() => SdkRandom.GetRandom().ToString("x16");

    /// <summary>A deterministic System.Random seeded from Antithesis randomness (for bulk payload bytes).</summary>
    public static System.Random SeededRandom() => new((int)(SdkRandom.GetRandom() & 0x7fffffff));

    public static void Log(string who, string msg) => Console.WriteLine($"{DateTime.UtcNow:O} {who}: {msg}");

    /// <summary>The test command this process runs (set by Program before dispatch); names the errors file.</summary>
    public static string Command { get; set; } = "unknown";

    private static readonly object ErrorsLock = new();

    /// <summary>
    /// Append one exception (command, pid, UTC time, where it was caught, the full exception with stack) to
    /// <c>/ledger/errors/&lt;command&gt;-&lt;pid&gt;.txt</c> and fsync it, so the text survives even when stderr
    /// can't be read. Never throws.
    /// </summary>
    public static void RecordError(string where, Exception e)
    {
        try
        {
            var pid = Environment.ProcessId;
            var dir = Path.Combine(LedgerRoot, "errors");
            Directory.CreateDirectory(dir);
            var text = $"=== {DateTime.UtcNow:O} command={Command} pid={pid} where={where}\n{e}\n\n";
            var bytes = System.Text.Encoding.UTF8.GetBytes(text);
            lock (ErrorsLock)
            {
                using var fs = new FileStream(Path.Combine(dir, $"{Command}-{pid}.txt"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
        }
        catch { /* recording an error must never cause one */ }
    }

    /// <summary>
    /// True for an exception that a node fault (down, paused, restarting, partitioned, slow) can cause on the
    /// client: transport and timeout errors, the client's node-unavailable errors, the server's
    /// database/cluster-not-ready errors and concurrency rejections, or a server error whose own cause is one
    /// of those (the server wraps e.g. a TimeoutException or a shutdown cancellation as a RavenException).
    /// Anything else (an HTTP 500 with another cause, InvalidOperationException, a corrupted response,
    /// a bug in the workload) is unexpected and must surface.
    /// </summary>
    public static bool IsFaultLike(Exception e)
    {
        for (var x = e; x is not null; x = x.InnerException)
        {
            if (x is AggregateException ag && ag.InnerExceptions.Count > 0)
                return ag.InnerExceptions.All(IsFaultLike);
            switch (x)
            {
                case TimeoutException:
                case OperationCanceledException:      // includes TaskCanceledException (HttpClient timeout)
                case ObjectDisposedException:         // server shutting down a context mid-request
                case HttpRequestException:
                case System.Net.Sockets.SocketException:
                case IOException:
                case Raven.Client.Exceptions.AllTopologyNodesDownException:
                case Raven.Client.Exceptions.RequestedNodeUnavailableException:
                case Raven.Client.Exceptions.UnsuccessfulRequestException:
                case Raven.Client.Exceptions.RavenTimeoutException:
                case Raven.Client.Exceptions.ConcurrencyException:   // includes ClusterTransactionConcurrencyException
                case Raven.Client.Exceptions.Database.DatabaseDoesNotExistException:
                case Raven.Client.Exceptions.Database.DatabaseDisabledException:
                case Raven.Client.Exceptions.Database.DatabaseLoadTimeoutException:
                case Raven.Client.Exceptions.Database.DatabaseConcurrentLoadTimeoutException:
                case Raven.Client.Exceptions.Database.DatabaseNotRelevantException:
                case Raven.Client.Exceptions.Database.DatabaseIdleException:
                case Raven.Client.Exceptions.Cluster.NodeIsPassiveException:
                case Raven.Client.Exceptions.Cluster.NoLeaderException:
                    return true;
            }
            // Server-side cluster states during elections/restarts arrive by type name the client may not map.
            var m = x.Message;
            if (m.Contains("NotLeadingException") || m.Contains("NoLeaderException") || m.Contains("LeaderNotFound")
                || m.Contains("RaftIndexWaitAborted") || m.Contains("TimeoutException") || m.Contains("OperationCanceledException")
                || m.Contains("TaskCanceledException") || m.Contains("ObjectDisposedException") || m.Contains("is shutting down")
                || m.Contains("DatabaseDisabledException") || m.Contains("DatabaseLoadFailureException") || m.Contains("is being loaded")
                || m.Contains("NodeIsPassive") || m.Contains("ServiceUnavailable") || m.Contains("NotLeading")
                || m.Contains("Rachis"))
                return true;
        }
        return false;
    }

    public static string Brief(Exception e)
    {
        var msg = e.Message.Split('\n')[0];
        return $"{e.GetType().Name}: {(msg.Length > 160 ? msg[..160] + "..." : msg)}";
    }
}

/// <summary>
/// A client call <see cref="Common.Bounded"/> gave up waiting for: its outcome is unknown (it may still apply).
/// A <see cref="TimeoutException"/>, so it is fault-like.
/// </summary>
public sealed class CallAbandonedException(string message, Task call) : TimeoutException(message)
{
    public Task Call { get; } = call;
}

/// <summary>
/// Owns one async session. Calls made through <see cref="Call{T}(Task{T}, string)"/> are bounded by
/// <see cref="Common.Bounded"/>; if one is abandoned, <see cref="Dispose"/> does not dispose the session
/// synchronously (the client forbids disposing a session with a call in flight) but leaves it to the
/// abandoned call's continuation. Dispose never throws.
/// </summary>
public sealed class SessionScope(Raven.Client.Documents.Session.IAsyncDocumentSession session, string who) : IDisposable
{
    private Task? _abandoned;

    public Raven.Client.Documents.Session.IAsyncDocumentSession Session { get; } = session;

    public Task<T> Call<T>(Task<T> call, string what) => Common.Bounded(call, who, what, this);

    public Task Call(Task call, string what) => Common.Bounded(call, who, what, this);

    internal void MarkAbandoned(Task call) => _abandoned = call;

    public void Dispose()
    {
        if (_abandoned is { IsCompleted: false } t)
        {
            Common.Log(who, "session left to its abandoned call; disposed when that call ends");
            _ = t.ContinueWith(_ => Common.SafeDispose(Session, who), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return;
        }
        Common.SafeDispose(Session, who);
    }
}

/// <summary>
/// One append-only JSON-lines file per command instance under the shared ledger volume.
///
/// <c>Append</c>/<c>AppendAll</c> open, write the line(s) and flush to disk before returning, so a record exists before
/// the command starts its next operation. <c>ReadAll</c> reads every file in a ledger subdirectory and
/// skips lines that don't parse (a writer killed mid-line).
///
/// Checks: none (helper only).
/// </summary>
public sealed class Ledger
{
    private readonly string _path;

    public Ledger(string kind, string instance)
    {
        var dir = Path.Combine(Common.LedgerRoot, kind);
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, instance + ".jsonl");
    }

    public void Append<T>(T record)
    {
        var line = JsonSerializer.Serialize(record) + "\n";
        using var fs = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        var bytes = System.Text.Encoding.UTF8.GetBytes(line);
        fs.Write(bytes, 0, bytes.Length);
        fs.Flush(flushToDisk: true);
    }

    public void AppendAll<T>(IEnumerable<T> records)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var r in records)
            sb.Append(JsonSerializer.Serialize(r)).Append('\n');
        using var fs = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        var bytes = System.Text.Encoding.UTF8.GetBytes(sb.ToString());
        fs.Write(bytes, 0, bytes.Length);
        fs.Flush(flushToDisk: true);
    }

    public static List<T> ReadAll<T>(string kind)
    {
        var result = new List<T>();
        var dir = Path.Combine(Common.LedgerRoot, kind);
        if (!Directory.Exists(dir))
            return result;
        foreach (var file in Directory.GetFiles(dir, "*.jsonl"))
        {
            foreach (var line in File.ReadAllLines(file))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                try
                {
                    var r = JsonSerializer.Deserialize<T>(line);
                    if (r is not null)
                        result.Add(r);
                }
                catch (JsonException) { /* torn last line from a killed writer */ }
            }
        }
        return result;
    }
}
