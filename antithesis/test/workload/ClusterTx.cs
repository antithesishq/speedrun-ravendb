using System.Text.Json.Nodes;
using Antithesis.SDK;
using Raven.Client.Documents;
using Raven.Client.Documents.Session;
using Raven.Client.Exceptions;

namespace RavenAntithesis;

/// <summary>A bank account for Guarantee 2. Created once with the opening balance; only transfers change it.</summary>
public sealed class Account
{
    public string? Id { get; set; }
    public long Balance { get; set; }
    public string OpenedBy { get; set; } = "";
}

/// <summary>The record of one transfer, created in the same cluster-wide transaction that moves the money.</summary>
public sealed class TransferEntry
{
    public string? Id { get; set; }
    public string TransferId { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public long Amount { get; set; }
}

/// <summary>
/// One ledger line for Guarantee 2: either the intent to send one attempt of a logical operation, or
/// that attempt's outcome. <c>OpId</c> identifies the logical operation (an open's creator id, or a
/// transfer id) and is reused by every attempt of it.
/// </summary>
public sealed class CtxRecord
{
    public string Kind { get; set; } = "";    // "open" or "transfer"
    public string OpId { get; set; } = "";
    public string Account { get; set; } = ""; // open: the account id created
    public string From { get; set; } = "";    // transfer only
    public string To { get; set; } = "";
    public long Amount { get; set; }
    public int Attempt { get; set; }
    public string Phase { get; set; } = "";   // "intent", "acked", "rejected", "ambiguous"
    public string Mode { get; set; } = "";
    public int Sends { get; set; }            // HTTP batch requests the client sent for this attempt
}

/// <summary>
/// Shared code for Guarantee 2 (cluster-wide transactions are conflict-free): the account pool, the
/// ledger kind and the snapshot check every driver runs on each balance read.
///
/// Accounts are <c>accounts/0</c> … <c>accounts/7</c>, shared by every command in the run, so concurrent
/// creates of one id happen naturally. Every account opens with <see cref="OpeningBalance"/> and money
/// only moves between accounts, so any consistent snapshot of the pool sums to the opening balance
/// times the number of accounts present.
///
/// Checks: none here (helpers only); callers assert.
/// </summary>
public static class ClusterTxCommon
{
    public const string LedgerKind = "cluster-tx-no-lost-update";
    public const long OpeningBalance = 1000;
    public const int PoolSize = 8;

    public static readonly string[] PoolIds = Enumerable.Range(0, PoolSize).Select(i => $"accounts/{i}").ToArray();

    public static readonly SessionOptions ClusterWide = new() { TransactionMode = TransactionMode.ClusterWide };

    public static JsonObject Details(string check) => new()
    {
        ["guarantee"] = "guarantee-2",
        ["property"] = "cluster-tx-no-lost-update",
        ["check"] = check,
    };

    public enum Outcome { Acked, Rejected, Ambiguous }

    /// <summary>
    /// Handle an exception a Guarantee 2 command caught. A fault-like one (see <see cref="Common.IsFaultLike"/>)
    /// is only logged: under node faults it is expected, and the operation it interrupted is already recorded
    /// as unknown (an intent without a definite outcome). Anything else (an HTTP 500 with another cause, an
    /// InvalidOperationException, a corrupted response, a workload bug) is written to the errors file and
    /// reported as an Unreachable assertion instead of crashing the command. The client's own refusal to dispose
    /// a session with an abandoned call in flight (<see cref="Common.IsClientSessionInUse"/>) is recorded but never
    /// reported through that assertion (sessions are now left to the abandoned call instead, see <see cref="SessionScope"/>).
    /// </summary>
    public static void OnError(string who, string where, Exception e)
    {
        if (Common.IsFaultLike(e))
        {
            Common.Log(who, $"{where}: {Common.Brief(e)}");
            return;
        }
        if (Common.IsClientSessionInUse(e))
        {
            // The client refusing to dispose a session whose call Common.Bounded abandoned: our own doing, not the
            // server's. The operation stays unknown. Recorded in the errors file, never reported as a server error.
            Common.Log(who, $"{where}: client-side (abandoned call still in flight): {Common.Brief(e)}");
            Common.RecordError(where, e);
            return;
        }
        Common.Log(who, $"{where}: UNEXPECTED {Common.Brief(e)}");
        Common.RecordError(where, e);
        var d = Details("unexpected-error");
        d["who"] = who;
        d["where"] = where;
        d["exception_type"] = e.GetType().FullName;
        d["inner_type"] = e.InnerException?.GetType().FullName;
        d["message"] = e.Message.Length > 2000 ? e.Message[..2000] : e.Message;
        Assert.Unreachable("unexpected server error during a cluster-wide transaction", d);
    }

    /// <summary>
    /// Outcome of one cluster-wide <c>SaveChanges</c>. A <see cref="ConcurrencyException"/> (HTTP 409,
    /// including <see cref="ClusterTransactionConcurrencyException"/>) is a definite rejection only if
    /// the client sent the batch exactly once; after a client re-send it is treated as unknown, because
    /// the 409 could be the answer to the re-send of a batch whose first send applied. Anything else
    /// that isn't success is unknown.
    /// </summary>
    public static Outcome Classify(Exception? e, int sends) => e switch
    {
        null => Outcome.Acked,
        ConcurrencyException when sends <= 1 => Outcome.Rejected,
        _ => Outcome.Ambiguous,
    };

    public static string Phase(Outcome o) => o switch
    {
        Outcome.Acked => "acked",
        Outcome.Rejected => "rejected",
        _ => "ambiguous",
    };
}

/// <summary>
/// Opens accounts and moves money between them with cluster-wide transactions, and checks every balance
/// snapshot it reads (Guarantee 2: cluster-wide transactions are conflict-free).
///
/// Two styles, one per test command:
/// - <c>failover</c>: one store over all nodes with the client's built-in failover. Each <c>SaveChanges</c> is
///   tried once; the executor's own re-sends carry the same raft request id, so they are one transaction.
/// - <c>retry</c>: one store per node with failover off, and an explicit application retry: after an
///   unknown outcome the same logical operation is re-sent in a new session to a randomly chosen node.
///   A re-sent open reuses its creator id (<c>OpenedBy</c>) and a re-sent transfer reuses its transfer id, so
///   the retry tries to create the same new document and the atomic guard rejects it if an earlier
///   attempt applied: at most one attempt can take effect.
///
/// Each invocation draws the number of concurrent workers, operations per worker, the share of opens, and
/// transfer amounts from menus (1, half and all of the opening balance, the whole remaining balance).
/// An open stores <c>accounts/&lt;k&gt;</c> (k from the shared pool of 8) with the opening balance, half the
/// time after a load that found the id missing and half the time blind. A transfer loads the whole pool
/// in one request (one node, one snapshot), picks two present accounts, moves the amount and creates
/// <c>ledger/&lt;transferId&gt;</c> in the same <c>SaveChanges</c>. Before each send an intent line is appended
/// to this worker's ledger file on the shared volume, and after it the outcome (acked, rejected,
/// ambiguous), so the end-of-run check knows every attempt even if the command is killed mid-send.
/// A 409 after the client re-sent the batch is recorded as ambiguous.
///
/// Checks (Guarantee 2):
/// - Always: every pool snapshot sums to the opening balance times the number of accounts present.
/// - Always: an account this worker created with an acknowledged open still names this worker's open as its creator.
/// - Sometimes: a snapshot showed money had moved between accounts.
/// - Sometimes: an open of an id that read as missing was rejected because another client created it first.
/// - Sometimes: a cluster-wide transfer was rejected with a concurrency error.
/// - Sometimes (failover style): a cluster-wide transaction was acknowledged after the client re-sent it to another node.
/// - Sometimes (retry style): a cluster-wide operation re-sent after an unknown outcome reached a definite result.
/// - Unreachable: an unexpected error (not a fault-like one, see <see cref="Common.IsFaultLike"/>) from a read or a
///   SaveChanges, or escaping an operation; the operation stays unknown and the worker continues.
///
/// Error handling: every client call's exception is caught. A SaveChanges that fails with anything but a single-send
/// 409 is recorded as ambiguous (never rejected); a failed read means nothing was sent (attempt 1) or is retried;
/// anything escaping an operation leaves its attempts as intents without outcome (unknown) and the worker moves on.
/// The command ends with exit 0 unless the process itself fails.
/// </summary>
public static class ClusterTxDriver
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(120);

    public static async Task<int> RunAsync(string mode)
    {
        var who = $"cluster-tx-{mode}";
        var run = Common.RandomHex();
        var workers = Common.Pick(1, 2, 4);
        var ops = Common.Pick(4, 16, 48);
        var openShare = Common.Pick(0.1, 0.3, 0.6);
        var maxAttempts = mode == "retry" ? Common.Pick(2, 4, 8) : 1;
        Common.Log(who, $"run={run} workers={workers} ops={ops} openShare={openShare} maxAttempts={maxAttempts}");

        var tasks = Enumerable.Range(0, workers)
            .Select(w => new Worker(mode, $"{run}-{w}", maxAttempts).RunAsync(ops, openShare))
            .ToList();
        var summaries = await Task.WhenAll(tasks);
        Common.Log(who, "done: " + string.Join("; ", summaries));
        return 0;
    }

    private sealed class Worker
    {
        private readonly string _mode, _name, _who;
        private readonly int _maxAttempts;
        private readonly Ledger _ledger;
        private readonly IDocumentStore? _cluster;
        private readonly Dictionary<string, IDocumentStore> _nodes = new();
        private readonly Dictionary<string, string> _myAckedOpens = new();
        private int _batchSends;
        private int _acked, _rejected, _ambiguous, _snapshots;

        public Worker(string mode, string name, int maxAttempts)
        {
            _mode = mode;
            _name = name;
            _who = $"cluster-tx-{mode}-{name}";
            _maxAttempts = maxAttempts;
            _ledger = new Ledger(ClusterTxCommon.LedgerKind, $"{mode}-{name}");
            void Count(DocumentStore s) => s.OnBeforeRequest += (_, e) =>
            {
                if (e.Url.Contains("/bulk_docs", StringComparison.OrdinalIgnoreCase))
                    Interlocked.Increment(ref _batchSends);
            };
            // Each worker has its own stores, so the batch-send counter only sees this worker's requests.
            if (mode == "failover")
                _cluster = Common.ClusterStore(configure: Count);
            else
                foreach (var url in Config.Nodes)
                    _nodes[url] = Common.NodeStore(url, Count);
        }

        private IDocumentStore PickStore() => _cluster ?? _nodes[Common.Pick(Config.Nodes)];

        public async Task<string> RunAsync(int ops, double openShare)
        {
            var started = DateTime.UtcNow;
            try
            {
                for (var i = 0; i < ops && DateTime.UtcNow - started < Budget; i++)
                {
                    var openFirst = SdkRandomDouble() < openShare;
                    try
                    {
                        if (openFirst || !await TransferAsync())
                            await OpenAsync();
                    }
                    catch (Exception e)
                    {
                        // Any attempt this operation sent has an intent line and no definite outcome, so the
                        // reconcile counts it as unknown (never rejected). Keep going with the next operation.
                        ClusterTxCommon.OnError(_who, "operation", e);
                        await Backoff();
                    }
                }
            }
            finally
            {
                Common.SafeDispose(_cluster, _who);
                foreach (var s in _nodes.Values)
                    Common.SafeDispose(s, _who);
            }
            return $"{_name}: acked={_acked} rejected={_rejected} ambiguous={_ambiguous} snapshots={_snapshots}";
        }

        private static double SdkRandomDouble() => (Antithesis.SDK.Random.GetRandom() >> 11) / (double)(1UL << 53);

        /// <summary>Send one SaveChanges, recording intent before and outcome after.</summary>
        private async Task<(ClusterTxCommon.Outcome, int sends, Exception?)> SendAsync(SessionScope scope, CtxRecord intent)
        {
            _ledger.Append(intent);
            var before = Volatile.Read(ref _batchSends);
            Exception? error = null;
            try { await scope.Call(scope.Session.SaveChangesAsync(), "SaveChanges"); }
            catch (Exception e) { error = e; }
            var sends = Volatile.Read(ref _batchSends) - before;
            var outcome = ClusterTxCommon.Classify(error, sends);
            if (outcome == ClusterTxCommon.Outcome.Ambiguous)
                ClusterTxCommon.OnError(_who, $"SaveChanges {intent.Kind} {intent.OpId} attempt {intent.Attempt}", error!);
            _ledger.Append(new CtxRecord
            {
                Kind = intent.Kind, OpId = intent.OpId, Account = intent.Account, From = intent.From, To = intent.To,
                Amount = intent.Amount, Attempt = intent.Attempt, Phase = ClusterTxCommon.Phase(outcome), Mode = _mode, Sends = sends,
            });
            switch (outcome)
            {
                case ClusterTxCommon.Outcome.Acked: _acked++; break;
                case ClusterTxCommon.Outcome.Rejected: _rejected++; break;
                default: _ambiguous++; break;
            }
            return (outcome, sends, error);
        }

        private Task Backoff() => Task.Delay(TimeSpan.FromMilliseconds(Common.Pick(200, 1000, 3000)));

        /// <summary>Open one pool account; app-level re-sends (retry style) reuse the creator id.</summary>
        private async Task OpenAsync()
        {
            var id = Common.Pick(ClusterTxCommon.PoolIds);
            var opId = $"{_name}-{Common.RandomHex()}";
            var loadFirst = Common.Pick(false, true);
            var loadedMissing = false;
            var resentAfterUnknown = false;

            for (var attempt = 1; attempt <= _maxAttempts; attempt++)
            {
                // A scope, not `using var session`: after an abandoned call the session must not be disposed synchronously.
                using var scope = Common.OpenSession(PickStore(), _who, ClusterTxCommon.ClusterWide);
                var session = scope.Session;
                if (attempt == 1 && loadFirst)
                {
                    try
                    {
                        var existing = await scope.Call(session.LoadAsync<Account>(id), "Load");
                        if (existing is not null)
                            return; // already open; an application wouldn't create it again
                        loadedMissing = true;
                    }
                    catch (Exception e)
                    {
                        ClusterTxCommon.OnError(_who, "Load before open", e);
                        return; // nothing sent
                    }
                }

                await session.StoreAsync(new Account { Balance = ClusterTxCommon.OpeningBalance, OpenedBy = opId }, id);
                var (outcome, sends, error) = await SendAsync(scope,
                    new CtxRecord { Kind = "open", OpId = opId, Account = id, Attempt = attempt, Phase = "intent", Mode = _mode });

                if (outcome != ClusterTxCommon.Outcome.Ambiguous)
                {
                    if (outcome == ClusterTxCommon.Outcome.Acked)
                        _myAckedOpens[id] = opId;
                    var d = ClusterTxCommon.Details("open-outcome");
                    d["account"] = id;
                    d["op_id"] = opId;
                    d["attempt"] = attempt;
                    d["sends"] = sends;
                    d["outcome"] = ClusterTxCommon.Phase(outcome);
                    if (attempt == 1)
                        Assert.Sometimes(loadedMissing && outcome == ClusterTxCommon.Outcome.Rejected,
                            "create of an account that read as missing was rejected because another client created it first", d);
                    ReportDefinite(d, sends, resentAfterUnknown);
                    return;
                }
                Common.Log(_who, $"open {id} attempt {attempt}: unknown outcome: {Common.Brief(error!)}");
                resentAfterUnknown = true;
                if (attempt < _maxAttempts)
                    await Backoff();
            }
        }

        /// <summary>
        /// One transfer between two present accounts. Returns false when fewer than two accounts could be
        /// read (the caller opens one instead). App-level re-sends reuse the transfer id and amount.
        /// </summary>
        private async Task<bool> TransferAsync()
        {
            var transferId = $"{_name}-{Common.RandomHex()}";
            string from = "", to = "";
            long amount = 0;
            var resentAfterUnknown = false;

            for (var attempt = 1; attempt <= _maxAttempts; attempt++)
            {
                using var scope = Common.OpenSession(PickStore(), _who, ClusterTxCommon.ClusterWide);
                var session = scope.Session;
                Dictionary<string, Account> snapshot;
                try
                {
                    snapshot = await scope.Call(session.LoadAsync<Account>(ClusterTxCommon.PoolIds), "Load pool");
                }
                catch (Exception e)
                {
                    ClusterTxCommon.OnError(_who, $"Load pool (transfer attempt {attempt})", e);
                    if (attempt == 1)
                        return false; // nothing sent yet
                    await Backoff();
                    continue;          // the read failed, not a send; try again
                }
                CheckSnapshot(snapshot);

                if (attempt == 1)
                {
                    var present = snapshot.Where(kv => kv.Value is not null).Select(kv => kv.Key).ToArray();
                    if (present.Length < 2)
                        return false;
                    from = Common.Pick(present);
                    to = Common.Pick(present.Where(p => p != from).ToArray());
                    var fromBalance = snapshot[from].Balance;
                    if (fromBalance <= 0)
                        return true; // nothing to move; still an operation
                    amount = Common.Pick(1L, ClusterTxCommon.OpeningBalance / 2, ClusterTxCommon.OpeningBalance, fromBalance);
                    if (amount > fromBalance)
                        amount = fromBalance;
                }
                else if (snapshot.GetValueOrDefault(from) is null || snapshot.GetValueOrDefault(to) is null
                         || snapshot[from].Balance < amount)
                {
                    return true; // can't re-send the same transfer now; it stays unknown
                }

                snapshot[from].Balance -= amount;
                snapshot[to].Balance += amount;
                await session.StoreAsync(new TransferEntry { TransferId = transferId, From = from, To = to, Amount = amount },
                    $"ledger/{transferId}");
                var (outcome, sends, error) = await SendAsync(scope, new CtxRecord
                {
                    Kind = "transfer", OpId = transferId, From = from, To = to, Amount = amount,
                    Attempt = attempt, Phase = "intent", Mode = _mode,
                });

                if (outcome != ClusterTxCommon.Outcome.Ambiguous)
                {
                    var d = ClusterTxCommon.Details("transfer-outcome");
                    d["transfer_id"] = transferId;
                    d["from"] = from;
                    d["to"] = to;
                    d["amount"] = amount;
                    d["attempt"] = attempt;
                    d["sends"] = sends;
                    d["outcome"] = ClusterTxCommon.Phase(outcome);
                    Assert.Sometimes(outcome == ClusterTxCommon.Outcome.Rejected,
                        "cluster-wide transfer rejected with a concurrency error", d);
                    ReportDefinite(d, sends, resentAfterUnknown);
                    return true;
                }
                Common.Log(_who, $"transfer {transferId} attempt {attempt}: unknown outcome: {Common.Brief(error!)}");
                resentAfterUnknown = true;
                if (attempt < _maxAttempts)
                    await Backoff();
            }
            return true;
        }

        private void ReportDefinite(JsonObject d, int sends, bool resentAfterUnknown)
        {
            if (_mode == "failover")
                Assert.Sometimes(sends > 1 && d["outcome"]?.ToString() == "acked",
                    "cluster-wide transaction acknowledged after the client re-sent it to another node", d);
            else
                Assert.Sometimes(resentAfterUnknown,
                    "cluster-wide operation re-sent after an unknown outcome reached a definite result", d);
        }

        /// <summary>Check one pool snapshot (one load, one node, one read transaction).</summary>
        private void CheckSnapshot(Dictionary<string, Account> snapshot)
        {
            _snapshots++;
            var present = snapshot.Where(kv => kv.Value is not null).ToList();
            var sum = present.Sum(kv => kv.Value.Balance);
            var d = ClusterTxCommon.Details("pool-snapshot");
            d["accounts_present"] = present.Count;
            d["sum"] = sum;
            d["expected_sum"] = ClusterTxCommon.OpeningBalance * present.Count;
            d["balances"] = new JsonObject(present.Select(kv =>
                new KeyValuePair<string, JsonNode?>(kv.Key, kv.Value.Balance)));
            Assert.Always(sum == ClusterTxCommon.OpeningBalance * present.Count,
                "account balances do not sum to the opening balances of the accounts present", d);
            Assert.Sometimes(present.Any(kv => kv.Value.Balance != ClusterTxCommon.OpeningBalance),
                "balance snapshot read after money had moved between accounts", d);

            foreach (var (id, opId) in _myAckedOpens)
            {
                if (snapshot.GetValueOrDefault(id) is not { } acc)
                    continue; // not yet visible on this node is not this check's concern
                var od = ClusterTxCommon.Details("own-open-creator");
                od["account"] = id;
                od["acked_op_id"] = opId;
                od["opened_by"] = acc.OpenedBy;
                Assert.Always(acc.OpenedBy == opId,
                    "account created by an acknowledged cluster-wide open names a different creator", od);
            }
        }
    }
}

/// <summary>
/// After faults stop, reconciles every account and transfer record with every attempt the drivers
/// recorded (Guarantee 2: cluster-wide transactions are conflict-free).
///
/// Runs as an <c>eventually_</c> command, so it starts after every driver has stopped; order comes from the
/// command phase. It reads all ledger files on the shared volume and groups attempts into logical
/// operations by id: acknowledged if any attempt was acknowledged, rejected if every attempt sent was
/// definitely rejected, otherwise unknown (including attempts with an intent and no outcome). Then it
/// reads the pool and every <c>ledger/</c> document from each node directly (cluster-wide sessions, no
/// failover), retrying failed reads until a shared 5-minute deadline, and repeats each node's read until
/// two consecutive reads agree, so an operation applying mid-read can't split the picture. Each node's
/// state is checked on its own (a node that lags shows an older but still consistent state); a record
/// counts as missing only when it is missing on every node and every node answered (a lagging replica
/// belongs to Guarantee 5). Unknown operations are resolved by what exists: an account's <c>OpenedBy</c>,
/// and whether a transfer's record exists on any node. Nodes with no stable read by the deadline are
/// left out (availability belongs to Guarantee 6).
///
/// Checks (Guarantee 2):
/// - Always: no account id was created by more than one acknowledged open.
/// - Always: every account with an acknowledged open exists on some node, once every node has answered.
/// - Always: an account's creator is an attempted open of that id, and the acknowledged one if there is one.
/// - Always: every acknowledged transfer's record exists on some node (once every node has answered); no node has a record for a transfer whose every attempt was rejected.
/// - Always: every transfer record matches an attempted transfer (same id, accounts and amount).
/// - Always: on each node, each account's balance equals the opening balance plus that node's transfer records into it minus those out of it.
/// - Sometimes: a transfer with an unknown outcome was found applied; and one was found not applied.
/// - Unreachable: an unexpected (not fault-like) error while reading a node; the read is retried.
/// </summary>
public static class ClusterTxEventually
{
    private const string Who = "cluster-tx-eventually";

    private sealed record Logical(string Kind, string OpId, List<CtxRecord> Intents, string Outcome);

    public static async Task<int> RunAsync()
    {
        var records = Ledger.ReadAll<CtxRecord>(ClusterTxCommon.LedgerKind);
        var logical = records.GroupBy(r => (r.Kind, r.OpId)).Select(g =>
        {
            var intents = g.Where(r => r.Phase == "intent").ToList();
            var outcome = g.Any(r => r.Phase == "acked") ? "acked"
                : intents.Count > 0 && g.Count(r => r.Phase == "rejected") == intents.Count ? "rejected"
                : "ambiguous";
            return new Logical(g.Key.Kind, g.Key.OpId, intents, outcome);
        }).Where(l => l.Intents.Count > 0).ToList();
        var opens = logical.Where(l => l.Kind == "open").ToList();
        var transfers = logical.Where(l => l.Kind == "transfer").ToDictionary(l => l.OpId);
        Common.Log(Who, $"ledger: opens={opens.Count} transfers={transfers.Count} " +
                        $"(acked={transfers.Values.Count(t => t.Outcome == "acked")}, ambiguous={transfers.Values.Count(t => t.Outcome == "ambiguous")})");

        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(5);
        var states = new Dictionary<string, (Dictionary<string, Account> accounts, Dictionary<string, TransferEntry> entries)>();
        foreach (var url in Config.Nodes)
        {
            var nodeStore = Common.NodeStore(url);
            try
            {
                var state = await StableReadAsync(nodeStore, url, deadline);
                if (state is not null)
                    states[url] = state.Value;
            }
            finally { Common.SafeDispose(nodeStore, Who); }
        }
        if (states.Count == 0)
        {
            Common.Log(Who, "no stable read from any node before the deadline; nothing asserted");
            return 0;
        }
        var allAnswered = states.Count == Config.Nodes.Length;

        // Opens: existence over every node; creator per node.
        foreach (var id in ClusterTxCommon.PoolIds)
        {
            var forId = opens.Where(o => o.Intents[0].Account == id).ToList();
            var ackedOpens = forId.Where(o => o.Outcome == "acked").Select(o => o.OpId).ToList();
            var copies = states.Where(s => s.Value.accounts.ContainsKey(id))
                .ToDictionary(s => s.Key, s => s.Value.accounts[id]);
            var d = ClusterTxCommon.Details("account-after-recovery");
            d["account"] = id;
            d["acked_opens"] = new JsonArray(ackedOpens.Select(x => (JsonNode?)x).ToArray());
            d["attempted_opens"] = forId.Count;
            d["nodes_answered"] = states.Count;
            d["opened_by_per_node"] = new JsonObject(copies.Select(c => new KeyValuePair<string, JsonNode?>(c.Key, c.Value.OpenedBy)));
            Assert.Always(ackedOpens.Count <= 1, "account created by more than one acknowledged cluster-wide open", d);
            Assert.Always(ackedOpens.Count == 0 || copies.Count > 0 || !allAnswered,
                "account missing after its acknowledged cluster-wide open", d);
            foreach (var (node, acc) in copies)
            {
                d["node"] = node;
                Assert.Always(forId.Any(o => o.OpId == acc.OpenedBy), "account creator is not an attempted open of that id", d);
                Assert.Always(ackedOpens.Count == 0 || ackedOpens.Contains(acc.OpenedBy),
                    "account creator differs from its acknowledged cluster-wide open", d);
            }
        }

        // Transfers: existence over every node.
        int unknownApplied = 0, unknownNotApplied = 0;
        foreach (var t in transfers.Values)
        {
            var onNodes = states.Where(s => s.Value.entries.ContainsKey(t.OpId)).Select(s => s.Key).ToList();
            var exists = onNodes.Count > 0;
            var d = ClusterTxCommon.Details("transfer-after-recovery");
            d["transfer_id"] = t.OpId;
            d["outcome"] = t.Outcome;
            d["attempts"] = t.Intents.Count;
            d["nodes_answered"] = states.Count;
            d["record_on_nodes"] = new JsonArray(onNodes.Select(n => (JsonNode?)n).ToArray());
            if (t.Outcome == "acked")
                Assert.Always(exists || !allAnswered, "transfer record missing after its acknowledged cluster-wide transaction", d);
            else if (t.Outcome == "rejected")
                Assert.Always(!exists, "transfer record present although every attempt was rejected", d);
            else
            {
                if (exists) unknownApplied++; else if (allAnswered) unknownNotApplied++;
                Assert.Sometimes(exists, "transfer with an unknown outcome was found applied after recovery", d);
                Assert.Sometimes(!exists && allAnswered, "transfer with an unknown outcome was found not applied after recovery", d);
            }
        }

        // Per node: every record matches an attempt, and balances match that node's own records.
        foreach (var (node, (accounts, entries)) in states)
        {
            foreach (var e in entries.Values)
            {
                var match = transfers.TryGetValue(e.TransferId, out var t)
                            && t.Intents.Any(i => i.From == e.From && i.To == e.To && i.Amount == e.Amount)
                            && e.Id is not null && e.Id.Equals($"ledger/{e.TransferId}", StringComparison.OrdinalIgnoreCase);
                var d = ClusterTxCommon.Details("transfer-record-after-recovery");
                d["node"] = node;
                d["record_id"] = e.Id;
                d["from"] = e.From;
                d["to"] = e.To;
                d["amount"] = e.Amount;
                Assert.Always(match, "transfer record does not match any attempted transfer", d);
            }
            foreach (var (id, acc) in accounts)
            {
                var incoming = entries.Values.Where(e => e.To == id).Sum(e => e.Amount);
                var outgoing = entries.Values.Where(e => e.From == id).Sum(e => e.Amount);
                var expected = ClusterTxCommon.OpeningBalance + incoming - outgoing;
                var d = ClusterTxCommon.Details("balance-after-recovery");
                d["node"] = node;
                d["account"] = id;
                d["balance"] = acc.Balance;
                d["expected"] = expected;
                d["in"] = incoming;
                d["out"] = outgoing;
                Assert.Always(acc.Balance == expected, "account balance does not match the transfer records into and out of it", d);
            }
        }

        Common.Log(Who, $"done: nodes={states.Count}/{Config.Nodes.Length} " +
                        string.Join(" ", states.Select(s => $"[{s.Key}: accounts={s.Value.accounts.Count} records={s.Value.entries.Count}]")) +
                        $" unknown transfers applied={unknownApplied} not applied={unknownNotApplied}");
        return 0;
    }

    /// <summary>Read pool and transfer records until two consecutive reads agree, or null at the deadline.</summary>
    private static async Task<(Dictionary<string, Account>, Dictionary<string, TransferEntry>)?> StableReadAsync(
        IDocumentStore store, string node, DateTime deadline)
    {
        string? previous = null;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var scope = Common.OpenSession(store, Who, ClusterTxCommon.ClusterWide);
                var session = scope.Session;
                var loaded = await scope.Call(session.LoadAsync<Account>(ClusterTxCommon.PoolIds), "Load pool");
                var accounts = loaded.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value);
                var entries = new Dictionary<string, TransferEntry>(StringComparer.OrdinalIgnoreCase);
                const int page = 1024;
                for (var start = 0; ; start += page)
                {
                    var batch = (await scope.Call(session.Advanced.LoadStartingWithAsync<TransferEntry>("ledger/", null, start, page),
                        "LoadStartingWith")).ToList();
                    foreach (var e in batch)
                        entries[e.TransferId] = e;
                    if (batch.Count < page)
                        break;
                }
                var fingerprint = string.Join(",", accounts.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value.Balance}/{kv.Value.OpenedBy}"))
                                  + "|" + string.Join(",", entries.Keys.OrderBy(k => k));
                if (fingerprint == previous)
                    return (accounts, entries);
                previous = fingerprint;
            }
            catch (Exception e)
            {
                ClusterTxCommon.OnError(Who, $"read from {node} (retrying)", e);
                previous = null;
            }
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
        return null;
    }
}
