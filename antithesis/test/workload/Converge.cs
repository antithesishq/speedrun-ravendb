using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Antithesis.SDK;
using Raven.Client.Documents;
using Raven.Client.Documents.Operations;

namespace RavenAntithesis;

/// <summary>A shared, overwritable document for Guarantee 5. Its checksum ties its payload to its id and stamp.</summary>
public sealed class ConvergeDoc
{
    public string Stamp { get; set; } = "";
    public string Writer { get; set; } = "";
    public int Seq { get; set; }
    public string Payload { get; set; } = "";
    public string Checksum { get; set; } = "";
}

/// <summary>One ledger line for Guarantee 5: the intent to write one stamp to one shared id, or its outcome.</summary>
public sealed class ConvergeRecord
{
    public string Id { get; set; } = "";
    public string Stamp { get; set; } = "";
    public string Phase { get; set; } = ""; // "intent", "acked" or "ambiguous"
    public string Mode { get; set; } = "";
    public int Attempts { get; set; }
}

/// <summary>
/// Shared code for Guarantee 5 (replicas converge): the shared document pool, content checks, per-node
/// statistics and per-node document maps.
///
/// Shared documents are <c>converge/0</c> … <c>converge/11</c>; every writer in the run overwrites them with
/// plain (non-cluster-wide) sessions and no concurrency check, so the same id is written concurrently
/// through different nodes and replication has real conflicts to resolve. A document map is a node's full
/// list of documents (ids and change vectors) read with a streaming request to that node only (topology
/// updates off, so no failover); change vectors are compared with their entries sorted.
///
/// Checks: none here (helpers only); callers assert.
/// </summary>
public static class ConvergeCommon
{
    public const string LedgerKind = "replicas-converge";
    public const string Prefix = "converge/";
    public const int PoolSize = 12;

    public static string PoolId(int k) => $"{Prefix}{k}";

    public static string Hash(string id, string stamp, string payload) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id + "|" + stamp + "|" + payload)))[..32].ToLowerInvariant();

    /// <summary>True when a shared document is internally consistent: its checksum matches its id, stamp and payload.</summary>
    public static bool WellFormed(string id, ConvergeDoc d) =>
        d.Stamp.Length > 0 && d.Checksum == Hash(id.ToLowerInvariant(), d.Stamp, d.Payload);

    public static JsonObject Details(string check) => new()
    {
        ["guarantee"] = "guarantee-5",
        ["property"] = "replicas-converge",
        ["check"] = check,
    };

    /// <summary>Change vector with its entries sorted, so equal vectors compare equal whatever their entry order.</summary>
    public static string NormalizeCv(string? cv) =>
        string.Join(",", (cv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .OrderBy(e => e, StringComparer.Ordinal));

    /// <summary>Node tags that contributed to a change vector (entries look like <c>A:12-dbid</c>; RAFT/TRXN entries are not nodes).</summary>
    public static HashSet<string> NodeTags(string cv) =>
        cv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.Split(':')[0])
            .Where(t => t.Length > 0 && t != "RAFT" && t != "TRXN" && t != "MOVE" && t != "SINK")
            .ToHashSet();

    /// <summary>One node's documents: id (lower case) to sorted change vector, plus the content of shared documents.</summary>
    public sealed record NodeMap(Dictionary<string, string> Cvs, Dictionary<string, ConvergeDoc> Shared);

    /// <summary>Stream every document on one node; null if the node didn't answer in full.</summary>
    public static async Task<NodeMap?> TryReadMapAsync(IDocumentStore nodeStore, string who)
    {
        try
        {
            return await Common.Bounded(ReadMapAsync(nodeStore), who, "Stream");
        }
        catch (Exception e)
        {
            Common.Log(who, $"stream from {nodeStore.Urls[0]} failed: {Common.Brief(e)}");
            return null;
        }
    }

    private static async Task<NodeMap> ReadMapAsync(IDocumentStore nodeStore)
    {
        var cvs = new Dictionary<string, string>(StringComparer.Ordinal);
        var shared = new Dictionary<string, ConvergeDoc>(StringComparer.Ordinal);
        using var session = nodeStore.OpenAsyncSession();
        // An empty startsWith streams every document in the database (reverse etag order).
        await using var it = await session.Advanced.StreamAsync<ConvergeDoc>(startsWith: "");
        while (await it.MoveNextAsync())
        {
            var id = it.Current.Id.ToLowerInvariant();
            cvs[id] = NormalizeCv(it.Current.ChangeVector);
            if (id.StartsWith(Prefix, StringComparison.Ordinal) && it.Current.Document is not null)
                shared[id] = it.Current.Document;
        }
        return new NodeMap(cvs, shared);
    }

    /// <summary>Statistics from one node; null if it didn't answer.</summary>
    public static async Task<DatabaseStatistics?> TryStatsAsync(IDocumentStore nodeStore, string who)
    {
        try
        {
            return await Common.Bounded(nodeStore.Maintenance.SendAsync(new GetStatisticsOperation()), who, "GetStatistics");
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Per-node stores with failover off and the HTTP cache off, so every answer is that node's current state.</summary>
    public static Dictionary<string, IDocumentStore> NodeStores() =>
        Config.Nodes.ToDictionary(u => u, u => Common.NodeStore(u, s => s.Conventions.MaxHttpCacheSize = new Sparrow.Size(0, Sparrow.SizeUnit.Bytes)));
}

/// <summary>
/// Overwrites a small pool of shared documents with ordinary sessions so replicas have concurrent changes to
/// merge, records every attempt, and reads each acknowledged write back (Guarantee 5: replicas converge).
///
/// Two styles, one per test command:
/// - <c>failover</c>: one store over all nodes with the client's built-in failover. Each <c>SaveChanges</c> is
///   tried once; any exception is an unknown outcome (the executor may have re-sent the batch to another
///   node, so it may even have applied twice). The read-back uses the same store and may be served by any
///   node, so only content is checked.
/// - <c>pinned</c>: one store per node with failover off; each write goes to a randomly chosen node, and on an
///   unknown outcome the same document (same stamp, same content) is re-sent to another random node, up to
///   three attempts. Writing to whichever node the client picks is how multi-master writes reach RavenDB,
///   so concurrent writers produce genuine replication conflicts. The read-back goes to the node that
///   acknowledged the write: a node that acknowledged a write has that id from then on (shared ids are
///   never deleted), holding this write or a newer one.
///
/// Each invocation draws the number of writes, a payload size and a contention level (all twelve ids, or a
/// hot set of two) from menus. The intent (id and stamp) is appended to this instance's ledger file on the
/// shared volume before the write, and the outcome (acked or ambiguous) after it, so the end-of-run check
/// can tell which contents were ever attempted and which ids were acknowledged.
///
/// Checks (Guarantee 5):
/// - Always: a shared document read back is well-formed (its checksum matches its id, stamp and payload).
/// - Always (pinned style): the node that acknowledged a write still has the document right after.
/// - Sometimes (pinned style): the read on the acknowledging node returned a concurrent writer's newer value.
/// - Sometimes (failover style): a write to a shared document was acknowledged after a client failover.
/// </summary>
public static class ConvergeDriver
{
    private static readonly TimeSpan WriteBudget = TimeSpan.FromSeconds(120);

    public static async Task<int> RunAsync(string mode)
    {
        var who = $"converge-{mode}";
        var writer = Common.RandomHex()[..10];
        var ledger = new Ledger(ConvergeCommon.LedgerKind, $"{mode}-{writer}");
        var rng = Common.SeededRandom();

        var writes = Common.Pick(4, 16, 48);
        var size = Common.Pick(0, 16, 2047, 2048, 4096, 8192); // at most 8 KiB: the servers share a ~5 GB simulated disk
        var hot = Common.Pick(ConvergeCommon.PoolSize, ConvergeCommon.PoolSize, 2);
        var pause = Common.Pick(0, 50, 500);

        var failedRequests = 0;
        using var cluster = Common.ClusterStore(configure: s => s.OnFailedRequest += (_, _) => Interlocked.Increment(ref failedRequests));
        var nodeStores = ConvergeCommon.NodeStores();
        Common.Log(who, $"writer={writer} writes={writes} size={size} hot={hot} pause={pause}ms");

        int acked = 0, ambiguous = 0, newer = 0, inconclusive = 0;
        var started = DateTime.UtcNow;
        for (var seq = 0; seq < writes && DateTime.UtcNow - started < WriteBudget; seq++)
        {
            var id = ConvergeCommon.PoolId(Common.Pick(Enumerable.Range(0, hot).ToArray()));
            var stamp = $"{writer}-{seq}";
            var payload = RandomPayload(rng, size);
            var doc = new ConvergeDoc { Stamp = stamp, Writer = writer, Seq = seq, Payload = payload, Checksum = ConvergeCommon.Hash(id, stamp, payload) };
            ledger.Append(new ConvergeRecord { Id = id, Stamp = stamp, Phase = "intent", Mode = mode });

            var maxAttempts = mode == "pinned" ? 3 : 1;
            var attempts = 0;
            string? ackNode = null;
            var failedBefore = Volatile.Read(ref failedRequests);
            Exception? lastError = null;
            while (ackNode is null && attempts < maxAttempts)
            {
                attempts++;
                var node = Common.Pick(Config.Nodes);
                var store = mode == "pinned" ? nodeStores[node] : cluster;
                try
                {
                    using var scope = Common.OpenSession(store, who);
                    var session = scope.Session;
                    await session.StoreAsync(new ConvergeDoc { Stamp = doc.Stamp, Writer = doc.Writer, Seq = doc.Seq, Payload = doc.Payload, Checksum = doc.Checksum }, id);
                    await scope.Call(session.SaveChangesAsync(), "SaveChanges");
                    ackNode = mode == "pinned" ? node : "cluster";
                }
                catch (Exception e)
                {
                    lastError = e;
                    if (attempts < maxAttempts)
                        await Task.Delay(TimeSpan.FromMilliseconds(Common.Pick(200, 1000)));
                }
            }
            ledger.Append(new ConvergeRecord { Id = id, Stamp = stamp, Phase = ackNode is null ? "ambiguous" : "acked", Mode = mode, Attempts = attempts });
            if (ackNode is null)
            {
                ambiguous++;
                if (ambiguous <= 3)
                    Common.Log(who, $"{id} stamp {stamp}: unknown outcome after {attempts} attempt(s): {Common.Brief(lastError!)}");
                continue;
            }
            acked++;

            if (mode == "failover")
            {
                var fd = ConvergeCommon.Details("shared-write-acknowledged");
                fd["id"] = id;
                fd["failed_requests"] = Volatile.Read(ref failedRequests) - failedBefore;
                Assert.Sometimes(Volatile.Read(ref failedRequests) > failedBefore,
                    "write to a shared document acknowledged after a client failover", fd);
            }

            // Read back: pinned style from the node that acknowledged, failover style through the cluster store.
            ConvergeDoc? got;
            try
            {
                using var scope = Common.OpenSession(mode == "pinned" ? nodeStores[ackNode] : cluster, who);
                got = await scope.Call(scope.Session.LoadAsync<ConvergeDoc>(id), "Load");
            }
            catch (Exception)
            {
                inconclusive++; // node unavailable or document in conflict right now: nothing to conclude
                continue;
            }

            var d = ConvergeCommon.Details("shared-read-back");
            d["id"] = id;
            d["stamp"] = stamp;
            d["mode"] = mode;
            d["node"] = ackNode;
            d["attempts"] = attempts;
            d["found"] = got is not null;
            d["read_stamp"] = got?.Stamp;
            if (mode == "pinned")
                Assert.Always(got is not null, "shared document missing on the node that acknowledged its write", d);
            if (got is null)
                continue;
            Assert.Always(ConvergeCommon.WellFormed(id, got), "shared document read back with inconsistent content", d);
            if (mode == "pinned")
            {
                var isNewer = got.Stamp != stamp;
                if (isNewer)
                    newer++;
                Assert.Sometimes(isNewer, "read on the acknowledging node returned a concurrent writer's newer value", d);
            }

            if (pause > 0)
                await Task.Delay(pause);
        }

        Common.Log(who, $"done: acked={acked} ambiguous={ambiguous} newerOnReadBack={newer} inconclusive={inconclusive} failedRequests={failedRequests}");
        foreach (var s in nodeStores.Values)
            Common.SafeDispose(s, "dispose");
        return 0;
    }

    private static string RandomPayload(System.Random rng, int size)
    {
        const string alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";
        var chars = new char[size];
        for (var i = 0; i < size; i++)
            chars[i] = alphabet[rng.Next(alphabet.Length)];
        return new string(chars);
    }
}

/// <summary>
/// After faults stop, waits for every node to hold the same documents and then checks every acknowledged
/// write recorded in the ledger is on every node (Guarantee 5: replicas converge).
///
/// Runs as an <c>eventually_</c> command, so it starts after every driver has stopped; order comes from the
/// command phase. Phase 1 (liveness): every 5 s it asks each node directly (no failover) for its statistics;
/// when every node answers with the same document count and no conflicts, it streams every document from
/// each node and compares the maps id → change vector. It stops when the maps are identical, or when the
/// 300 s window ends (replication reconnect backoff is capped at 30 s by Replication.RetryMaxTimeoutInSec,
/// so a healthy cluster converges in well under half of that); divergence is asserted only at the end of
/// the window, from one final read of every node. If some node never answers, nothing is asserted about
/// convergence (availability belongs to Guarantee 6). Phase 2 (safety), on the last full set of maps:
/// every acknowledged write in the shared ledger (Guarantee 1 write-once documents, Guarantee 2 accounts
/// and transfer records, and this guarantee's shared documents) must be on every node, and every shared
/// document's content must be well-formed and one that some writer attempted. Writes with an unknown
/// outcome may be absent, but the map comparison requires them to be absent everywhere or present
/// everywhere with the same change vector. Guarantee 4 groups are deleted and recreated, so they are
/// covered by the map comparison only.
///
/// Checks (Guarantee 5):
/// - Always: every node holds the same documents with the same change vectors within the window.
/// - Always: no node holds unresolved document conflicts at the end of the window.
/// - Always: every acknowledged write recorded in the ledger is on every node.
/// - Always: every shared document on every node is well-formed and has content some writer attempted.
/// - Sometimes: the nodes still differed when the check started (there was something to converge).
/// - Sometimes: a converged document carries changes made through more than one node.
/// </summary>
public static class ConvergeEventually
{
    private const string Who = "replicas-converge-eventually";
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(300);
    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(5);

    public static async Task<int> RunAsync()
    {
        var start = DateTime.UtcNow;
        var deadline = start + Window;
        var nodeStores = ConvergeCommon.NodeStores();
        var nodes = Config.Nodes;

        int polls = 0;
        bool? firstDiffered = null;
        Dictionary<string, ConvergeCommon.NodeMap>? maps = null;
        Dictionary<string, DatabaseStatistics?> stats = new();
        List<string> diff = new();
        var converged = false;
        while (true)
        {
            polls++;
            var final = DateTime.UtcNow >= deadline;
            (stats, maps, diff) = await ReadAllAsync(nodeStores, force: final);
            var answering = stats.Values.Where(s => s is not null).ToList();
            if (firstDiffered is null && answering.Count >= 2)
                firstDiffered = diff.Count > 0 || answering.Select(s => s!.CountOfDocuments).Distinct().Count() > 1
                                || answering.Any(s => s!.CountOfConflicts > 0);
            converged = maps is not null && diff.Count == 0 && stats.Values.All(s => s is not null && s.CountOfConflicts == 0);
            if (converged || final)
                break;
            await Task.Delay(Poll);
        }
        var elapsed = (DateTime.UtcNow - start).TotalSeconds;

        var sd = ConvergeCommon.Details("convergence-started");
        sd["first_poll_differed"] = firstDiffered;
        Assert.Sometimes(firstDiffered == true, "replicas still differed when the convergence check started", sd);

        var allAnswered = maps is not null && stats.Values.All(s => s is not null);
        if (!allAnswered)
        {
            Common.Log(Who, $"unresolved: some node never answered within {Window.TotalSeconds}s (polls={polls}); " +
                            $"answered stats: {string.Join(",", stats.Where(kv => kv.Value is not null).Select(kv => kv.Key))}");
            Dispose(nodeStores);
            return 0;
        }

        var cd = ConvergeCommon.Details("converged-within-window");
        cd["polls"] = polls;
        cd["elapsed_s"] = Math.Round(elapsed, 1);
        cd["window_s"] = Window.TotalSeconds;
        cd["doc_counts"] = new JsonArray(nodes.Select(n => (JsonNode)JsonValue.Create(maps![n].Cvs.Count)!).ToArray());
        cd["differences"] = diff.Count;
        cd["sample"] = new JsonArray(diff.Take(10).Select(s => (JsonNode)JsonValue.Create(s)!).ToArray());
        Assert.Always(diff.Count == 0, "replicas did not converge within the window after faults stopped", cd);

        var conflicts = stats.ToDictionary(kv => kv.Key, kv => kv.Value!.CountOfConflicts);
        var xd = ConvergeCommon.Details("no-conflicts-after-window");
        xd["conflicts"] = new JsonObject(conflicts.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)JsonValue.Create(kv.Value))));
        Assert.Always(conflicts.Values.All(c => c == 0), "nodes hold unresolved document conflicts after the convergence window", xd);

        Common.Log(Who, $"converged={converged} polls={polls} elapsed={elapsed:F0}s docs={string.Join("/", nodes.Select(n => maps![n].Cvs.Count))} " +
                        $"differences={diff.Count} conflicts={conflicts.Values.Sum()}");

        CheckLedger(maps!);

        if (converged)
        {
            var multi = maps![nodes[0]].Cvs.Values.Count(cv => ConvergeCommon.NodeTags(cv).Count > 1);
            var md = ConvergeCommon.Details("multi-node-history");
            md["docs_with_multi_node_change_vectors"] = multi;
            Assert.Sometimes(multi > 0, "a converged document carries changes made through more than one node", md);
        }

        Dispose(nodeStores);
        return 0;
    }

    /// <summary>
    /// One read of every node: statistics, then (when every node answered with equal counts, or always when
    /// <paramref name="force"/> is set for the final read) the full document maps. Returns the statistics, the maps (null unless every node streamed in full) and a list of
    /// differences between the maps.
    /// </summary>
    private static async Task<(Dictionary<string, DatabaseStatistics?>, Dictionary<string, ConvergeCommon.NodeMap>?, List<string>)> ReadAllAsync(
        Dictionary<string, IDocumentStore> nodeStores, bool force)
    {
        var stats = new Dictionary<string, DatabaseStatistics?>();
        foreach (var (url, store) in nodeStores)
            stats[url] = await ConvergeCommon.TryStatsAsync(store, Who);
        var diff = new List<string>();
        if (stats.Values.Any(s => s is null))
            return (stats, null, diff);
        var counts = stats.Values.Select(s => s!.CountOfDocuments).Distinct().ToList();
        if (counts.Count > 1)
        {
            diff.Add("document counts differ: " + string.Join(",", stats.Select(kv => $"{Short(kv.Key)}={kv.Value!.CountOfDocuments}")));
            if (!force)
                return (stats, null, diff); // not converged yet; stream only when counts agree or at the end of the window
        }

        var maps = new Dictionary<string, ConvergeCommon.NodeMap>();
        foreach (var (url, store) in nodeStores)
        {
            var m = await ConvergeCommon.TryReadMapAsync(store, Who);
            if (m is null)
                return (stats, null, diff);
            maps[url] = m;
        }

        var allIds = maps.Values.SelectMany(m => m.Cvs.Keys).ToHashSet(StringComparer.Ordinal);
        foreach (var id in allIds.OrderBy(i => i, StringComparer.Ordinal))
        {
            var per = maps.Select(kv => kv.Value.Cvs.TryGetValue(id, out var cv) ? cv : null).ToList();
            if (per.Distinct().Count() > 1)
                diff.Add($"{id}: " + string.Join(" | ", maps.Keys.Zip(per, (u, cv) => $"{Short(u)}={cv ?? "absent"}")));
        }
        return (stats, maps, diff);
    }

    /// <summary>Phase 2: every acknowledged write in the ledger is on every node; shared documents hold attempted, well-formed content.</summary>
    private static void CheckLedger(Dictionary<string, ConvergeCommon.NodeMap> maps)
    {
        var expected = new List<(string Source, string Id)>();
        expected.AddRange(Ledger.ReadAll<WriteRecord>(AckedWritesCommon.LedgerKind)
            .Where(r => r.Outcome == "acked").Select(r => ("guarantee-1 write-once document", r.Id)));
        foreach (var r in Ledger.ReadAll<CtxRecord>(ClusterTxCommon.LedgerKind).Where(r => r.Phase == "acked"))
        {
            if (r.Kind == "open")
                expected.Add(("guarantee-2 account", r.Account));
            else if (r.Kind == "transfer")
                expected.Add(("guarantee-2 transfer record", $"ledger/{r.OpId}"));
        }
        var convergeRecords = Ledger.ReadAll<ConvergeRecord>(ConvergeCommon.LedgerKind);
        expected.AddRange(convergeRecords.Where(r => r.Phase == "acked").Select(r => ("guarantee-5 shared document", r.Id)));
        var unique = expected.Select(e => (e.Source, Id: e.Id.ToLowerInvariant())).Distinct().ToList();
        var attempted = convergeRecords.Where(r => r.Phase == "intent")
            .Select(r => (r.Id.ToLowerInvariant(), r.Stamp)).ToHashSet();

        foreach (var (url, map) in maps)
        {
            var missing = unique.Where(e => !map.Cvs.ContainsKey(e.Id)).ToList();
            var d = ConvergeCommon.Details("acknowledged-on-every-node");
            d["node"] = url;
            d["acknowledged_ids"] = unique.Count;
            d["missing"] = missing.Count;
            d["sample"] = new JsonArray(missing.Take(10).Select(m => (JsonNode)JsonValue.Create($"{m.Source}: {m.Id}")!).ToArray());
            Assert.Always(missing.Count == 0, "acknowledged write missing on a node after the convergence window", d);

            var bad = map.Shared.Where(kv => !ConvergeCommon.WellFormed(kv.Key, kv.Value) || !attempted.Contains((kv.Key, kv.Value.Stamp)))
                .Select(kv => $"{kv.Key}={kv.Value.Stamp}").ToList();
            var bd = ConvergeCommon.Details("shared-content-attempted");
            bd["node"] = url;
            bd["shared_docs"] = map.Shared.Count;
            bd["bad"] = bad.Count;
            bd["sample"] = new JsonArray(bad.Take(10).Select(b => (JsonNode)JsonValue.Create(b)!).ToArray());
            Assert.Always(bad.Count == 0, "shared document holds content no writer attempted after convergence", bd);
            Common.Log(Who, $"{Short(url)}: acknowledged ids checked={unique.Count} missing={missing.Count} shared docs={map.Shared.Count} bad={bad.Count}");
        }
    }

    private static string Short(string url) => new Uri(url).Host;

    private static void Dispose(Dictionary<string, IDocumentStore> stores)
    {
        foreach (var s in stores.Values)
            Common.SafeDispose(s, "dispose");
    }
}
