using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Antithesis.SDK;
using Raven.Client.Documents;
using Raven.Client.Documents.Operations.CompareExchange;

namespace RavenAntithesis;

/// <summary>The value stored under a claim key: the id of the operation that wrote it (unique per send).</summary>
public sealed class ClaimValue
{
    public string Owner { get; set; } = "";
}

/// <summary>
/// One ledger line for Guarantee 3: the intent to send one compare-exchange write, or its outcome.
/// Every send has its own <c>OpId</c> (also the <see cref="ClaimValue.Owner"/> it writes), so an intent and
/// its outcome pair up by id, and a stored value names exactly one send.
/// </summary>
public sealed class CxRecord
{
    public string Kind { get; set; } = "";     // "claim" (put, index 0), "update" (put, read index), "release" (delete)
    public string Key { get; set; } = "";
    public string OpId { get; set; } = "";
    public long Expected { get; set; }         // the index the write was sent with
    public string Phase { get; set; } = "";    // "intent", "acked", "rejected", "ambiguous"
    public long Produced { get; set; }         // acked: the Raft index the write produced
    public long Current { get; set; }          // rejected: the index the server reported as current
    public string Mode { get; set; } = "";
    public int Sends { get; set; }             // HTTP compare-exchange requests the client sent for this write
}

/// <summary>
/// Shared code for Guarantee 3 (compare-exchange claims are unique): the key pool, the ledger kind and
/// the single-write helper both drivers use.
///
/// Keys are <c>claims/0</c> … <c>claims/4</c>, shared by every command in the run, so concurrent claims of
/// one key happen naturally. A write is sent once through <see cref="SendAsync"/>: an intent line is appended
/// to the caller's ledger file on the shared volume before the send and the outcome line after it. The
/// outcome is <c>acked</c> (<c>Successful == true</c>), <c>rejected</c> (<c>Successful == false</c>, a definite
/// answer: the client re-sends one command object with one raft request id, which the leader deduplicates)
/// or <c>ambiguous</c> (any exception: the write may or may not have produced a new index).
///
/// Checks (Guarantee 3), asserted here on every definite answer:
/// - Always: an acknowledged write produced an index above the one it expected, and a put returned no value other than the one it wrote.
/// - Always: a rejected write was told a current index different from the one it expected.
/// - Always: a rejected write was not told that its own value is the current one.
/// </summary>
public static class CmpXchgCommon
{
    public const string LedgerKind = "cmpxchg-unique-claims";
    public const int PoolSize = 5;

    public static readonly string[] PoolKeys = Enumerable.Range(0, PoolSize).Select(i => $"claims/{i}").ToArray();

    public static JsonObject Details(string check) => new()
    {
        ["guarantee"] = "guarantee-3",
        ["property"] = "cmpxchg-unique-claims",
        ["check"] = check,
    };

    public sealed record Answer(string Phase, long Produced, long Current, string? CurrentOwner, int Sends, Exception? Error);

    /// <summary>Send one compare-exchange write through <paramref name="store"/>, recording intent and outcome.</summary>
    public static async Task<Answer> SendAsync(IDocumentStore store, Func<int> sendCounter, Ledger ledger,
        CxRecord intent, string who)
    {
        ledger.Append(intent);
        var before = sendCounter();
        CompareExchangeResult<ClaimValue>? result = null;
        Exception? error = null;
        try
        {
            if (intent.Kind == "release")
                result = await Common.Bounded(store.Operations.SendAsync(
                    new DeleteCompareExchangeValueOperation<ClaimValue>(intent.Key, intent.Expected)), who, "cmpxchg delete");
            else
                result = await Common.Bounded(store.Operations.SendAsync(
                    new PutCompareExchangeValueOperation<ClaimValue>(intent.Key, new ClaimValue { Owner = intent.OpId }, intent.Expected)),
                    who, "cmpxchg put");
        }
        catch (Exception e) { error = e; }
        var sends = sendCounter() - before;

        var answer = result is null
            ? new Answer("ambiguous", 0, 0, null, sends, error)
            : result.Successful
                ? new Answer("acked", result.Index, 0, result.Value?.Owner, sends, null)
                : new Answer("rejected", 0, result.Index, result.Value?.Owner, sends, null);
        ledger.Append(new CxRecord
        {
            Kind = intent.Kind, Key = intent.Key, OpId = intent.OpId, Expected = intent.Expected, Phase = answer.Phase,
            Produced = answer.Produced, Current = answer.Current, Mode = intent.Mode, Sends = sends,
        });

        if (answer.Phase == "ambiguous")
            return answer;
        var d = Details("write-answer");
        d["key"] = intent.Key;
        d["op_id"] = intent.OpId;
        d["kind"] = intent.Kind;
        d["expected"] = intent.Expected;
        d["outcome"] = answer.Phase;
        d["produced"] = answer.Produced;
        d["current"] = answer.Current;
        d["current_owner"] = answer.CurrentOwner;
        d["sends"] = sends;
        if (answer.Phase == "acked")
        {
            Assert.Always(answer.Produced > intent.Expected && (intent.Kind == "release" || answer.CurrentOwner is null || answer.CurrentOwner == intent.OpId),
                "successful compare-exchange write returned an index or value other than its own", d);
        }
        else
        {
            Assert.Always(answer.Current != intent.Expected,
                "rejected compare-exchange write was told the index it expected is current", d);
            Assert.Always(answer.CurrentOwner != intent.OpId,
                "compare-exchange write reported as rejected although its own value is stored", d);
        }
        return answer;
    }
}

/// <summary>
/// Claims, updates and releases compare-exchange keys from a small shared pool with concurrent workers
/// (Guarantee 3: compare-exchange claims are unique).
///
/// Two styles, one per test command:
/// - <c>failover</c>: one store over all nodes with the client's built-in failover. Each write is sent once;
///   the executor's own re-sends carry the same raft request id. An unknown outcome is left as it is.
/// - <c>retry</c>: one store per node with failover off, and an explicit application retry: after an unknown
///   outcome the worker re-reads the key from a random node; if the key holds this write's own value the
///   write is known to have applied, otherwise the same intended operation is re-sent as a new write (new
///   op id) built on the fresh read, so the checks see two separate writes and at most one of them can win
///   any given index.
///
/// Each invocation draws the number of workers, steps per worker, how many pool keys are hot (1, 2 or all
/// 5) and the share of blind claims from menus. A step picks a hot key and, unless it claims blind, reads
/// it (<c>GetCompareExchangeValueOperation</c>, the local node's state, possibly stale). An absent key is
/// claimed (put with index 0). A present key is updated (put with the read index), released (delete with
/// the read index) or contested (put with index 0, which must lose). The index sent with an update or
/// release is drawn from {read index, read index - 1}: the read index is the normal case, one below it
/// is a stale index that must be rejected. Every write's intent and outcome go to the ledger on the
/// shared volume for the end-of-run check. At the end the command checks its own acknowledged writes.
///
/// Checks (Guarantee 3), besides those in <see cref="CmpXchgCommon.SendAsync"/>:
/// - Always: no two acknowledged writes of this command expected the same non-zero index of one key.
/// - Always: no two acknowledged writes of this command produced the same index.
/// - Sometimes: a claim of a key that read as absent lost to another client's claim.
/// - Sometimes: a key was claimed again after this command had seen it held (a new generation).
/// - Sometimes: an update or release sent with a stale index was rejected.
/// - Sometimes (failover style): a write was acknowledged after the client re-sent it to another node.
/// - Sometimes (retry style): a write with an unknown outcome was found applied on re-read.
/// - Sometimes (retry style): an operation re-sent after an unknown outcome reached a definite answer.
/// </summary>
public static class CmpXchgDriver
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(120);

    public static async Task<int> RunAsync(string mode)
    {
        var who = $"cmpxchg-{mode}";
        var run = Common.RandomHex();
        var workers = Common.Pick(1, 2, 4, 8);
        var steps = Common.Pick(4, 16, 48);
        var hot = Common.Pick(1, 2, CmpXchgCommon.PoolSize);
        var blindShare = Common.Pick(0.0, 0.2, 0.5);
        var maxAttempts = mode == "retry" ? Common.Pick(2, 4) : 1;
        Common.Log(who, $"run={run} workers={workers} steps={steps} hotKeys={hot} blindShare={blindShare} maxAttempts={maxAttempts}");

        var shared = new Shared();
        var tasks = Enumerable.Range(0, workers)
            .Select(w => new Worker(mode, $"{run}-{w}", maxAttempts, hot, blindShare, shared).RunAsync(steps))
            .ToList();
        var summaries = await Task.WhenAll(tasks);

        // Index consumption within this command: sound on a subset of the run's writes.
        var acked = shared.Acked.ToList();
        var d = CmpXchgCommon.Details("command-index-consumption");
        var dupExpected = acked.Where(r => r.Expected != 0).GroupBy(r => (r.Key, r.Expected)).FirstOrDefault(g => g.Count() > 1);
        d["acked_writes"] = acked.Count;
        d["duplicate"] = dupExpected is null ? null
            : new JsonArray(dupExpected.Select(r => (JsonNode?)$"{r.OpId} {r.Kind} {r.Key} expected={r.Expected} produced={r.Produced}").ToArray());
        Assert.Always(dupExpected is null, "two acknowledged compare-exchange writes in one command expected the same index", d);
        var dupProduced = acked.GroupBy(r => r.Produced).FirstOrDefault(g => g.Count() > 1);
        var pd = CmpXchgCommon.Details("command-index-production");
        pd["acked_writes"] = acked.Count;
        pd["duplicate"] = dupProduced is null ? null
            : new JsonArray(dupProduced.Select(r => (JsonNode?)$"{r.OpId} {r.Kind} {r.Key} expected={r.Expected} produced={r.Produced}").ToArray());
        Assert.Always(dupProduced is null, "two acknowledged compare-exchange writes in one command produced the same index", pd);

        Common.Log(who, "done: " + string.Join("; ", summaries));
        return 0;
    }

    private sealed class Shared
    {
        public readonly ConcurrentBag<CxRecord> Acked = new();
        public readonly ConcurrentDictionary<string, bool> SeenHeld = new();
    }

    private sealed class Worker
    {
        private readonly string _mode, _name, _who;
        private readonly int _maxAttempts, _hot;
        private readonly double _blindShare;
        private readonly Shared _shared;
        private readonly Ledger _ledger;
        private readonly IDocumentStore? _cluster;
        private readonly Dictionary<string, IDocumentStore> _nodes = new();
        private int _sends;
        private int _acked, _rejected, _ambiguous;

        public Worker(string mode, string name, int maxAttempts, int hot, double blindShare, Shared shared)
        {
            _mode = mode;
            _name = name;
            _who = $"cmpxchg-{mode}-{name}";
            _maxAttempts = maxAttempts;
            _hot = hot;
            _blindShare = blindShare;
            _shared = shared;
            _ledger = new Ledger(CmpXchgCommon.LedgerKind, $"{mode}-{name}");
            void Count(DocumentStore s) => s.OnBeforeRequest += (_, e) =>
            {
                if (e.Url.Contains("/cmpxchg", StringComparison.OrdinalIgnoreCase)
                    && e.Request.Method != HttpMethod.Get)
                    Interlocked.Increment(ref _sends);
            };
            // Each worker has its own stores, so the send counter only sees this worker's requests.
            if (mode == "failover")
                _cluster = Common.ClusterStore(configure: Count);
            else
                foreach (var url in Config.Nodes)
                    _nodes[url] = Common.NodeStore(url, Count);
        }

        private IDocumentStore PickStore() => _cluster ?? _nodes[Common.Pick(Config.Nodes)];

        private static double RandomDouble() => (Antithesis.SDK.Random.GetRandom() >> 11) / (double)(1UL << 53);

        public async Task<string> RunAsync(int steps)
        {
            var started = DateTime.UtcNow;
            try
            {
                for (var i = 0; i < steps && DateTime.UtcNow - started < Budget; i++)
                {
                    try { await StepAsync(); }
                    catch (Exception e) when (Common.IsFaultLike(e))
                    {
                        // A node fault outside a send; the claim it interrupted stays unknown (intent without outcome).
                        Common.Log(_who, $"step interrupted by a fault-like error: {Common.Brief(e)}");
                    }
                }
            }
            finally
            {
                Common.SafeDispose(_cluster, _who);
                foreach (var s in _nodes.Values)
                    Common.SafeDispose(s, _who);
            }
            return $"{_name}: acked={_acked} rejected={_rejected} ambiguous={_ambiguous}";
        }

        /// <summary>Read a key; null on a read error, (0, null) when absent.</summary>
        private async Task<(long index, string? owner)?> ReadAsync(IDocumentStore store, string key)
        {
            try
            {
                var v = await Common.Bounded(store.Operations.SendAsync(new GetCompareExchangeValueOperation<ClaimValue>(key)),
                    _who, "cmpxchg get");
                return v is null ? (0, null) : (v.Index, v.Value?.Owner);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private async Task StepAsync()
        {
            var key = CmpXchgCommon.PoolKeys[Common.Pick(Enumerable.Range(0, _hot).ToArray())];
            string kind;
            long expected = 0;
            var readAbsent = false;
            var stale = false;
            if (RandomDouble() < _blindShare)
            {
                kind = "claim";
            }
            else
            {
                var read = await ReadAsync(PickStore(), key);
                if (read is null)
                    return; // nothing sent
                if (read.Value.owner is null)
                {
                    kind = "claim";
                    readAbsent = true;
                }
                else
                {
                    _shared.SeenHeld[key] = true;
                    kind = Common.Pick("update", "update", "release", "claim");
                    if (kind != "claim")
                    {
                        stale = Common.Pick(false, false, false, true);
                        expected = stale ? read.Value.index - 1 : read.Value.index;
                    }
                }
            }
            var seenHeldBefore = _shared.SeenHeld.ContainsKey(key);
            var resentAfterUnknown = false;

            for (var attempt = 1; attempt <= _maxAttempts; attempt++)
            {
                var opId = $"{_name}-{Common.RandomHex()}";
                var answer = await CmpXchgCommon.SendAsync(PickStore(), () => Volatile.Read(ref _sends), _ledger,
                    new CxRecord { Kind = kind, Key = key, OpId = opId, Expected = expected, Phase = "intent", Mode = _mode }, _who);

                if (answer.Phase != "ambiguous")
                {
                    var d = CmpXchgCommon.Details("write-reach");
                    d["key"] = key;
                    d["op_id"] = opId;
                    d["kind"] = kind;
                    d["expected"] = expected;
                    d["outcome"] = answer.Phase;
                    d["attempt"] = attempt;
                    d["sends"] = answer.Sends;
                    if (answer.Phase == "acked")
                    {
                        _acked++;
                        _shared.Acked.Add(new CxRecord { Kind = kind, Key = key, OpId = opId, Expected = expected, Produced = answer.Produced });
                        if (kind != "release")
                            _shared.SeenHeld[key] = true;
                    }
                    else
                    {
                        _rejected++;
                    }
                    if (kind == "claim" && attempt == 1)
                    {
                        Assert.Sometimes(readAbsent && answer.Phase == "rejected",
                            "claim of a compare-exchange key that read as absent lost to another client's claim", d);
                        Assert.Sometimes(seenHeldBefore && answer.Phase == "acked",
                            "compare-exchange key claimed again after it had been held", d);
                    }
                    if (kind != "claim" && attempt == 1)
                        Assert.Sometimes(stale && answer.Phase == "rejected",
                            "compare-exchange write with a stale index rejected", d);
                    if (_mode == "failover")
                        Assert.Sometimes(answer.Sends > 1 && answer.Phase == "acked",
                            "compare-exchange write acknowledged after the client re-sent it to another node", d);
                    else
                        Assert.Sometimes(resentAfterUnknown,
                            "compare-exchange operation re-sent after an unknown outcome reached a definite answer", d);
                    return;
                }

                _ambiguous++;
                Common.Log(_who, $"{kind} {key} expected={expected} attempt {attempt}: unknown outcome: {Common.Brief(answer.Error!)}");
                if (attempt >= _maxAttempts)
                    return;
                await Task.Delay(TimeSpan.FromMilliseconds(Common.Pick(200, 1000, 3000)));

                // Retry style: re-read, and either learn that the write applied or re-send on the fresh state.
                var reread = await ReadAsync(PickStore(), key);
                var rd = CmpXchgCommon.Details("unknown-reread");
                rd["key"] = key;
                rd["op_id"] = opId;
                rd["kind"] = kind;
                rd["reread_index"] = reread?.index;
                rd["reread_owner"] = reread?.owner;
                var foundApplied = reread is not null && kind != "release" && reread.Value.owner == opId;
                Assert.Sometimes(foundApplied, "compare-exchange write with an unknown outcome found applied on re-read", rd);
                if (reread is null || foundApplied)
                    return;
                if (kind == "release" && reread.Value.owner is null)
                    return; // released, by this write or another; nothing left to do
                expected = kind == "claim" ? 0 : reread.Value.index;
                if (kind != "claim" && reread.Value.owner is null)
                    return; // the key was released meanwhile; an update or release no longer applies
                resentAfterUnknown = true;
            }
        }
    }
}

/// <summary>
/// After faults stop, checks every key's history of acknowledged and unknown compare-exchange writes and
/// its final state (Guarantee 3: compare-exchange claims are unique).
///
/// Runs as an <c>eventually_</c> command, so it starts after every driver has stopped; order comes from the
/// command phase, and within a key from Raft indexes (each successful write produces a new, unique,
/// increasing index). It reads every ledger file and pairs each write's intent with its outcome:
/// acknowledged (with the index it produced), rejected, or unknown (an exception, or an intent with no
/// outcome line). Rejected writes never applied; unknown writes only ever widen what is allowed. Then it
/// reads every pool key from each node directly, every 2 s until a 5-minute deadline, and uses the state
/// once all nodes answer with the same values in two consecutive rounds. If that never happens, the final
/// state check is skipped (convergence and availability belong to Guarantees 5 and 6).
///
/// Checks (Guarantee 3):
/// - Always: no two acknowledged writes expected the same non-zero index of one key (each index is consumed at most once).
/// - Always: no two acknowledged writes produced the same index.
/// - Always: between two acknowledged claims of a key there is an acknowledged or unknown release that expected an index in between (at most one winner per generation).
/// - Always: the final value of a key was written to that key by some write.
/// - Always: a key whose final value is its last acknowledged write holds that write's index.
/// - Always: a key not holding its last acknowledged write holds a later state an unknown write could have produced.
/// - Always: a key whose last acknowledged write stored a value is absent only if an unknown release could explain it.
/// - Sometimes: a key was claimed by more than one acknowledged claim during the run.
/// - Sometimes: a key's final value was written by a write with an unknown outcome.
/// </summary>
public static class CmpXchgEventually
{
    private const string Who = "cmpxchg-eventually";

    private sealed record Write(string Kind, string Key, string OpId, long Expected, string Outcome, long Produced);

    public static async Task<int> RunAsync()
    {
        var records = Ledger.ReadAll<CxRecord>(CmpXchgCommon.LedgerKind);
        var writes = records.GroupBy(r => r.OpId)
            .Select(g =>
            {
                var intent = g.FirstOrDefault(r => r.Phase == "intent");
                if (intent is null)
                    return null;
                var acked = g.FirstOrDefault(r => r.Phase == "acked");
                var outcome = acked is not null ? "acked" : g.Any(r => r.Phase == "rejected") ? "rejected" : "ambiguous";
                return new Write(intent.Kind, intent.Key, intent.OpId, intent.Expected, outcome, acked?.Produced ?? 0);
            })
            .Where(w => w is not null).Select(w => w!).ToList();
        var acked = writes.Where(w => w.Outcome == "acked").ToList();
        Common.Log(Who, $"ledger: writes={writes.Count} acked={acked.Count} " +
                        $"rejected={writes.Count(w => w.Outcome == "rejected")} ambiguous={writes.Count(w => w.Outcome == "ambiguous")}");

        static string Show(Write w) => $"{w.OpId} {w.Kind} {w.Key} expected={w.Expected} {w.Outcome} produced={w.Produced}";

        // (1) Each index is consumed at most once, and produced at most once.
        var dupExpected = acked.Where(w => w.Expected != 0).GroupBy(w => (w.Key, w.Expected)).FirstOrDefault(g => g.Count() > 1);
        var d1 = CmpXchgCommon.Details("index-consumption");
        d1["acked_writes"] = acked.Count;
        d1["duplicate"] = dupExpected is null ? null : new JsonArray(dupExpected.Select(w => (JsonNode?)Show(w)).ToArray());
        Assert.Always(dupExpected is null, "two acknowledged compare-exchange writes expected the same index", d1);
        var dupProduced = acked.GroupBy(w => w.Produced).FirstOrDefault(g => g.Count() > 1);
        var d1b = CmpXchgCommon.Details("index-production");
        d1b["acked_writes"] = acked.Count;
        d1b["duplicate"] = dupProduced is null ? null : new JsonArray(dupProduced.Select(w => (JsonNode?)Show(w)).ToArray());
        Assert.Always(dupProduced is null, "two acknowledged compare-exchange writes produced the same index", d1b);

        // (2) At most one winner per generation.
        foreach (var key in CmpXchgCommon.PoolKeys)
        {
            var claims = acked.Where(w => w.Key == key && w.Kind == "claim").OrderBy(w => w.Produced).ToList();
            var releases = writes.Where(w => w.Key == key && w.Kind == "release" && w.Outcome != "rejected").ToList();
            for (var i = 1; i < claims.Count; i++)
            {
                var (r1, r2) = (claims[i - 1].Produced, claims[i].Produced);
                var d = CmpXchgCommon.Details("one-winner-per-generation");
                d["key"] = key;
                d["first_claim"] = Show(claims[i - 1]);
                d["second_claim"] = Show(claims[i]);
                d["releases"] = releases.Count;
                Assert.Always(releases.Any(r => r.Expected >= r1 && r.Expected < r2),
                    "compare-exchange key granted to a second claim without a release of the first", d);
            }
            var gd = CmpXchgCommon.Details("generations");
            gd["key"] = key;
            gd["acked_claims"] = claims.Count;
            Assert.Sometimes(claims.Count >= 2, "compare-exchange key claimed by more than one acknowledged claim during the run", gd);
        }

        // (3) Final state.
        var final = await StableFinalStateAsync();
        if (final is null)
        {
            Common.Log(Who, "nodes never agreed on the final compare-exchange state before the deadline; final state not checked");
            return 0;
        }
        foreach (var key in CmpXchgCommon.PoolKeys)
        {
            var (index, owner) = final[key];
            var last = acked.Where(w => w.Key == key).MaxBy(w => w.Produced);
            var x = owner is null ? null : writes.FirstOrDefault(w => w.OpId == owner && w.Key == key && w.Kind != "release");
            var unknownReleasesAfterLast = writes.Where(w => w.Key == key && w.Kind == "release" && w.Outcome == "ambiguous"
                                                             && (last is null || w.Expected >= last.Produced)).ToList();
            var d = CmpXchgCommon.Details("final-state");
            d["key"] = key;
            d["final_index"] = index;
            d["final_owner"] = owner;
            d["last_acked"] = last is null ? null : Show(last);
            d["final_writer"] = x is null ? null : Show(x);
            d["unknown_releases_after_last"] = unknownReleasesAfterLast.Count;

            if (owner is not null)
            {
                Assert.Always(x is not null, "compare-exchange value owned by an operation that never wrote it to that key", d);
                if (x is null)
                    continue;
                Assert.Sometimes(x.Outcome == "ambiguous", "compare-exchange value written with an unknown outcome found at end of run", d);
                if (last is not null && x.OpId == last.OpId)
                {
                    Assert.Always(index == last.Produced,
                        "compare-exchange value has a different index than the acknowledged write that stored it", d);
                }
                else if (last is not null)
                {
                    // A later state: written by an unknown write that applied after the last acknowledged one.
                    var explainable = x.Outcome == "ambiguous" && index > last.Produced
                                      && (x.Kind == "update" ? x.Expected >= last.Produced
                                          : last.Kind == "release" || unknownReleasesAfterLast.Count > 0);
                    Assert.Always(explainable,
                        "compare-exchange key holds neither its last acknowledged state nor a later state an unknown write could produce", d);
                }
            }
            else if (last is not null && last.Kind != "release")
            {
                Assert.Always(unknownReleasesAfterLast.Count > 0,
                    "acknowledged compare-exchange value missing at end of run without a release that could explain it", d);
            }
        }
        Common.Log(Who, "done: final " + string.Join(" ", CmpXchgCommon.PoolKeys.Select(k => $"{k}={final[k].index}/{final[k].owner ?? "-"}")));
        return 0;
    }

    /// <summary>Read every pool key from every node until all agree in two consecutive rounds, or null at the deadline.</summary>
    private static async Task<Dictionary<string, (long index, string? owner)>?> StableFinalStateAsync()
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(5);
        var stores = Config.Nodes.Select(u => Common.NodeStore(u)).ToList();
        try
        {
            string? previous = null;
            while (DateTime.UtcNow < deadline)
            {
                var perNode = new List<Dictionary<string, (long, string?)>>();
                foreach (var store in stores)
                {
                    try
                    {
                        var state = new Dictionary<string, (long, string?)>();
                        foreach (var key in CmpXchgCommon.PoolKeys)
                        {
                            var v = await Common.Bounded(store.Operations.SendAsync(new GetCompareExchangeValueOperation<ClaimValue>(key)),
                                Who, "cmpxchg get");
                            state[key] = v is null ? (0, null) : (v.Index, v.Value?.Owner);
                        }
                        perNode.Add(state);
                    }
                    catch (Exception e)
                    {
                        Common.Log(Who, $"read from {store.Urls[0]} failed, retrying: {Common.Brief(e)}");
                    }
                }
                string Print(Dictionary<string, (long, string?)> s) => string.Join(",", s.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value.Item1}/{kv.Value.Item2}"));
                var prints = perNode.Select(Print).Distinct().ToList();
                if (perNode.Count == stores.Count && prints.Count == 1)
                {
                    if (prints[0] == previous)
                        return perNode[0];
                    previous = prints[0];
                }
                else
                {
                    previous = null;
                }
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
            return null;
        }
        finally
        {
            foreach (var s in stores)
                Common.SafeDispose(s, "dispose");
        }
    }
}
