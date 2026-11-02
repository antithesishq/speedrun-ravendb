using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Antithesis.SDK;
using Raven.Client.Documents;
using Raven.Client.Http;

namespace RavenAntithesis;

/// <summary>A write-once document for Guarantee 1. Its content is fixed by its id, size and seed.</summary>
public sealed class DurableDoc
{
    public string? Id { get; set; }
    public string Writer { get; set; } = "";
    public int Seq { get; set; }
    public int Size { get; set; }
    public string Payload { get; set; } = "";
    public string Checksum { get; set; } = "";
}

/// <summary>One ledger line: the outcome of one write-once document's write.</summary>
public sealed class WriteRecord
{
    public string Id { get; set; } = "";
    public string Outcome { get; set; } = ""; // "acked" or "ambiguous"
    public string Mode { get; set; } = "";
    public int Size { get; set; }
    public string Checksum { get; set; } = "";
    public int Attempts { get; set; }
    public bool FailedOver { get; set; }
}

/// <summary>
/// Shared code for Guarantee 1 (acknowledged writes survive): document construction, content checks and
/// per-node probing.
///
/// Documents live under <c>durable/</c>, one id per logical write, and are never updated or deleted, so
/// any copy of a document that exists must have exactly the content it was written with: a failover
/// re-send or an application re-send of the same write produces the same content again. A miss on the
/// node that served a read is not a loss (replication is asynchronous and a read may go to another
/// node), so a miss is resolved by asking every node directly; a write counts as lost only when every
/// node answered and none has it.
///
/// Checks: none here (helpers only); callers assert.
/// </summary>
public static class AckedWritesCommon
{
    public const string LedgerKind = "acked-writes-survive";

    public static DurableDoc MakeDoc(string writer, int seq, int size, System.Random rng)
    {
        var id = $"durable/{writer}-{seq}";
        var chars = new char[size];
        const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        for (var i = 0; i < size; i++)
            chars[i] = alphabet[rng.Next(alphabet.Length)];
        var payload = new string(chars);
        return new DurableDoc { Id = id, Writer = writer, Seq = seq, Size = size, Payload = payload, Checksum = Hash(id, payload) };
    }

    public static DurableDoc Copy(DurableDoc d) =>
        new() { Id = d.Id, Writer = d.Writer, Seq = d.Seq, Size = d.Size, Payload = d.Payload, Checksum = d.Checksum };

    public static string Hash(string id, string payload) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id + "|" + payload)))[..32].ToLowerInvariant();

    /// <summary>True when a loaded document is exactly the one the ledger says was written.</summary>
    public static bool ContentMatches(DurableDoc got, string id, int size, string checksum) =>
        string.Equals(got.Id, id, StringComparison.OrdinalIgnoreCase)
        && got.Checksum == checksum
        && got.Payload.Length == size
        && Hash(id, got.Payload) == checksum;

    public static JsonObject Details(string check, string id) => new()
    {
        ["guarantee"] = "guarantee-1",
        ["property"] = "acked-writes-survive",
        ["check"] = check,
        ["id"] = id,
    };

    /// <summary>Split ids into load batches of at most 128 documents and about 4 MB.</summary>
    public static IEnumerable<List<WriteRecord>> Chunks(IEnumerable<WriteRecord> records)
    {
        var chunk = new List<WriteRecord>();
        long bytes = 0;
        foreach (var r in records)
        {
            if (chunk.Count > 0 && (chunk.Count >= 128 || bytes + r.Size > 4 * 1024 * 1024))
            {
                yield return chunk;
                chunk = new List<WriteRecord>();
                bytes = 0;
            }
            chunk.Add(r);
            bytes += r.Size;
        }
        if (chunk.Count > 0)
            yield return chunk;
    }

    /// <summary>One load of many ids in one request (one node), or null if the request failed.</summary>
    public static async Task<Dictionary<string, DurableDoc>?> TryLoadAsync(IDocumentStore store, IEnumerable<string> ids)
    {
        try
        {
            using var scope = Common.OpenSession(store, "acked-writes");
            return await scope.Call(scope.Session.LoadAsync<DurableDoc>(ids), "Load");
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Ask every node directly (no failover) for the given ids. For each id returns how many nodes
    /// answered and one copy found, if any. Nodes that don't answer are retried until
    /// <paramref name="deadline"/>, sleeping <paramref name="pause"/> between rounds.
    /// </summary>
    public static async Task<Dictionary<string, (int answered, DurableDoc? copy)>> ProbeNodesAsync(
        IReadOnlyDictionary<string, IDocumentStore> nodeStores, List<string> ids, DateTime deadline, TimeSpan pause)
    {
        var answeredBy = new HashSet<string>();
        var result = ids.ToDictionary(id => id, _ => (answered: 0, copy: (DurableDoc?)null), StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            foreach (var (url, store) in nodeStores)
            {
                if (answeredBy.Contains(url))
                    continue;
                var loaded = await TryLoadAsync(store, ids);
                if (loaded is null)
                    continue;
                answeredBy.Add(url);
                foreach (var id in ids)
                {
                    loaded.TryGetValue(id, out var doc);
                    var (n, copy) = result[id];
                    result[id] = (n + 1, copy ?? doc);
                }
            }
            if (answeredBy.Count == nodeStores.Count || DateTime.UtcNow >= deadline)
                return result;
            await Task.Delay(pause);
        }
    }

    public static Dictionary<string, IDocumentStore> NodeStores() =>
        Config.Nodes.ToDictionary(u => u, u => Common.NodeStore(u));
}

/// <summary>
/// Writes write-once documents with ordinary sessions, records each outcome, then reads its own
/// acknowledged writes back (Guarantee 1: acknowledged writes survive).
///
/// Two styles, one per test command:
/// - <c>failover</c>: one store over all nodes with the client's built-in topology discovery and failover.
///   Each <c>SaveChanges</c> is tried once; any exception is an unknown outcome (the executor may have
///   re-sent the batch to another node after a timeout, and the first node may have committed it too).
///   Sometimes waits for replication to one other node after the save.
/// - <c>retry</c>: one store per node with failover off, and an explicit retry loop: on an unknown
///   outcome the same documents (same ids, same content) are re-sent, each attempt to a randomly chosen
///   node, so at most one logical write exists however many attempts applied.
///
/// Each invocation draws a batch count, documents per <c>SaveChanges</c> and a payload size from menus
/// (payload sizes around Voron's 4 KB / 8 KB page boundaries and the 2 KB overflow region, at most 8 KiB).
/// Write-once documents are never deleted, so each invocation is capped at <see cref="MaxBytesPerRun"/> bytes and
/// <see cref="MaxDocsPerRun"/> documents (the batch count is cut to fit) and one SaveChanges at 256 KiB: the three
/// servers share a ~5 GB simulated disk for the whole run, and a full disk fails in ways that look like findings.
/// Every outcome is appended to this instance's ledger file on the shared volume (acked or ambiguous)
/// before the next batch starts, for the end-of-run check. After writing, the command reads every
/// write it saw acknowledged; this read starts after the acknowledgement, so it must find the document.
/// A miss on the serving node is resolved by asking each node directly. Ambiguous writes are not
/// checked here.
///
/// Checks (Guarantee 1):
/// - Always: an acknowledged write read back right after has exactly the content written.
/// - Always: an acknowledged write is never missing on every node once every node has answered.
/// - Sometimes: an acknowledged write was not yet visible on the node that served the read.
/// - Sometimes (failover style): a write was acknowledged after the client failed over from a failed node.
/// - Sometimes (retry style): a write re-sent after an unknown outcome was acknowledged.
/// </summary>
public static class AckedWritesWriter
{
    private static readonly TimeSpan WriteBudget = TimeSpan.FromSeconds(120);
    private const long MaxBytesPerRun = 512 * 1024;
    private const int MaxDocsPerRun = 512;
    private const long MaxBytesPerSave = 256 * 1024;

    public static async Task<int> RunAsync(string mode)
    {
        var who = $"acked-writes-{mode}";
        var writer = Common.RandomHex();
        var ledger = new Ledger(AckedWritesCommon.LedgerKind, $"{mode}-{writer}");
        var rng = Common.SeededRandom();

        var batches = Common.Pick(1, 4, 12, 32);
        var perSave = Common.Pick(1, 1, 2, 3, 16, 64);
        var size = Common.Pick(0, 1, 100, 2047, 2048, 4095, 4096, 4097, 8191, 8192);
        if ((long)perSave * size > MaxBytesPerSave)
            perSave = (int)Math.Max(1, MaxBytesPerSave / size);
        // Bound what one invocation adds to the disk: write-once documents are never deleted.
        var docBytes = Math.Max(size, 256L); // a document's metadata and id cost something even when the payload is empty
        batches = (int)Math.Max(1, Math.Min(batches, Math.Min(MaxDocsPerRun / perSave, MaxBytesPerRun / (perSave * docBytes))));
        var waitForReplication = mode == "failover" && Common.Pick(false, false, true);
        var maxAttempts = mode == "retry" ? Common.Pick(2, 4, 8) : 1;
        var readBalance = Common.Pick(ReadBalanceBehavior.None, ReadBalanceBehavior.RoundRobin);

        var failedRequests = 0;
        using var cluster = Common.ClusterStore(readBalance,
            s => s.OnFailedRequest += (_, _) => Interlocked.Increment(ref failedRequests));
        var nodeStores = AckedWritesCommon.NodeStores();

        Common.Log(who, $"writer={writer} batches={batches} perSave={perSave} size={size} " +
                        $"waitForReplication={waitForReplication} maxAttempts={maxAttempts} readBalance={readBalance}");

        var acked = new List<WriteRecord>();
        int ambiguous = 0, seq = 0;
        var started = DateTime.UtcNow;
        for (var b = 0; b < batches && DateTime.UtcNow - started < WriteBudget; b++)
        {
            var docs = Enumerable.Range(0, perSave).Select(_ => AckedWritesCommon.MakeDoc(writer, seq++, size, rng)).ToList();
            var attempts = 0;
            var failedOver = false;
            Exception? lastError = null;
            var ok = false;
            while (!ok && attempts < maxAttempts)
            {
                attempts++;
                var store = mode == "retry" ? nodeStores[Common.Pick(Config.Nodes)] : cluster;
                var failedBefore = Volatile.Read(ref failedRequests);
                try
                {
                    using var scope = Common.OpenSession(store, who);
                    var session = scope.Session;
                    if (waitForReplication)
                        session.Advanced.WaitForReplicationAfterSaveChanges(TimeSpan.FromSeconds(10), throwOnTimeout: true, replicas: 1);
                    foreach (var d in docs)
                        await session.StoreAsync(AckedWritesCommon.Copy(d), d.Id);
                    await scope.Call(session.SaveChangesAsync(), "SaveChanges");
                    ok = true;
                    failedOver = Volatile.Read(ref failedRequests) > failedBefore;
                }
                catch (Exception e)
                {
                    lastError = e;
                    if (attempts < maxAttempts)
                        await Task.Delay(TimeSpan.FromMilliseconds(Common.Pick(200, 1000, 3000)));
                }
            }

            var records = docs.Select(d => new WriteRecord
            {
                Id = d.Id!, Outcome = ok ? "acked" : "ambiguous", Mode = mode, Size = d.Size,
                Checksum = d.Checksum, Attempts = attempts, FailedOver = failedOver,
            }).ToList();
            ledger.AppendAll(records);

            if (ok)
            {
                acked.AddRange(records);
                var details = AckedWritesCommon.Details("write-acknowledged", docs[0].Id!);
                details["attempts"] = attempts;
                details["docs_in_save"] = docs.Count;
                details["size"] = size;
                if (mode == "failover")
                {
                    details["failed_requests"] = Volatile.Read(ref failedRequests);
                    Assert.Sometimes(failedOver, "write acknowledged after the client failed over from a failed node", details);
                }
                else
                {
                    Assert.Sometimes(attempts > 1, "write re-sent after an unknown outcome was acknowledged", details);
                }
            }
            else
            {
                ambiguous += docs.Count;
                Common.Log(who, $"batch {b}: unknown outcome after {attempts} attempt(s): {Common.Brief(lastError!)}");
            }
        }

        var (verified, inconclusive) = await VerifyOwnAsync(cluster, nodeStores, acked);
        Common.Log(who, $"done: acked={acked.Count} ambiguous={ambiguous} verified={verified} " +
                        $"inconclusive={inconclusive} failedRequests={failedRequests}");
        foreach (var s in nodeStores.Values)
            Common.SafeDispose(s, "dispose");
        return 0;
    }

    /// <summary>Read back this command's own acknowledged writes; returns (verified, inconclusive).</summary>
    private static async Task<(int, int)> VerifyOwnAsync(
        IDocumentStore cluster, IReadOnlyDictionary<string, IDocumentStore> nodeStores, List<WriteRecord> acked)
    {
        int verified = 0, inconclusive = 0;
        foreach (var chunk in AckedWritesCommon.Chunks(acked))
        {
            var ids = chunk.Select(r => r.Id).ToList();
            Dictionary<string, DurableDoc>? served = null;
            for (var i = 0; i < 4 && served is null; i++)
            {
                served = await AckedWritesCommon.TryLoadAsync(cluster, ids);
                if (served is null)
                    await Task.Delay(TimeSpan.FromSeconds(1));
            }
            if (served is null)
            {
                inconclusive += chunk.Count;
                continue;
            }

            var missing = chunk.Where(r => !served.TryGetValue(r.Id, out var d) || d is null).ToList();
            var missingDetails = AckedWritesCommon.Details("in-run-readback", chunk[0].Id);
            missingDetails["missing_on_serving_node"] = missing.Count;
            missingDetails["batch"] = chunk.Count;
            Assert.Sometimes(missing.Count > 0, "acknowledged write not yet visible on the node that served the read", missingDetails);

            var probed = missing.Count == 0
                ? new Dictionary<string, (int answered, DurableDoc? copy)>()
                : await AckedWritesCommon.ProbeNodesAsync(nodeStores, missing.Select(r => r.Id).ToList(),
                    DateTime.UtcNow + TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(2));

            foreach (var r in chunk)
            {
                served.TryGetValue(r.Id, out var doc);
                var answered = nodeStores.Count;
                if (doc is null && probed.TryGetValue(r.Id, out var p))
                    (answered, doc) = p;

                var details = AckedWritesCommon.Details("in-run-readback", r.Id);
                details["mode"] = r.Mode;
                details["attempts"] = r.Attempts;
                details["nodes_answered"] = answered;
                details["found"] = doc is not null;
                Assert.Always(!(doc is null && answered == nodeStores.Count),
                    "acknowledged write missing on every node", details);
                if (doc is not null)
                {
                    Assert.Always(AckedWritesCommon.ContentMatches(doc, r.Id, r.Size, r.Checksum),
                        "acknowledged write read back with different content", details);
                    verified++;
                }
                else
                {
                    inconclusive++;
                }
            }
        }
        return (verified, inconclusive);
    }
}

/// <summary>
/// After faults stop, reads every write any writer recorded and checks acknowledged ones all survived
/// (Guarantee 1: acknowledged writes survive).
///
/// Runs as an <c>eventually_</c> command, so it starts after every driver has stopped and after all of
/// their writes; order comes from the command phase, not from timestamps. It reads all ledger files on
/// the shared volume, loads acknowledged ids in batches through the cluster store (retrying failed
/// reads until a 5-minute deadline while the cluster recovers), and resolves any miss on the serving
/// node by asking every node directly until every node answers. If the deadline passes before every
/// node answers, the write is reported as unresolved and not asserted (availability belongs to
/// Guarantee 6). Writes with an unknown outcome may or may not exist; if present, their content must
/// still be exact.
///
/// Checks (Guarantee 1):
/// - Always: an acknowledged write is present on some node after recovery, once every node has answered.
/// - Always: an acknowledged write read after recovery has exactly the content written.
/// - Always: a write with an unknown outcome, if present after recovery, has exactly the content written.
/// - Sometimes: an acknowledged write that needed a client failover or a re-send was read back after recovery.
/// - Sometimes: a write with an unknown outcome was found applied after recovery.
/// </summary>
public static class AckedWritesEventually
{
    private const string Who = "acked-writes-eventually";

    public static async Task<int> RunAsync()
    {
        var records = Ledger.ReadAll<WriteRecord>(AckedWritesCommon.LedgerKind);
        var acked = records.Where(r => r.Outcome == "acked")
            .GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        var ackedIds = acked.Select(r => r.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ambiguous = records.Where(r => r.Outcome == "ambiguous" && !ackedIds.Contains(r.Id))
            .GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        Common.Log(Who, $"ledger: acked={acked.Count} ambiguous={ambiguous.Count}");

        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(5);
        using var cluster = Common.ClusterStore();
        var nodeStores = AckedWritesCommon.NodeStores();
        int verified = 0, unresolved = 0, hardVerified = 0;

        foreach (var chunk in AckedWritesCommon.Chunks(acked))
        {
            var ids = chunk.Select(r => r.Id).ToList();
            var served = await LoadUntilAsync(cluster, ids, deadline);
            if (served is null)
            {
                unresolved += chunk.Count;
                continue;
            }
            var missing = chunk.Where(r => !served.TryGetValue(r.Id, out var d) || d is null).Select(r => r.Id).ToList();
            var probed = missing.Count == 0
                ? new Dictionary<string, (int answered, DurableDoc? copy)>()
                : await AckedWritesCommon.ProbeNodesAsync(nodeStores, missing, deadline, TimeSpan.FromSeconds(3));

            foreach (var r in chunk)
            {
                served.TryGetValue(r.Id, out var doc);
                var answered = nodeStores.Count;
                if (doc is null && probed.TryGetValue(r.Id, out var p))
                    (answered, doc) = p;

                var details = AckedWritesCommon.Details("after-recovery", r.Id);
                details["mode"] = r.Mode;
                details["attempts"] = r.Attempts;
                details["failed_over"] = r.FailedOver;
                details["nodes_answered"] = answered;
                details["found"] = doc is not null;
                Assert.Always(!(doc is null && answered == nodeStores.Count),
                    "acknowledged write missing after recovery", details);
                if (doc is null)
                {
                    unresolved++;
                    continue;
                }
                Assert.Always(AckedWritesCommon.ContentMatches(doc, r.Id, r.Size, r.Checksum),
                    "acknowledged write has different content after recovery", details);
                verified++;
                var hard = r.FailedOver || r.Attempts > 1;
                if (hard)
                    hardVerified++;
                Assert.Sometimes(hard, "acknowledged write that needed a failover or re-send read back after recovery", details);
            }
        }

        int ambiguousPresent = 0;
        foreach (var chunk in AckedWritesCommon.Chunks(ambiguous))
        {
            var served = await LoadUntilAsync(cluster, chunk.Select(r => r.Id).ToList(), deadline);
            if (served is null)
                continue;
            var present = 0;
            foreach (var r in chunk)
            {
                if (!served.TryGetValue(r.Id, out var doc) || doc is null)
                    continue;
                present++;
                var details = AckedWritesCommon.Details("unknown-outcome-after-recovery", r.Id);
                details["mode"] = r.Mode;
                details["attempts"] = r.Attempts;
                Assert.Always(AckedWritesCommon.ContentMatches(doc, r.Id, r.Size, r.Checksum),
                    "write with unknown outcome has different content after recovery", details);
            }
            ambiguousPresent += present;
            var chunkDetails = AckedWritesCommon.Details("unknown-outcome-after-recovery", chunk[0].Id);
            chunkDetails["present"] = present;
            chunkDetails["batch"] = chunk.Count;
            Assert.Sometimes(present > 0, "write with unknown outcome found applied after recovery", chunkDetails);
        }

        Common.Log(Who, $"done: verified={verified} (after failover/re-send: {hardVerified}) unresolved={unresolved} " +
                        $"ambiguous_present={ambiguousPresent}/{ambiguous.Count}");
        foreach (var s in nodeStores.Values)
            Common.SafeDispose(s, "dispose");
        return 0;
    }

    private static async Task<Dictionary<string, DurableDoc>?> LoadUntilAsync(IDocumentStore store, List<string> ids, DateTime deadline)
    {
        while (true)
        {
            var loaded = await AckedWritesCommon.TryLoadAsync(store, ids);
            if (loaded is not null || DateTime.UtcNow >= deadline)
                return loaded;
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
