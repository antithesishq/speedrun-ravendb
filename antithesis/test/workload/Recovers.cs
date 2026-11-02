using System.Text.Json.Nodes;
using Antithesis.SDK;
using Raven.Client.Documents;
using Raven.Client.Documents.Operations;
using Raven.Client.Documents.Session;

namespace RavenAntithesis;

/// <summary>
/// After faults stop, checks that the cluster serves clients again within 120 s (Guarantee 6).
///
/// How it works: the command's window starts when it starts. It repeats one recovery attempt, sleeping 2 s
/// after a failed one, until an attempt succeeds and every server has answered, or the window ends. Each
/// attempt opens a fresh failover-capable <c>DocumentStore</c> over all three URLs (15 s request timeout),
/// so no stale topology or failed-node state from the fault period carries over, and:
/// (1) stores a new <c>recovery/doc/&lt;uuid&gt;</c> with an ordinary single-node session and reads it back in a
/// new session; (2) stores a new <c>recovery/cw/&lt;uuid&gt;</c> with a cluster-wide session, which needs a Raft
/// leader, and reads it back. A read that misses is retried for up to 4 s (the read may land on another node
/// after a failover and lag replication by a moment). Every attempt uses fresh ids, so an attempt with an
/// unknown outcome (timeout, failover, 5xx) is simply abandoned: its writes may or may not exist and are
/// never checked. Separately, each attempt asks every server that hasn't answered yet for its database
/// statistics through a single-node store: a server still unreachable at the end of the window is a
/// failure, not a reason to skip the check. Every client call is cut off at the window's end.
///
/// Checks (Guarantee 6):
/// - Always: a document write and read, and a cluster-wide write and read, succeeded within the window.
/// - Always: every server answered a database request within the window.
/// - Sometimes: the first recovery attempt failed and a later one succeeded.
/// </summary>
public static class RecoversEventually
{
    private const string Who = "recovers-after-faults-eventually";
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(2);
    private const int ReadTries = 3;

    private static JsonObject Details(string check) => new()
    {
        ["guarantee"] = "guarantee-6",
        ["property"] = "recovers-after-faults",
        ["check"] = check,
    };

    private sealed class Probe
    {
        public string Token { get; set; } = "";
    }

    public static async Task<int> RunAsync()
    {
        var start = DateTime.UtcNow;
        var deadline = start + Window;
        var answered = new HashSet<string>();
        var attempts = 0;
        var recovered = false;
        bool? firstFailed = null;
        string lastError = "";

        while (true)
        {
            attempts++;
            if (!recovered)
            {
                var (ok, why) = await AttemptAsync(deadline);
                recovered = ok;
                firstFailed ??= !ok;
                if (!ok)
                    lastError = why;
            }
            foreach (var url in Config.Nodes.Where(u => !answered.Contains(u)).ToList())
                if (await NodeAnswersAsync(url, deadline))
                    answered.Add(url);

            var allAnswered = answered.Count == Config.Nodes.Length;
            if (recovered && allAnswered)
                break;
            if (DateTime.UtcNow + Pause >= deadline)
                break;
            if (attempts == 1 || attempts % 10 == 0)
                Common.Log(Who, $"attempt {attempts}: recovered={recovered} answered={answered.Count}/{Config.Nodes.Length} last error: {lastError}");
            await Task.Delay(Pause);
        }
        var elapsed = Math.Round((DateTime.UtcNow - start).TotalSeconds, 1);
        var silent = Config.Nodes.Where(u => !answered.Contains(u)).ToArray();

        var rd = Details("client-recovered-within-window");
        rd["attempts"] = attempts;
        rd["elapsed_s"] = elapsed;
        rd["window_s"] = Window.TotalSeconds;
        rd["last_error"] = lastError;
        Assert.Always(recovered, "cluster recovered within the window after faults stopped", rd);

        var nd = Details("every-server-answered-within-window");
        nd["elapsed_s"] = elapsed;
        nd["window_s"] = Window.TotalSeconds;
        nd["unreachable"] = new JsonArray(silent.Select(u => (JsonNode)JsonValue.Create(u)!).ToArray());
        Assert.Always(silent.Length == 0, "every server answered within the window after faults stopped", nd);

        var sd = Details("recovered-after-failed-attempt");
        sd["attempts"] = attempts;
        sd["first_attempt_failed"] = firstFailed;
        Assert.Sometimes(recovered && firstFailed == true, "first recovery attempt failed and a later one succeeded", sd);

        Common.Log(Who, $"recovered={recovered} attempts={attempts} elapsed={elapsed}s unreachable=[{string.Join(",", silent)}]" +
                        (recovered ? "" : $" last error: {lastError}"));
        return 0;
    }

    /// <summary>
    /// One recovery attempt through a fresh cluster store: single-node write and read, then cluster-wide write
    /// and read. Returns false with a reason on any error, a missing read or the window's end; never throws.
    /// </summary>
    private static async Task<(bool, string)> AttemptAsync(DateTime deadline)
    {
        IDocumentStore? store = null;
        try
        {
            store = Common.ClusterStore();
            var single = await WriteThenReadAsync(store, $"recovery/doc/{Common.RandomHex()}", null, deadline);
            if (single is not null)
                return (false, "document probe: " + single);
            var cw = new SessionOptions { TransactionMode = TransactionMode.ClusterWide };
            var cluster = await WriteThenReadAsync(store, $"recovery/cw/{Common.RandomHex()}", cw, deadline);
            if (cluster is not null)
                return (false, "cluster-wide probe: " + cluster);
            return (true, "");
        }
        catch (Exception e)
        {
            return (false, Common.Brief(e));
        }
        finally
        {
            try { store?.Dispose(); } catch { /* disposing a store mid-fault may throw */ }
        }
    }

    /// <summary>Stores a new probe and reads it back in a new session; returns null on success, else why not.</summary>
    private static async Task<string?> WriteThenReadAsync(IDocumentStore store, string id, SessionOptions? options, DateTime deadline)
    {
        var token = Common.RandomHex();
        using (var session = options is null ? store.OpenAsyncSession() : store.OpenAsyncSession(options))
        {
            await session.StoreAsync(new Probe { Token = token }, id);
            await UntilDeadline(session.SaveChangesAsync(), deadline);
        }
        for (var i = 0; i < ReadTries; i++)
        {
            using (var session = store.OpenAsyncSession())
            {
                var probe = await UntilDeadline(session.LoadAsync<Probe>(id), deadline);
                if (probe is not null && probe.Token == token)
                    return null;
                if (probe is not null)
                    return $"read {id} with token {probe.Token}, wrote {token}";
            }
            if (i + 1 < ReadTries)
                await Task.Delay(Pause);
        }
        return $"wrote {id} but it was not readable after {ReadTries} reads";
    }

    /// <summary>True if the server at <paramref name="url"/> answers a database statistics request before the deadline.</summary>
    private static async Task<bool> NodeAnswersAsync(string url, DateTime deadline)
    {
        try
        {
            using var store = Common.NodeStore(url);
            await UntilDeadline(store.Maintenance.SendAsync(new GetStatisticsOperation()), deadline);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static async Task UntilDeadline(Task call, DateTime deadline)
    {
        var left = deadline - DateTime.UtcNow;
        if (left <= TimeSpan.Zero)
            throw new TimeoutException("recovery window ended");
        await call.WaitAsync(left < Common.CallGuard ? left : Common.CallGuard);
    }

    private static async Task<T> UntilDeadline<T>(Task<T> call, DateTime deadline)
    {
        await UntilDeadline((Task)call, deadline);
        return await call;
    }
}
