using System.Text.Json.Nodes;
using Antithesis.SDK;
using Raven.Client.Documents;
using Raven.Client.Documents.Session;
using Raven.Client.Exceptions;

namespace RavenAntithesis;

/// <summary>One document of a transaction group for Guarantee 4. Every document a transaction writes carries that transaction's stamp.</summary>
public sealed class TxItem
{
    public string? Id { get; set; }
    public string Group { get; set; } = "";
    public int Item { get; set; }
    public int Size { get; set; }   // documents in the group (m)
    public int Seq { get; set; }    // the writing transaction's position in the group's history (1, 2, ...)
    public string Stamp { get; set; } = "";
    public string Payload { get; set; } = "";
}

/// <summary>Ledger line for Guarantee 4: a group that a writer created (so the end-of-run check can find it).</summary>
public sealed class TxGroupRecord
{
    public string Group { get; set; } = "";
    public int Size { get; set; }
    public bool ClusterWide { get; set; }
    public string Node { get; set; } = ""; // the one node a plain group is written through ("" for cluster-wide groups)
}

/// <summary>
/// Shared code for Guarantee 4 (transactions are all-or-nothing to readers): document ids, per-node read
/// stores and the read-and-classify step every check uses.
///
/// A group is <c>txgroups/&lt;gid&gt;/items/&lt;jj&gt;</c> for jj in 00..m-1 (zero-padded so a prefix scan of the
/// group matches nothing else). Every transaction on a group writes all m documents with one fresh stamp, or
/// deletes all m. A read is consistent when the documents it returns all carry one stamp and, for reads
/// that see storage directly (load by ids, prefix scan), when either none or all m are present. A query
/// goes through an index that may be stale, so only stamp agreement is required of it.
///
/// Checks: none here (helpers only); callers assert.
/// </summary>
public static class TxGroupsCommon
{
    public const string LedgerKind = "tx-all-or-nothing-visible";

    public static string Prefix(string gid) => $"txgroups/{gid}/items/";
    public static string ItemId(string gid, int j) => $"{Prefix(gid)}{j:D2}";
    public static string[] ItemIds(string gid, int m) => Enumerable.Range(0, m).Select(j => ItemId(gid, j)).ToArray();

    public static JsonObject Details(string check) => new()
    {
        ["guarantee"] = "guarantee-4",
        ["property"] = "tx-all-or-nothing-visible",
        ["check"] = check,
    };

    /// <summary>Per-node stores with failover off and the HTTP cache off, so every read is answered by that node's current state.</summary>
    public static Dictionary<string, IDocumentStore> ReadStores() =>
        Config.Nodes.ToDictionary(u => u, u => Common.NodeStore(u, s => s.Conventions.MaxHttpCacheSize = new Sparrow.Size(0, Sparrow.SizeUnit.Bytes)));

    public enum Style { Load, Prefix, Query }

    /// <summary>What one read of a group returned.</summary>
    public sealed record View(Style Style, int Present, int Size, string[] Stamps, int Seq, bool IdsOk)
    {
        public bool StampsAgree => Stamps.Distinct().Count() <= 1;
        /// <summary>None or all m present, ids are exactly the group's, and one stamp. Queries only need one stamp.</summary>
        public bool Consistent => Style == Style.Query ? StampsAgree : StampsAgree && IdsOk && (Present == 0 || Present == Size);
        public bool Complete => Present == Size && StampsAgree && IdsOk;

        public JsonObject Into(JsonObject d)
        {
            d["style"] = Style.ToString().ToLowerInvariant();
            d["present"] = Present;
            d["size"] = Size;
            d["stamps"] = string.Join(",", Stamps.Distinct());
            d["seq"] = Seq;
            return d;
        }
    }

    /// <summary>Reads group <paramref name="gid"/> (m documents) from one node in the given style. Throws on any client error.</summary>
    public static async Task<View> ReadAsync(IDocumentStore store, string gid, int m, Style style, string who)
    {
        using var scope = Common.OpenSession(store, who);
        var session = scope.Session;
        List<TxItem> docs;
        switch (style)
        {
            case Style.Load:
                var loaded = await scope.Call(session.LoadAsync<TxItem>(ItemIds(gid, m)), "Load group");
                docs = loaded.Values.Where(v => v is not null).ToList();
                break;
            case Style.Prefix:
                var scanned = await scope.Call(
                    session.Advanced.LoadStartingWithAsync<TxItem>(Prefix(gid), null, 0, 1024), "LoadStartingWith group");
                docs = scanned.ToList();
                break;
            default:
                var queried = await scope.Call(
                    session.Query<TxItem>().Where(x => x.Group == gid).Take(1024).ToListAsync(), "Query group");
                docs = queried.Where(x => x.Group == gid).ToList();
                break;
        }
        var expected = new HashSet<string>(ItemIds(gid, m), StringComparer.OrdinalIgnoreCase);
        var idsOk = docs.All(d => d.Id is not null && expected.Contains(d.Id) && d.Size == m)
                    && docs.Select(d => d.Id!.ToLowerInvariant()).Distinct().Count() == docs.Count;
        var stamps = docs.Select(d => d.Stamp).ToArray();
        var seq = docs.Count == 0 ? 0 : docs.Max(d => d.Seq);
        return new View(style, docs.Count, m, stamps, seq, idsOk);
    }
}

/// <summary>
/// Writes multi-document transactions to groups it alone owns and reads each group back from a randomly
/// chosen node after every acknowledged transaction (Guarantee 4: transactions are all-or-nothing to readers).
///
/// Each invocation runs 1, 2 or 4 workers. A worker owns one group at a time (a fresh id, recorded in the
/// ledger on the shared volume when created) with m drawn from {2, 4, 16} and per-document payload drawn
/// from {0, 256 B, 2 KiB} (at most 32 KiB per transaction: the servers share a 5 GB simulated disk, and a full
/// disk fails in ways that look like findings). Replication batch limits are unset by default, so a
/// transaction of any size travels as one batch; size variety only changes how many pages and overflow values it touches. A group is plain (single-node transactions; most) or cluster-wide (sometimes) for its whole life;
/// modes are never mixed on one document. Each transaction writes all m documents with one fresh stamp; the
/// last one of a group's life deletes all m with probability 1/4.
///
/// A plain group is pinned to one node, drawn when the group is created: every transaction of the group is
/// written through a store for that node alone (failover off). Plain transactions written through different
/// nodes are concurrent multi-master edits whenever replication hasn't yet carried the previous one across;
/// RavenDB resolves them per document by resolve-to-latest on <c>@last-modified</c>, which follows each
/// server's wall clock and is documented to be able to lose updates. A clock step back (an Antithesis fault)
/// then legitimately leaves a group mixed, so that is not a Guarantee 4 violation. With every version of a
/// plain group written on one node, each version's change vector descends from the previous one: replicas
/// apply them in order and never conflict, whatever the clocks do. If the home node fails (unknown outcome,
/// unreachable), the worker abandons the group and starts a fresh one; it never moves a plain group to
/// another node. Cluster-wide groups have no home node: they go through Raft, carry one change vector on every
/// node and cannot conflict, so they keep using the failover-capable store and any node.
///
/// One writer per group keeps the check sound as well: a worker keeps writing to a group only while every
/// transaction so far was acknowledged after exactly one HTTP send. After an unknown outcome or a client
/// re-send, an earlier attempt might still apply later and overlap the next transaction, so the worker moves
/// to a fresh group.
/// A concurrency error (HTTP 409) on a transaction sent exactly once is a definite refusal: nothing applied, so
/// the worker reloads and re-sends the same stamp (up to 4 times) and keeps the group. A 409 after a re-send is
/// treated as unknown.
/// Two styles:
/// - <c>failover</c>: cluster-wide groups use one store over all nodes with the client's built-in failover; plain
///   groups use their home node's store. Each transaction is sent once.
/// - <c>retry</c>: one store per node; after an unknown outcome the worker re-sends the same transaction (same
///   stamp, so every attempt that lands writes identical content) until acknowledged or out of attempts, then
///   moves to a fresh group. A cluster-wide group re-sends to a random node; a plain group re-sends only to its
///   home node (identical content on the same node creates no concurrent versions).
///
/// After each acknowledgement the worker reads its group on a random node (failover off, HTTP cache off) by a
/// random style: one load of all m ids, a prefix scan, or a collection query. Read errors are skipped.
/// Replication lag is allowed: the read may show an older transaction, or none. Ordering of consecutive
/// transactions of one group comes from Raft (cluster-wide) or from one node's change vectors (plain, pinned),
/// never from comparing modification times across nodes.
///
/// Checks (Guarantee 4):
/// - Always: a load of all m ids returns none or all of them, with one stamp.
/// - Always: a prefix scan of the group returns none or all m documents, with one stamp.
/// - Always: the documents a query returns for one group carry one stamp.
/// - Sometimes: a read on a node other than the one that acknowledged a transaction saw that transaction whole.
/// - Sometimes: a read saw an older transaction than the latest acknowledged one (replication lag).
/// - Sometimes: a cluster-wide group rewrite was rejected because the copy it was based on was behind, and re-sent.
/// - Sometimes (failover style): a multi-document transaction was acknowledged after the client re-sent it to another node
///   (cluster-wide groups only: plain groups are pinned to one node).
/// - Sometimes (retry style): a multi-document transaction re-sent after an unknown outcome was acknowledged.
/// </summary>
public static class TxGroupsDriver
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(120);

    public static async Task<int> RunAsync(string mode)
    {
        var who = $"tx-groups-{mode}";
        var run = Common.RandomHex();
        var workers = Common.Pick(1, 2, 4);
        var txs = Common.Pick(4, 16, 48);
        var maxAttempts = mode == "retry" ? Common.Pick(2, 4, 8) : 1;
        Common.Log(who, $"run={run} workers={workers} txs={txs} maxAttempts={maxAttempts}");
        var summaries = await Task.WhenAll(Enumerable.Range(0, workers)
            .Select(w => new Worker(mode, $"{run}-{w}", maxAttempts).RunAsync(txs)));
        Common.Log(who, "done: " + string.Join("; ", summaries));
        return 0;
    }

    private sealed class Worker
    {
        private readonly string _mode, _name, _who;
        private readonly int _maxAttempts;
        private readonly Ledger _ledger;
        private readonly IDocumentStore? _cluster;
        private readonly Dictionary<string, IDocumentStore> _writeNodes = new();
        private readonly Dictionary<string, IDocumentStore> _readNodes;
        private int _sends;
        private string _lastSendUrl = "";
        private int _acked, _abandoned, _reads, _groups;

        public Worker(string mode, string name, int maxAttempts)
        {
            _mode = mode;
            _name = name;
            _who = $"tx-groups-{mode}-{name}";
            _maxAttempts = maxAttempts;
            _ledger = new Ledger(TxGroupsCommon.LedgerKind, $"{mode}-{name}");
            // Count this worker's batch sends and remember which node got the last one (the one that answered
            // an acknowledged SaveChanges). Each worker has its own stores, so nothing else is counted.
            void Track(DocumentStore s) => s.OnBeforeRequest += (_, e) =>
            {
                if (!e.Url.Contains("/bulk_docs", StringComparison.OrdinalIgnoreCase))
                    return;
                Interlocked.Increment(ref _sends);
                Volatile.Write(ref _lastSendUrl, e.Url);
            };
            // Per-node stores in both styles: plain groups are written through their home node's store only.
            // The failover-capable store (failover style) is used for cluster-wide groups, so the client's
            // failover path is still exercised.
            if (mode == "failover")
                _cluster = Common.ClusterStore(configure: Track);
            foreach (var url in Config.Nodes)
                _writeNodes[url] = Common.NodeStore(url, Track);
            _readNodes = TxGroupsCommon.ReadStores();
        }

        public async Task<string> RunAsync(int txs)
        {
            var started = DateTime.UtcNow;
            try
            {
                var done = 0;
                while (done < txs && DateTime.UtcNow - started < Budget)
                {
                    try { done += await GroupLifeAsync(txs - done); }
                    catch (Exception e) when (Common.IsFaultLike(e))
                    {
                        // A node fault outside a send; the write it interrupted stays unknown. Count it so the loop ends.
                        Common.Log(_who, $"group interrupted by a fault-like error: {Common.Brief(e)}");
                        done++;
                    }
                }
            }
            finally
            {
                Common.SafeDispose(_cluster, _who);
                foreach (var s in _writeNodes.Values.Concat(_readNodes.Values))
                    Common.SafeDispose(s, _who);
            }
            return $"{_name}: groups={_groups} acked={_acked} abandoned={_abandoned} reads={_reads}";
        }

        /// <summary>Creates one group and writes up to <paramref name="budget"/> transactions to it. Returns how many were sent.</summary>
        private async Task<int> GroupLifeAsync(int budget)
        {
            var gid = $"{_name}-{Common.RandomHex()}";
            // Small menus on purpose: the three servers share a ~5 GB simulated disk for the whole run.
            var m = Common.Pick(2, 4, 16);
            var payloadSize = Common.Pick(0, 256, 2048);
            var payload = new string('p', payloadSize);
            var clusterWide = Common.Pick(false, false, false, true);
            var home = clusterWide ? "" : Common.Pick(Config.Nodes); // plain groups: the one node every transaction goes to
            var life = Math.Min(budget, Common.Pick(1, 3, 10));
            var deleteAtEnd = Common.Pick(false, false, false, true);
            _ledger.Append(new TxGroupRecord { Group = gid, Size = m, ClusterWide = clusterWide, Node = home });
            _groups++;

            var latestAcked = 0; // seq of the latest acknowledged transaction (0: none yet)
            for (var seq = 1; seq <= life; seq++)
            {
                var delete = deleteAtEnd && seq == life && seq > 1;
                var stamp = Common.RandomHex();
                var resentAfterUnknown = false;
                int unknowns = 0, rejections = 0;
                for (var attempt = 1; ; attempt++)
                {
                    var (url, sends, error) = await SendAsync(gid, m, seq, stamp, payload, clusterWide, home, delete);
                    if (error is null)
                    {
                        _acked++;
                        latestAcked = seq;
                        var d = TxGroupsCommon.Details("tx-acknowledged");
                        d["group"] = gid; d["size"] = m; d["seq"] = seq; d["sends"] = sends; d["attempt"] = attempt;
                        d["cluster_wide"] = clusterWide; d["delete"] = delete; d["home_node"] = home;
                        if (_mode == "failover")
                            Assert.Sometimes(sends > 1 && m > 1,
                                "multi-document transaction acknowledged after the client re-sent it to another node", d);
                        else
                            Assert.Sometimes(resentAfterUnknown && m > 1,
                                "multi-document transaction re-sent after an unknown outcome was acknowledged", d);
                        await ReadBackAsync(gid, m, latestAcked, delete, url);
                        if (sends > 1 || resentAfterUnknown)
                        {
                            _abandoned++;
                            return seq; // an earlier send might still land later: never write this group again
                        }
                        break;
                    }
                    if (error is ConcurrencyException && sends <= 1 && rejections < 4)
                    {
                        // A definite refusal of the only send (cluster-wide guard: the node we loaded from was
                        // behind). Nothing applied, so reloading and re-sending the same stamp keeps one writer.
                        rejections++;
                        var d = TxGroupsCommon.Details("tx-rejected");
                        d["group"] = gid; d["size"] = m; d["seq"] = seq; d["cluster_wide"] = clusterWide; d["rejections"] = rejections;
                        Assert.Sometimes(clusterWide && seq > 1,
                            "cluster-wide group rewrite rejected because the copy it was based on was behind", d);
                        await Task.Delay(TimeSpan.FromMilliseconds(Common.Pick(200, 1000, 3000)));
                        continue;
                    }
                    Common.Log(_who, $"group {gid} seq {seq} attempt {attempt}: not acknowledged: {Common.Brief(error)}");
                    if (_mode != "retry" || error is ConcurrencyException || ++unknowns >= _maxAttempts)
                    {
                        _abandoned++;
                        return seq; // the transaction may still apply; move to a fresh group (never re-home a plain group)
                    }
                    resentAfterUnknown = true;
                    await Task.Delay(TimeSpan.FromMilliseconds(Common.Pick(200, 1000, 3000)));
                }
                if (delete)
                    return seq;
            }
            return life;
        }

        /// <summary>
        /// Sends one transaction on the group: all m documents with one stamp, or a delete of all m. A plain group
        /// goes to its home node's store only; a cluster-wide group to the failover store or a random node.
        /// </summary>
        private async Task<(string url, int sends, Exception? error)> SendAsync(
            string gid, int m, int seq, string stamp, string payload, bool clusterWide, string home, bool delete)
        {
            var store = !clusterWide ? _writeNodes[home] : _cluster ?? _writeNodes[Common.Pick(Config.Nodes)];
            var before = Volatile.Read(ref _sends);
            try
            {
                using var scope = Common.OpenSession(store, _who,
                    clusterWide ? new SessionOptions { TransactionMode = TransactionMode.ClusterWide } : null);
                var session = scope.Session;
                var ids = TxGroupsCommon.ItemIds(gid, m);
                if (clusterWide)
                {
                    // Cluster-wide sessions guard each document; load first so the guards' versions are known.
                    var current = await scope.Call(session.LoadAsync<TxItem>(ids), "Load for cluster-wide write");
                    for (var j = 0; j < m; j++)
                    {
                        var doc = current.GetValueOrDefault(ids[j]);
                        if (delete) { if (doc is not null) session.Delete(doc); continue; }
                        if (doc is null)
                            await session.StoreAsync(new TxItem { Group = gid, Item = j, Size = m, Seq = seq, Stamp = stamp, Payload = payload }, ids[j]);
                        else { doc.Seq = seq; doc.Stamp = stamp; doc.Payload = payload; }
                    }
                }
                else
                {
                    for (var j = 0; j < m; j++)
                    {
                        if (delete) session.Delete(ids[j]);
                        else await session.StoreAsync(new TxItem { Group = gid, Item = j, Size = m, Seq = seq, Stamp = stamp, Payload = payload }, ids[j]);
                    }
                }
                await scope.Call(session.SaveChangesAsync(), "SaveChanges");
                return (NodeOf(Volatile.Read(ref _lastSendUrl)), Volatile.Read(ref _sends) - before, null);
            }
            catch (Exception e)
            {
                return ("", Volatile.Read(ref _sends) - before, e);
            }
        }

        private static string NodeOf(string url) =>
            Config.Nodes.FirstOrDefault(n => url.StartsWith(n, StringComparison.OrdinalIgnoreCase)) ?? url;

        /// <summary>Reads the group once on a random node in a random style and checks it; read errors are skipped.</summary>
        private async Task ReadBackAsync(string gid, int m, int latestAcked, bool deleted, string ackNode)
        {
            var node = Common.Pick(Config.Nodes);
            var style = Common.Pick(TxGroupsCommon.Style.Load, TxGroupsCommon.Style.Prefix, TxGroupsCommon.Style.Query);
            TxGroupsCommon.View v;
            try { v = await TxGroupsCommon.ReadAsync(_readNodes[node], gid, m, style, _who); }
            catch (Exception) { return; }
            _reads++;
            var d = v.Into(TxGroupsCommon.Details("writer-read-back"));
            d["group"] = gid; d["node"] = node; d["ack_node"] = ackNode; d["latest_acked_seq"] = latestAcked; d["deleted"] = deleted;
            switch (style)
            {
                case TxGroupsCommon.Style.Load:
                    Assert.Always(v.Consistent, "load of a transaction's documents returned only part of it or mixed transactions", d);
                    break;
                case TxGroupsCommon.Style.Prefix:
                    Assert.Always(v.Consistent, "prefix scan returned only part of a transaction or mixed transactions", d);
                    break;
                default:
                    Assert.Always(v.Consistent, "query returned documents of one group from different transactions", d);
                    break;
            }
            Assert.Sometimes(!deleted && node != ackNode && m > 1 && v.Complete && v.Seq == latestAcked,
                "read on another node saw a multi-document transaction acknowledged elsewhere whole", d);
            Assert.Sometimes(style != TxGroupsCommon.Style.Query && !deleted && v.Seq < latestAcked,
                "read saw an older transaction than the latest acknowledged one", d);
        }
    }
}

/// <summary>
/// After faults stop, reads groups the writers created on every node by every read style and checks each
/// is all-or-nothing (Guarantee 4).
///
/// Groups come from the ledger on the shared volume (up to 30, chosen at random). Each node is read through its
/// own store (failover off, HTTP cache off). A read that fails is retried a few times, 2 s apart, then that
/// node is skipped for that group: this command checks consistency, not availability. Nodes may still differ
/// (replication may still be catching up); only mixing within one read is a violation.
///
/// Checks (Guarantee 4):
/// - Always: after faults stopped, a load of all m ids returns none or all of them, with one stamp.
/// - Always: after faults stopped, a prefix scan returns none or all m documents, with one stamp.
/// - Always: after faults stopped, the documents a query returns for one group carry one stamp.
/// - Sometimes: a group rewritten by several transactions was read whole after faults stopped.
/// - Sometimes: a group of 16 or more documents was read whole after faults stopped.
/// </summary>
public static class TxGroupsEventually
{
    public static async Task<int> RunAsync()
    {
        const string who = "tx-groups-eventually";
        var groups = Ledger.ReadAll<TxGroupRecord>(TxGroupsCommon.LedgerKind)
            .GroupBy(g => g.Group).Select(g => g.First()).ToList();
        var sample = groups.OrderBy(_ => Antithesis.SDK.Random.GetRandom()).Take(30).ToList();
        var stores = TxGroupsCommon.ReadStores();
        int reads = 0, skipped = 0, complete = 0;
        try
        {
            foreach (var g in sample)
            foreach (var (node, store) in stores)
            foreach (var style in new[] { TxGroupsCommon.Style.Load, TxGroupsCommon.Style.Prefix, TxGroupsCommon.Style.Query })
            {
                TxGroupsCommon.View? v = null;
                for (var attempt = 0; attempt < 5 && v is null; attempt++)
                {
                    try { v = await TxGroupsCommon.ReadAsync(store, g.Group, g.Size, style, who); }
                    catch (Exception) { await Task.Delay(TimeSpan.FromSeconds(2)); }
                }
                if (v is null) { skipped++; continue; }
                reads++;
                if (v.Complete) complete++;
                var d = v.Into(TxGroupsCommon.Details("final-read"));
                d["group"] = g.Group; d["node"] = node; d["cluster_wide"] = g.ClusterWide; d["home_node"] = g.Node;
                switch (style)
                {
                    case TxGroupsCommon.Style.Load:
                        Assert.Always(v.Consistent, "load after faults stopped returned only part of a transaction or mixed transactions", d);
                        break;
                    case TxGroupsCommon.Style.Prefix:
                        Assert.Always(v.Consistent, "prefix scan after faults stopped returned only part of a transaction or mixed transactions", d);
                        break;
                    default:
                        Assert.Always(v.Consistent, "query after faults stopped returned documents of one group from different transactions", d);
                        break;
                }
                Assert.Sometimes(v.Complete && v.Seq >= 2,
                    "group rewritten by several transactions read whole after faults stopped", d);
                Assert.Sometimes(v.Complete && g.Size >= 16,
                    "group of 16 or more documents read whole after faults stopped", d);
            }
        }
        finally
        {
            foreach (var s in stores.Values) Common.SafeDispose(s, "dispose");
        }
        Common.Log(who, $"groups={groups.Count} sampled={sample.Count} reads={reads} complete={complete} skipped={skipped}");
        return 0;
    }
}
