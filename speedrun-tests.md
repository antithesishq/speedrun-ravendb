# How the RavenDB tests work

These tests run a three-server RavenDB 7.2.7 cluster under Antithesis and check six guarantees the
database makes to its clients. They are written in C# against the official RavenDB client, and
every check is an Antithesis SDK assertion. This document explains how a test run goes, the ideas
the test commands share, and what each command does and checks. The results are in the
[report](speedrun-report.md).

The guarantees, as they are numbered in the report:

- [Guarantee 1](speedrun-report.md#guarantee-1) (acknowledged writes survive)
- [Guarantee 2](speedrun-report.md#guarantee-2) (cluster-wide transactions are conflict-free)
- [Guarantee 3](speedrun-report.md#guarantee-3) (compare-exchange claims are unique)
- [Guarantee 4](speedrun-report.md#guarantee-4) (transactions are all-or-nothing to readers)
- [Guarantee 5](speedrun-report.md#guarantee-5) (replicas converge)
- [Guarantee 6](speedrun-report.md#guarantee-6) (the cluster recovers after faults)

## How a test run goes

Antithesis runs the whole system, three RavenDB servers and one workload container, in a simulated
environment where it controls time, scheduling and failures. One run of that system from start to
finish is a timeline. Each timeline goes through three stages.

1. **Setup.** The workload container starts with [entrypoint.sh](antithesis/test/entrypoint.sh),
   which runs the `setup` command ([Setup.cs](antithesis/test/workload/Setup.cs)). It waits for every server to
   answer, bootstraps the first server as a one-node cluster, adds the other two through the
   admin API (`PUT /admin/cluster/node`), waits until the cluster has three members and a leader,
   and creates the test database with replication factor 3, so every server holds a full copy.
   Then it tells Antithesis the system is ready (`setup_complete`). No faults happen before this
   point. See [Setup](#setup).
2. **Drivers, under faults.** Antithesis starts the ten driver commands
   (`parallel_driver_*`) at random moments, several at once, while it injects faults: network
   problems between servers, servers paused, killed and restarted, and clock changes. Each driver
   invocation sends operations for at most two minutes, then reads back what it can, records what it did in the ledger
   (below), and checks what it can see right away. See [Drivers](#drivers).
3. **Checkers, after faults stop.** Antithesis then stops the drivers and the faults and runs the
   six checker commands (`eventually_*`). Each one gives the cluster a window to recover, reads the
   whole ledger, and checks the final state of the database against everything the drivers
   recorded. See [Checkers that run after faults stop](#checkers-that-run-after-faults-stop).

The drivers come in pairs, one pair per data guarantee (Guarantees 1 to 5), and there is one
checker per guarantee:

- Guarantee 1: [parallel_driver_acked_writes_failover](#parallel_driver_acked_writes_failover),
  [parallel_driver_acked_writes_retry](#parallel_driver_acked_writes_retry), then
  [eventually_acked_writes_survive](#eventually_acked_writes_survive)
- Guarantee 2: [parallel_driver_cluster_tx_failover](#parallel_driver_cluster_tx_failover),
  [parallel_driver_cluster_tx_retry](#parallel_driver_cluster_tx_retry), then
  [eventually_cluster_tx_consistent](#eventually_cluster_tx_consistent)
- Guarantee 3: [parallel_driver_cmpxchg_claims_failover](#parallel_driver_cmpxchg_claims_failover),
  [parallel_driver_cmpxchg_claims_retry](#parallel_driver_cmpxchg_claims_retry), then
  [eventually_cmpxchg_claims_unique](#eventually_cmpxchg_claims_unique)
- Guarantee 4: [parallel_driver_tx_groups_failover](#parallel_driver_tx_groups_failover),
  [parallel_driver_tx_groups_retry](#parallel_driver_tx_groups_retry), then
  [eventually_tx_all_or_nothing](#eventually_tx_all_or_nothing)
- Guarantee 5: [parallel_driver_converge_writes_failover](#parallel_driver_converge_writes_failover),
  [parallel_driver_converge_writes_pinned](#parallel_driver_converge_writes_pinned), then
  [eventually_replicas_converge](#eventually_replicas_converge)
- Guarantee 6: [eventually_recovers_after_faults](#eventually_recovers_after_faults), which needs
  no driver of its own: the faults during the driver stage are what it recovers from.

Each command is a two-line shell script in [antithesis/test/v1/main/](antithesis/test/v1/main/) that runs the
workload program with a subcommand ([Program.cs](antithesis/test/workload/Program.cs) maps each subcommand to its C#
class). The logic, and a description of how each command works, live in the C# classes linked
from each entry below.

## The ideas the commands share

### The ledger: a record of every attempt

Checkers need to know what the drivers did and what the database told them. So every driver keeps
a record (the ledger) on a disk volume shared by all commands, mounted at `/ledger`. Each driver
instance appends to its own file of JSON lines, in a directory per guarantee, and flushes each line
to disk before it starts its next operation, so a line is never lost because the command was killed
later ([`Ledger` in Common.cs](antithesis/test/workload/Common.cs#L246)). A reader skips a
torn last line from a command killed mid-write.

- The Guarantee 2, 3 and 5 drivers write an **intent** line before each send and an **outcome**
  line after it (acknowledged, rejected or unknown). An intent with no outcome line means the
  command died mid-send, and counts as an unknown outcome
  ([ClusterTx.cs](antithesis/test/workload/ClusterTx.cs#L260),
  [CmpXchg.cs](antithesis/test/workload/CmpXchg.cs#L65),
  [Converge.cs](antithesis/test/workload/Converge.cs#L20)).
- The Guarantee 1 drivers write one line per document once its batch has a final outcome
  (acknowledged, or unknown after the last attempt), before the next batch starts
  ([AckedWrites.cs](antithesis/test/workload/AckedWrites.cs#L21)).
- The Guarantee 4 drivers record each group of documents when they create it, so the checker can
  find every group ([TxGroups.cs](antithesis/test/workload/TxGroups.cs#L21)).

The checkers run only after every driver has stopped, so they read a complete ledger. Their order
relative to the drivers comes from the stage they run in, never from comparing timestamps across
machines.

### Unknown outcomes

Under faults, many requests end without a clear answer: a timeout, a dropped connection, a server
that restarted mid-request. The request may or may not have been applied, and may even be applied
later. The tests never guess. Every operation ends in one of three states:

- **acknowledged:** the database said it succeeded; every check of the guarantee applies to it;
- **rejected:** the database gave a definite refusal (for example a compare-exchange answer with
  `Successful == false`, or a concurrency error on a request the client sent exactly once); the
  operation must have had no effect;
- **unknown (ambiguous):** anything else. The final state is allowed to include it or not. When it
  is present, it must still be exactly what was sent (correct content, correct index). The checkers
  also confirm that both cases really happen (`Sometimes` assertions such as "transfer with an
  unknown outcome was found applied after recovery" and "... found not applied ...").

A concurrency error that arrives after the client re-sent a request on its own counts as unknown,
not rejected: it may be the answer to the re-send of a request whose first send was applied.

**Errors that node faults explain, and errors they don't.**
[`Common.IsFaultLike`](antithesis/test/workload/Common.cs#L148) sorts exceptions into
those a down, paused, restarting, cut-off or slow server can cause (transport errors, timeouts, the
client's node-unavailable errors, the server's not-ready and no-leader errors) and everything else.
The Guarantee 2 commands, which see the widest range of server errors, report anything outside that
list through an assertion that must never be reached (`Unreachable`, "unexpected server error
during a cluster-wide transaction", in the [shared code for Guarantee 2](#shared-code-for-guarantee-2)),
and keep going with the operation left as unknown.

**Hung client calls.** Every store sets a 15-second request timeout
([Common.cs](antithesis/test/workload/Common.cs#L21)): the client's
own default is none, so a paused server would otherwise hang a command for hours. As a second guard,
[`Common.Bounded`](antithesis/test/workload/Common.cs#L53) abandons any
client call still running after 60 seconds and treats it as an unknown outcome. The session that
issued it is disposed only when that call finally ends
([`SessionScope`](antithesis/test/workload/Common.cs#L212)).

**Errors are kept.** Every exception that reaches a crash handler, escapes a command, or is
classified as unexpected is appended with its full stack trace to
`/ledger/errors/<command>-<pid>.txt` and flushed to disk
([`Common.RecordError`](antithesis/test/workload/Common.cs#L121),
[Program.cs](antithesis/test/workload/Program.cs)). A real crash of the workload program still crashes, but never
silently.

### Two client styles per guarantee

Applications use the RavenDB client in two ways, and the faults affect each differently, so each
data guarantee has a pair of drivers, one per style:

- **Built-in failover** (`*_failover`): one store over all three servers
  ([`Common.ClusterStore`](antithesis/test/workload/Common.cs#L27)).
  The client discovers the cluster layout itself and, when a server fails, re-sends the request to
  another one on its own. Each operation is sent once by the test; the client's own re-sends are
  counted (by watching its HTTP requests or its failed-request events) so the checks know when
  they happened.
- **One server at a time, with explicit re-sends** (`*_retry`, and `*_pinned` for Guarantee 5):
  one store per server with failover turned off
  ([`Common.NodeStore`](antithesis/test/workload/Common.cs#L39)). Each
  attempt goes to a server the test picks. After an unknown outcome, the test re-sends the same
  logical operation, built so that at most one attempt can take effect: the same document ids and
  content (Guarantees 1, 4 and 5), the same creator or transfer id guarded by the cluster-wide
  transaction's uniqueness check (Guarantee 2), or a re-read of the key and a new write built on
  the fresh state (Guarantee 3).

### Sizes, shapes and contention drawn from menus

Every invocation draws its parameters from short lists of values chosen to reach interesting
cases, using the Antithesis SDK's randomness so that Antithesis can replay and vary each choice
([`Common.Pick`](antithesis/test/workload/Common.cs#L102); payload bytes come from a generator
seeded by the SDK, [`Common.SeededRandom`](antithesis/test/workload/Common.cs#L107)).
Examples:

- document payload sizes around the storage engine's 2 KB, 4 KB and 8 KB page boundaries
  (0, 1, 100, 2047, 2048, 4095, 4096, 4097, 8191, 8192 bytes) for Guarantee 1;
- documents per transaction (1 to 64), transaction groups of 2, 4 or 16 documents;
- number of concurrent workers, operations per worker, how many shared keys are contended (one,
  two or all), transfer amounts (1, half, all of the opening balance, or everything left);
- number of re-send attempts, pause lengths between them, read balancing, and whether to wait for
  replication after a write.

Shared pools of ids make collisions happen naturally: 8 bank accounts for Guarantee 2, 5
compare-exchange keys for Guarantee 3, 12 shared documents for Guarantee 5. Write-once data is
capped per invocation because the three servers share one simulated disk for the whole run (about 5 GB by default, 10 GB in the later runs), and a full disk fails in ways that would look like findings.

### The client version

The workload uses RavenDB.Client 6.0.105, not 7.2.7
([Workload.csproj](antithesis/test/workload/Workload.csproj)). The same workload also has to run against a RavenDB
6.0 server, and RavenDB documents its clients as compatible with servers of their own version and
higher ([backward compatibility](https://docs.ravendb.net/7.2/client-api/faq/backward-compatibility)),
so the oldest server tested sets the client version. Against the 7.2.7 server this is a supported
older-client, newer-server pairing. The workload uses no client features newer than 6.0.

## Which commands check each guarantee

| Guarantee | Drivers (during faults) | Checker (after faults stop) |
|---|---|---|
| [Guarantee 1](speedrun-report.md#guarantee-1): acknowledged writes survive | [parallel_driver_acked_writes_failover](#parallel_driver_acked_writes_failover), [parallel_driver_acked_writes_retry](#parallel_driver_acked_writes_retry) | [eventually_acked_writes_survive](#eventually_acked_writes_survive) |
| [Guarantee 2](speedrun-report.md#guarantee-2): cluster-wide transactions are conflict-free | [parallel_driver_cluster_tx_failover](#parallel_driver_cluster_tx_failover), [parallel_driver_cluster_tx_retry](#parallel_driver_cluster_tx_retry) | [eventually_cluster_tx_consistent](#eventually_cluster_tx_consistent) |
| [Guarantee 3](speedrun-report.md#guarantee-3): compare-exchange claims are unique | [parallel_driver_cmpxchg_claims_failover](#parallel_driver_cmpxchg_claims_failover), [parallel_driver_cmpxchg_claims_retry](#parallel_driver_cmpxchg_claims_retry) | [eventually_cmpxchg_claims_unique](#eventually_cmpxchg_claims_unique) |
| [Guarantee 4](speedrun-report.md#guarantee-4): transactions are all-or-nothing to readers | [parallel_driver_tx_groups_failover](#parallel_driver_tx_groups_failover), [parallel_driver_tx_groups_retry](#parallel_driver_tx_groups_retry) | [eventually_tx_all_or_nothing](#eventually_tx_all_or_nothing) |
| [Guarantee 5](speedrun-report.md#guarantee-5): replicas converge | [parallel_driver_converge_writes_failover](#parallel_driver_converge_writes_failover), [parallel_driver_converge_writes_pinned](#parallel_driver_converge_writes_pinned) | [eventually_replicas_converge](#eventually_replicas_converge) |
| [Guarantee 6](speedrun-report.md#guarantee-6): the cluster recovers after faults | all ten drivers provide the load the cluster recovers from | [eventually_recovers_after_faults](#eventually_recovers_after_faults) |

[eventually_replicas_converge](#eventually_replicas_converge) also confirms that the acknowledged
writes of Guarantees 1 and 2 reached every server; those checks count toward Guarantee 5.

In the tables below, each assertion is one of:

- `Always`: a check that must hold every time it is evaluated;
- `Sometimes`: a case that must happen at least once in the run, which shows the tests really
  reached it (for example, a write re-sent after an unknown outcome);
- `Unreachable` / `Reachable`: code that must never run, or must run at least once.

The text of each assertion is its exact message, as it appears in the Antithesis report. For an
`Always` check, the message names the failure the check rules out ("acknowledged write missing
after recovery"); for a `Sometimes` check, it names the case that must be reached.

## Drivers

Run at random times, several at once, while Antithesis injects faults. Each pair of drivers shares
one C# class and most of its checks; the first entry of each pair lists every check the pair makes,
with a column saying which style makes it, and the second entry lists only the checks that are its
own.

<a id="parallel_driver_acked_writes_failover"></a>
### `parallel_driver_acked_writes_failover.sh`

**Kind:** parallel driver · **Guarantees:** [Guarantee 1](speedrun-report.md#guarantee-1) · **Code:** [parallel_driver_acked_writes_failover.sh](antithesis/test/v1/main/parallel_driver_acked_writes_failover.sh) runs [`AckedWritesWriter` in AckedWrites.cs](antithesis/test/workload/AckedWrites.cs#L153) (subcommand `acked-writes-failover`)

Writes new documents that are never changed again (write-once documents) through the client's
built-in failover, records each outcome, then reads its own acknowledged writes back.

How it works: each invocation draws a number of batches, documents per save and a payload size.
Each document's id names its writer and sequence number, and it carries a checksum of its id and
payload, so any copy that exists must match exactly. Each `SaveChanges` is sent once; any exception
makes the batch's outcome unknown, since the client may have re-sent it to another server after a
timeout. Sometimes the save also waits for the write to reach one other server. After writing, the
command reads back every write it saw acknowledged. The read starts after the acknowledgement, so
it must find the document. Replication between servers is asynchronous and the read may be served
by a server that hasn't received the write yet, so a miss on that server is resolved by asking every
server directly: a write counts as lost only when every server answered and none has it.

| Type | Assertion | Guarantee | Made by | Where |
|---|---|---|---|---|
| `Always` | acknowledged write missing on every node | [Guarantee 1](speedrun-report.md#guarantee-1) | both | [AckedWrites.cs line 336](antithesis/test/workload/AckedWrites.cs#L336) |
| `Always` | acknowledged write read back with different content | [Guarantee 1](speedrun-report.md#guarantee-1) | both | [AckedWrites.cs line 340](antithesis/test/workload/AckedWrites.cs#L340) |
| `Sometimes` | acknowledged write not yet visible on the node that served the read | [Guarantee 1](speedrun-report.md#guarantee-1) | both | [AckedWrites.cs line 317](antithesis/test/workload/AckedWrites.cs#L317) |
| `Sometimes` | write acknowledged after the client failed over from a failed node | [Guarantee 1](speedrun-report.md#guarantee-1) | failover style only | [AckedWrites.cs line 270](antithesis/test/workload/AckedWrites.cs#L270) |

<a id="parallel_driver_acked_writes_retry"></a>
### `parallel_driver_acked_writes_retry.sh`

**Kind:** parallel driver · **Guarantees:** [Guarantee 1](speedrun-report.md#guarantee-1) · **Code:** [parallel_driver_acked_writes_retry.sh](antithesis/test/v1/main/parallel_driver_acked_writes_retry.sh) runs [`AckedWritesWriter` in AckedWrites.cs](antithesis/test/workload/AckedWrites.cs#L153) (subcommand `acked-writes-retry`)

The same as [parallel_driver_acked_writes_failover](#parallel_driver_acked_writes_failover), but
with one store per server and failover off. Each attempt goes to a randomly chosen server; after an
unknown outcome the same documents (same ids, same content) are re-sent, up to 2, 4 or 8 attempts,
so at most one logical write exists however many attempts were applied.

Besides the checks marked "both" in
[parallel_driver_acked_writes_failover](#parallel_driver_acked_writes_failover), it makes:

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Sometimes` | write re-sent after an unknown outcome was acknowledged | [Guarantee 1](speedrun-report.md#guarantee-1) | [AckedWrites.cs line 274](antithesis/test/workload/AckedWrites.cs#L274) |

<a id="parallel_driver_cluster_tx_failover"></a>
### `parallel_driver_cluster_tx_failover.sh`

**Kind:** parallel driver · **Guarantees:** [Guarantee 2](speedrun-report.md#guarantee-2) · **Code:** [parallel_driver_cluster_tx_failover.sh](antithesis/test/v1/main/parallel_driver_cluster_tx_failover.sh) runs [`ClusterTxDriver` in ClusterTx.cs](antithesis/test/workload/ClusterTx.cs#L133) (subcommand `cluster-tx-failover`)

Opens bank accounts and moves money between them with cluster-wide transactions (transactions
agreed through the cluster's consensus protocol, Raft) through the client's built-in failover, and
checks every set of balances it reads.

How it works: all commands share a pool of 8 accounts (`accounts/0` to `accounts/7`), so concurrent
attempts to create the same account happen naturally. Every account opens with a balance of 1000
and money only moves between accounts, so any consistent read of the pool sums to 1000 times the
number of accounts present. An open creates an account and records which operation created it
(`OpenedBy`), half the time after a read that found it missing and half the time without reading.
A transfer reads the whole pool in one request (one server, one snapshot), checks that snapshot,
moves an amount between two accounts, and creates a transfer record `ledger/<transferId>` in the
same transaction. Each `SaveChanges` is sent once by the test; the client's own re-sends carry the
same Raft request id, so they are one transaction. A concurrency error on a single send is a
definite rejection; after a client re-send it is unknown.

| Type | Assertion | Guarantee | Made by | Where |
|---|---|---|---|---|
| `Always` | account balances do not sum to the opening balances of the accounts present | [Guarantee 2](speedrun-report.md#guarantee-2) | both | [ClusterTx.cs line 450](antithesis/test/workload/ClusterTx.cs#L450) |
| `Always` | account created by an acknowledged cluster-wide open names a different creator | [Guarantee 2](speedrun-report.md#guarantee-2) | both | [ClusterTx.cs line 463](antithesis/test/workload/ClusterTx.cs#L463) |
| `Sometimes` | balance snapshot read after money had moved between accounts | [Guarantee 2](speedrun-report.md#guarantee-2) | both | [ClusterTx.cs line 452](antithesis/test/workload/ClusterTx.cs#L452) |
| `Sometimes` | create of an account that read as missing was rejected because another client created it first | [Guarantee 2](speedrun-report.md#guarantee-2) | both | [ClusterTx.cs line 333](antithesis/test/workload/ClusterTx.cs#L333) |
| `Sometimes` | cluster-wide transfer rejected with a concurrency error | [Guarantee 2](speedrun-report.md#guarantee-2) | both | [ClusterTx.cs line 415](antithesis/test/workload/ClusterTx.cs#L415) |
| `Sometimes` | cluster-wide transaction acknowledged after the client re-sent it to another node | [Guarantee 2](speedrun-report.md#guarantee-2) | failover style only | [ClusterTx.cs line 431](antithesis/test/workload/ClusterTx.cs#L431) |

Both drivers also make the `Unreachable` check in the [shared code for Guarantee 2](#shared-code-for-guarantee-2).

<a id="parallel_driver_cluster_tx_retry"></a>
### `parallel_driver_cluster_tx_retry.sh`

**Kind:** parallel driver · **Guarantees:** [Guarantee 2](speedrun-report.md#guarantee-2) · **Code:** [parallel_driver_cluster_tx_retry.sh](antithesis/test/v1/main/parallel_driver_cluster_tx_retry.sh) runs [`ClusterTxDriver` in ClusterTx.cs](antithesis/test/workload/ClusterTx.cs#L133) (subcommand `cluster-tx-retry`)

The same as [parallel_driver_cluster_tx_failover](#parallel_driver_cluster_tx_failover), but with one
store per server and failover off. After an unknown outcome the same logical operation is re-sent
in a new session to a randomly chosen server. A re-sent open reuses its creator id and a re-sent
transfer reuses its transfer id, so the re-send tries to create the same new document, and the
cluster-wide transaction's uniqueness check rejects it if an earlier attempt was applied: at most
one attempt can take effect.

Besides the checks marked "both" in
[parallel_driver_cluster_tx_failover](#parallel_driver_cluster_tx_failover), it makes:

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Sometimes` | cluster-wide operation re-sent after an unknown outcome reached a definite result | [Guarantee 2](speedrun-report.md#guarantee-2) | [ClusterTx.cs line 434](antithesis/test/workload/ClusterTx.cs#L434) |

<a id="parallel_driver_cmpxchg_claims_failover"></a>
### `parallel_driver_cmpxchg_claims_failover.sh`

**Kind:** parallel driver · **Guarantees:** [Guarantee 3](speedrun-report.md#guarantee-3) · **Code:** [parallel_driver_cmpxchg_claims_failover.sh](antithesis/test/v1/main/parallel_driver_cmpxchg_claims_failover.sh) runs [`CmpXchgDriver` in CmpXchg.cs](antithesis/test/workload/CmpXchg.cs#L125) (subcommand `cmpxchg-failover`)

Claims, updates and releases compare-exchange keys (cluster-wide values that change only if the
writer names the version it expects, a Raft index, used as locks and unique reservations) from a small shared
pool, with concurrent workers, through the client's built-in failover.

How it works: all commands share 5 keys (`claims/0` to `claims/4`). Each invocation draws the
number of workers, steps per worker, how many keys are contended (1, 2 or all 5) and how often a
worker claims without reading first. A step reads a key (possibly stale, from one server), then:
claims an absent key (write expecting version 0), or updates, releases (deletes) or contests
(claims again, which must lose) a present one. An update or release is sent with the version it
read, or one below it, a stale version that must be rejected. Every write stores its own unique
operation id as the value, so a stored value names exactly one write. Each write is sent once; the
client's own re-sends carry the same Raft request id. At the end, the command checks that its own
acknowledged writes never shared a version.

| Type | Assertion | Guarantee | Made by | Where |
|---|---|---|---|---|
| `Always` | two acknowledged compare-exchange writes in one command expected the same index | [Guarantee 3](speedrun-report.md#guarantee-3) | both | [CmpXchg.cs line 185](antithesis/test/workload/CmpXchg.cs#L185) |
| `Always` | two acknowledged compare-exchange writes in one command produced the same index | [Guarantee 3](speedrun-report.md#guarantee-3) | both | [CmpXchg.cs line 191](antithesis/test/workload/CmpXchg.cs#L191) |
| `Sometimes` | claim of a compare-exchange key that read as absent lost to another client's claim | [Guarantee 3](speedrun-report.md#guarantee-3) | both | [CmpXchg.cs line 346](antithesis/test/workload/CmpXchg.cs#L346) |
| `Sometimes` | compare-exchange key claimed again after it had been held | [Guarantee 3](speedrun-report.md#guarantee-3) | both | [CmpXchg.cs line 348](antithesis/test/workload/CmpXchg.cs#L348) |
| `Sometimes` | compare-exchange write with a stale index rejected | [Guarantee 3](speedrun-report.md#guarantee-3) | both | [CmpXchg.cs line 352](antithesis/test/workload/CmpXchg.cs#L352) |
| `Sometimes` | compare-exchange write acknowledged after the client re-sent it to another node | [Guarantee 3](speedrun-report.md#guarantee-3) | failover style only | [CmpXchg.cs line 355](antithesis/test/workload/CmpXchg.cs#L355) |

Both drivers also make the three `Always` checks on every definite answer in the
[shared code for Guarantee 3](#shared-code-for-guarantee-3).

<a id="parallel_driver_cmpxchg_claims_retry"></a>
### `parallel_driver_cmpxchg_claims_retry.sh`

**Kind:** parallel driver · **Guarantees:** [Guarantee 3](speedrun-report.md#guarantee-3) · **Code:** [parallel_driver_cmpxchg_claims_retry.sh](antithesis/test/v1/main/parallel_driver_cmpxchg_claims_retry.sh) runs [`CmpXchgDriver` in CmpXchg.cs](antithesis/test/workload/CmpXchg.cs#L125) (subcommand `cmpxchg-retry`)

The same as [parallel_driver_cmpxchg_claims_failover](#parallel_driver_cmpxchg_claims_failover), but
with one store per server and failover off. After an unknown outcome the worker re-reads the key
from a random server. If the key holds this write's own value, the write is known to have been
applied; otherwise the same intended operation is re-sent as a new write (new operation id) built
on the fresh read, so the checks see two separate writes, and at most one of them can win any
given version.

Besides the checks marked "both" in
[parallel_driver_cmpxchg_claims_failover](#parallel_driver_cmpxchg_claims_failover), it makes:

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Sometimes` | compare-exchange write with an unknown outcome found applied on re-read | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 378](antithesis/test/workload/CmpXchg.cs#L378) |
| `Sometimes` | compare-exchange operation re-sent after an unknown outcome reached a definite answer | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 358](antithesis/test/workload/CmpXchg.cs#L358) |

<a id="parallel_driver_converge_writes_failover"></a>
### `parallel_driver_converge_writes_failover.sh`

**Kind:** parallel driver · **Guarantees:** [Guarantee 5](speedrun-report.md#guarantee-5) · **Code:** [parallel_driver_converge_writes_failover.sh](antithesis/test/v1/main/parallel_driver_converge_writes_failover.sh) runs [`ConvergeDriver` in Converge.cs](antithesis/test/workload/Converge.cs#L128) (subcommand `converge-failover`)

Overwrites a small pool of shared documents with ordinary (single-server) sessions, so the servers
have concurrent changes to merge, records every attempt, and reads each acknowledged write back.

How it works: all commands share 12 documents (`converge/0` to `converge/11`), overwritten without
any concurrency check, so the same document is written concurrently through different servers and
replication has real conflicts to resolve. Each invocation draws a number of writes, a payload size
and a contention level (all twelve ids, or a hot set of two). Each write carries a fresh stamp and
a checksum of its id, stamp and payload. The intent (id and stamp) goes to the ledger before the
write and the outcome after it, so the checker knows which contents were ever attempted. In this
style one store over all servers is used, each `SaveChanges` is tried once, and any exception is an
unknown outcome. The read-back may be served by any server, so only the content's integrity is
checked.

| Type | Assertion | Guarantee | Made by | Where |
|---|---|---|---|---|
| `Always` | shared document read back with inconsistent content | [Guarantee 5](speedrun-report.md#guarantee-5) | both | [Converge.cs line 255](antithesis/test/workload/Converge.cs#L255) |
| `Sometimes` | write to a shared document acknowledged after a client failover | [Guarantee 5](speedrun-report.md#guarantee-5) | failover style only | [Converge.cs line 226](antithesis/test/workload/Converge.cs#L226) |

<a id="parallel_driver_converge_writes_pinned"></a>
### `parallel_driver_converge_writes_pinned.sh`

**Kind:** parallel driver · **Guarantees:** [Guarantee 5](speedrun-report.md#guarantee-5) · **Code:** [parallel_driver_converge_writes_pinned.sh](antithesis/test/v1/main/parallel_driver_converge_writes_pinned.sh) runs [`ConvergeDriver` in Converge.cs](antithesis/test/workload/Converge.cs#L128) (subcommand `converge-pinned`)

The same as [parallel_driver_converge_writes_failover](#parallel_driver_converge_writes_failover), but
with one store per server and failover off. Each write goes to a randomly chosen server; after an
unknown outcome the same document (same stamp, same content) is re-sent to another random server,
up to three attempts. Writing to different servers concurrently is how multi-master writes reach
RavenDB, so concurrent writers produce genuine replication conflicts. The read-back goes to the
server that acknowledged the write: that server has the document from then on (shared documents are
never deleted), holding this write or a newer one.

Besides the check marked "both" in
[parallel_driver_converge_writes_failover](#parallel_driver_converge_writes_failover), it makes:

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Always` | shared document missing on the node that acknowledged its write | [Guarantee 5](speedrun-report.md#guarantee-5) | [Converge.cs line 252](antithesis/test/workload/Converge.cs#L252) |
| `Sometimes` | read on the acknowledging node returned a concurrent writer's newer value | [Guarantee 5](speedrun-report.md#guarantee-5) | [Converge.cs line 261](antithesis/test/workload/Converge.cs#L261) |

<a id="parallel_driver_tx_groups_failover"></a>
### `parallel_driver_tx_groups_failover.sh`

**Kind:** parallel driver · **Guarantees:** [Guarantee 4](speedrun-report.md#guarantee-4) · **Code:** [parallel_driver_tx_groups_failover.sh](antithesis/test/v1/main/parallel_driver_tx_groups_failover.sh) runs [`TxGroupsDriver` in TxGroups.cs](antithesis/test/workload/TxGroups.cs#L114) (subcommand `tx-groups-failover`)

Writes multi-document transactions to groups of documents it alone owns, and after every
acknowledged transaction reads the group back from a randomly chosen server, checking that a reader
sees a transaction entirely or not at all (atomic visibility).

How it works: a group is `txgroups/<gid>/items/00` to `items/<m-1>`, with m drawn from 2, 4 and 16
and a payload of 0, 256 or 2048 bytes per document. Every transaction on a group writes all m
documents with one fresh stamp, or (the last one, a quarter of the time) deletes all m. A group is
either plain (single-server transactions, most groups) or cluster-wide for its whole life. A plain
group is written through one home server only, so its versions descend from each other and never
conflict, whatever the clocks do; RavenDB resolves concurrent plain writes from different servers
by latest modification time, which follows each server's clock and can legitimately lose updates,
so the test avoids that case. A worker keeps writing to a group only while every transaction was
acknowledged after exactly one send; after an unknown outcome or a client re-send it moves to a
fresh group, so an earlier attempt landing late can never overlap the next transaction. A
concurrency error on a single send is a definite refusal: the worker reloads and re-sends the same
stamp. After each acknowledgement the group is read on a random server (failover and HTTP cache
off) in one of three ways: a load of all m ids, a scan of the id prefix, or a query. Replication lag
is allowed (the read may show an older transaction, or none), but never part of one or a mix of two.
In this style cluster-wide groups use the client's built-in failover; plain groups use their home
server.

| Type | Assertion | Guarantee | Made by | Where |
|---|---|---|---|---|
| `Always` | load of a transaction's documents returned only part of it or mixed transactions | [Guarantee 4](speedrun-report.md#guarantee-4) | both | [TxGroups.cs line 387](antithesis/test/workload/TxGroups.cs#L387) |
| `Always` | prefix scan returned only part of a transaction or mixed transactions | [Guarantee 4](speedrun-report.md#guarantee-4) | both | [TxGroups.cs line 390](antithesis/test/workload/TxGroups.cs#L390) |
| `Always` | query returned documents of one group from different transactions | [Guarantee 4](speedrun-report.md#guarantee-4) | both | [TxGroups.cs line 393](antithesis/test/workload/TxGroups.cs#L393) |
| `Sometimes` | read on another node saw a multi-document transaction acknowledged elsewhere whole | [Guarantee 4](speedrun-report.md#guarantee-4) | both | [TxGroups.cs line 396](antithesis/test/workload/TxGroups.cs#L396) |
| `Sometimes` | read saw an older transaction than the latest acknowledged one | [Guarantee 4](speedrun-report.md#guarantee-4) | both | [TxGroups.cs line 398](antithesis/test/workload/TxGroups.cs#L398) |
| `Sometimes` | cluster-wide group rewrite rejected because the copy it was based on was behind | [Guarantee 4](speedrun-report.md#guarantee-4) | both | [TxGroups.cs line 305](antithesis/test/workload/TxGroups.cs#L305) |
| `Sometimes` | multi-document transaction acknowledged after the client re-sent it to another node | [Guarantee 4](speedrun-report.md#guarantee-4) | failover style only | [TxGroups.cs line 285](antithesis/test/workload/TxGroups.cs#L285) |

<a id="parallel_driver_tx_groups_retry"></a>
### `parallel_driver_tx_groups_retry.sh`

**Kind:** parallel driver · **Guarantees:** [Guarantee 4](speedrun-report.md#guarantee-4) · **Code:** [parallel_driver_tx_groups_retry.sh](antithesis/test/v1/main/parallel_driver_tx_groups_retry.sh) runs [`TxGroupsDriver` in TxGroups.cs](antithesis/test/workload/TxGroups.cs#L114) (subcommand `tx-groups-retry`)

The same as [parallel_driver_tx_groups_failover](#parallel_driver_tx_groups_failover), but with one
store per server. After an unknown outcome the worker re-sends the same transaction (same stamp, so
every attempt that lands writes identical content) until it is acknowledged or out of attempts, then
moves to a fresh group. A cluster-wide group re-sends to a random server; a plain group re-sends
only to its home server.

Besides the checks marked "both" in
[parallel_driver_tx_groups_failover](#parallel_driver_tx_groups_failover), it makes:

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Sometimes` | multi-document transaction re-sent after an unknown outcome was acknowledged | [Guarantee 4](speedrun-report.md#guarantee-4) | [TxGroups.cs line 288](antithesis/test/workload/TxGroups.cs#L288) |

## Checkers that run after faults stop

The drivers have stopped and faults are off. Each checker judges the system once it has had a
chance to recover. A checker that can't reach a server in time reports that server as unresolved
and doesn't count it as data loss: availability is Guarantee 6's concern.

<a id="eventually_acked_writes_survive"></a>
### `eventually_acked_writes_survive.sh`

**Kind:** eventually · **Guarantees:** [Guarantee 1](speedrun-report.md#guarantee-1) · **Code:** [eventually_acked_writes_survive.sh](antithesis/test/v1/main/eventually_acked_writes_survive.sh) runs [`AckedWritesEventually` in AckedWrites.cs](antithesis/test/workload/AckedWrites.cs#L354) (subcommand `acked-writes-eventually`)

Reads every write any Guarantee 1 driver recorded and checks that every acknowledged one survived
with exactly its content.

How it works: it reads all Guarantee 1 ledger files, loads the acknowledged documents in batches
through a failover-capable store (retrying failed reads for up to 5 minutes while the cluster
recovers), and resolves any miss by asking every server directly until every server answers.
Writes with an unknown outcome may or may not exist; if one exists, its content must still be exact.

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Always` | acknowledged write missing after recovery | [Guarantee 1](speedrun-report.md#guarantee-1) | [AckedWrites.cs line 420](antithesis/test/workload/AckedWrites.cs#L420) |
| `Always` | acknowledged write has different content after recovery | [Guarantee 1](speedrun-report.md#guarantee-1) | [AckedWrites.cs line 427](antithesis/test/workload/AckedWrites.cs#L427) |
| `Always` | write with unknown outcome has different content after recovery | [Guarantee 1](speedrun-report.md#guarantee-1) | [AckedWrites.cs line 452](antithesis/test/workload/AckedWrites.cs#L452) |
| `Sometimes` | acknowledged write that needed a failover or re-send read back after recovery | [Guarantee 1](speedrun-report.md#guarantee-1) | [AckedWrites.cs line 433](antithesis/test/workload/AckedWrites.cs#L433) |
| `Sometimes` | write with unknown outcome found applied after recovery | [Guarantee 1](speedrun-report.md#guarantee-1) | [AckedWrites.cs line 459](antithesis/test/workload/AckedWrites.cs#L459) |

<a id="eventually_cluster_tx_consistent"></a>
### `eventually_cluster_tx_consistent.sh`

**Kind:** eventually · **Guarantees:** [Guarantee 2](speedrun-report.md#guarantee-2) · **Code:** [eventually_cluster_tx_consistent.sh](antithesis/test/v1/main/eventually_cluster_tx_consistent.sh) runs [`ClusterTxEventually` in ClusterTx.cs](antithesis/test/workload/ClusterTx.cs#L470) (subcommand `cluster-tx-eventually`)

Reconciles every account and transfer record in the database with every attempt the Guarantee 2
drivers recorded.

How it works: it groups the ledger's attempts into logical operations by id: acknowledged if any
attempt was acknowledged, rejected if every attempt sent was definitely rejected, otherwise unknown
(including attempts with an intent and no outcome). Then it reads the account pool and every
transfer record from each server directly, retrying failed reads until a 5-minute deadline, and
repeats each server's read until two consecutive reads agree, so an operation landing mid-read
can't split the picture. Each server's state is checked on its own: a lagging server may show an
older state, but it must be a consistent one. A record counts as missing only when every server
answered and none has it. Unknown operations are resolved by what exists: an account's recorded
creator, and whether a transfer's record exists on any server.

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Always` | account created by more than one acknowledged cluster-wide open | [Guarantee 2](speedrun-report.md#guarantee-2) | [ClusterTx.cs line 552](antithesis/test/workload/ClusterTx.cs#L552) |
| `Always` | account missing after its acknowledged cluster-wide open | [Guarantee 2](speedrun-report.md#guarantee-2) | [ClusterTx.cs line 553](antithesis/test/workload/ClusterTx.cs#L553) |
| `Always` | account creator is not an attempted open of that id | [Guarantee 2](speedrun-report.md#guarantee-2) | [ClusterTx.cs line 558](antithesis/test/workload/ClusterTx.cs#L558) |
| `Always` | account creator differs from its acknowledged cluster-wide open | [Guarantee 2](speedrun-report.md#guarantee-2) | [ClusterTx.cs line 559](antithesis/test/workload/ClusterTx.cs#L559) |
| `Always` | transfer record missing after its acknowledged cluster-wide transaction | [Guarantee 2](speedrun-report.md#guarantee-2) | [ClusterTx.cs line 577](antithesis/test/workload/ClusterTx.cs#L577) |
| `Always` | transfer record present although every attempt was rejected | [Guarantee 2](speedrun-report.md#guarantee-2) | [ClusterTx.cs line 579](antithesis/test/workload/ClusterTx.cs#L579) |
| `Always` | transfer record does not match any attempted transfer | [Guarantee 2](speedrun-report.md#guarantee-2) | [ClusterTx.cs line 602](antithesis/test/workload/ClusterTx.cs#L602) |
| `Always` | account balance does not match the transfer records into and out of it | [Guarantee 2](speedrun-report.md#guarantee-2) | [ClusterTx.cs line 616](antithesis/test/workload/ClusterTx.cs#L616) |
| `Sometimes` | transfer with an unknown outcome was found applied after recovery | [Guarantee 2](speedrun-report.md#guarantee-2) | [ClusterTx.cs line 583](antithesis/test/workload/ClusterTx.cs#L583) |
| `Sometimes` | transfer with an unknown outcome was found not applied after recovery | [Guarantee 2](speedrun-report.md#guarantee-2) | [ClusterTx.cs line 584](antithesis/test/workload/ClusterTx.cs#L584) |

It also makes the `Unreachable` check in the [shared code for Guarantee 2](#shared-code-for-guarantee-2)
when a read fails in a way no node fault explains (the read is then retried).

<a id="eventually_cmpxchg_claims_unique"></a>
### `eventually_cmpxchg_claims_unique.sh`

**Kind:** eventually · **Guarantees:** [Guarantee 3](speedrun-report.md#guarantee-3) · **Code:** [eventually_cmpxchg_claims_unique.sh](antithesis/test/v1/main/eventually_cmpxchg_claims_unique.sh) runs [`CmpXchgEventually` in CmpXchg.cs](antithesis/test/workload/CmpXchg.cs#L392) (subcommand `cmpxchg-eventually`)

Checks every compare-exchange key's history of acknowledged and unknown writes, and its final state.

How it works: it pairs each write's intent with its outcome: acknowledged (with the version, a Raft
index, that it produced), rejected, or unknown. Within a key, order comes from these indexes, since
each successful write produces a new, unique, increasing one. Rejected writes never applied; unknown
writes only widen what is allowed. Between two acknowledged claims of a key there must be a release
of it, so a key never has two holders at once. Then it reads every key from each server directly,
every 2 seconds for up to 5 minutes, and uses the state once all servers return the same values in
two consecutive rounds; if that never happens, the final-state checks are skipped (convergence and
availability are Guarantees 5 and 6).

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Always` | two acknowledged compare-exchange writes expected the same index | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 447](antithesis/test/workload/CmpXchg.cs#L447) |
| `Always` | two acknowledged compare-exchange writes produced the same index | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 452](antithesis/test/workload/CmpXchg.cs#L452) |
| `Always` | compare-exchange key granted to a second claim without a release of the first | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 467](antithesis/test/workload/CmpXchg.cs#L467) |
| `Always` | compare-exchange value owned by an operation that never wrote it to that key | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 500](antithesis/test/workload/CmpXchg.cs#L500) |
| `Always` | compare-exchange value has a different index than the acknowledged write that stored it | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 506](antithesis/test/workload/CmpXchg.cs#L506) |
| `Always` | compare-exchange key holds neither its last acknowledged state nor a later state an unknown write could produce | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 515](antithesis/test/workload/CmpXchg.cs#L515) |
| `Always` | acknowledged compare-exchange value missing at end of run without a release that could explain it | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 521](antithesis/test/workload/CmpXchg.cs#L521) |
| `Sometimes` | compare-exchange key claimed by more than one acknowledged claim during the run | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 473](antithesis/test/workload/CmpXchg.cs#L473) |
| `Sometimes` | compare-exchange value written with an unknown outcome found at end of run | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 503](antithesis/test/workload/CmpXchg.cs#L503) |

<a id="eventually_recovers_after_faults"></a>
### `eventually_recovers_after_faults.sh`

**Kind:** eventually · **Guarantees:** [Guarantee 6](speedrun-report.md#guarantee-6) · **Code:** [eventually_recovers_after_faults.sh](antithesis/test/v1/main/eventually_recovers_after_faults.sh) runs [`RecoversEventually` in Recovers.cs](antithesis/test/workload/Recovers.cs#L9) (subcommand `recovers-after-faults-eventually`)

Checks that the cluster serves clients again within 120 seconds after faults stop.

How it works: it repeats one recovery attempt, 2 seconds apart, until an attempt succeeds and every
server has answered, or the window ends. Each attempt opens a fresh failover-capable store over all
three servers, so no stale state from the fault period carries over, then (1) stores a new document
with an ordinary session and reads it back in a new session, and (2) stores a new document with a
cluster-wide session, which needs a Raft leader, and reads it back. Every attempt uses fresh ids, so
an attempt with an unknown outcome is simply abandoned. Each attempt also asks every server that
hasn't answered yet for its database statistics: a server still unreachable at the end of the window
is a failure.

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Always` | cluster recovered within the window after faults stopped | [Guarantee 6](speedrun-report.md#guarantee-6) | [Recovers.cs line 91](antithesis/test/workload/Recovers.cs#L91) |
| `Always` | every server answered within the window after faults stopped | [Guarantee 6](speedrun-report.md#guarantee-6) | [Recovers.cs line 97](antithesis/test/workload/Recovers.cs#L97) |
| `Sometimes` | first recovery attempt failed and a later one succeeded | [Guarantee 6](speedrun-report.md#guarantee-6) | [Recovers.cs line 102](antithesis/test/workload/Recovers.cs#L102) |

<a id="eventually_replicas_converge"></a>
### `eventually_replicas_converge.sh`

**Kind:** eventually · **Guarantees:** [Guarantee 5](speedrun-report.md#guarantee-5) · **Code:** [eventually_replicas_converge.sh](antithesis/test/v1/main/eventually_replicas_converge.sh) runs [`ConvergeEventually` in Converge.cs](antithesis/test/workload/Converge.cs#L284) (subcommand `replicas-converge-eventually`)

Waits for every server to hold the same documents, then checks that every acknowledged write
recorded in the ledger is on every server.

How it works: every 5 seconds it asks each server directly for its statistics. When all servers
report the same document count and no conflicts, it streams every document from each server and
compares the lists of ids and change vectors (RavenDB's per-document version history). It stops when
the lists are identical, or when the 300-second window ends; replication reconnects at least every
30 seconds, so a healthy cluster converges well within that. Divergence is asserted only at the end
of the window, from one final read of every server. If a server never answers, nothing is asserted
about convergence. Then, on the last full set of lists: every acknowledged write in the ledger (the
Guarantee 1 write-once documents, the Guarantee 2 accounts and transfer records, and the Guarantee 5
shared documents) must be on every server, and every shared document's content must be intact and
one some writer attempted. Writes with an unknown outcome may be absent, but then absent on every
server. Guarantee 4 groups are deleted and recreated, so they are covered by the list comparison
only.

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Sometimes` | replicas still differed when the convergence check started | [Guarantee 5](speedrun-report.md#guarantee-5) | [Converge.cs line 348](antithesis/test/workload/Converge.cs#L348) |
| `Always` | replicas did not converge within the window after faults stopped | [Guarantee 5](speedrun-report.md#guarantee-5) | [Converge.cs line 366](antithesis/test/workload/Converge.cs#L366) |
| `Always` | nodes hold unresolved document conflicts after the convergence window | [Guarantee 5](speedrun-report.md#guarantee-5) | [Converge.cs line 371](antithesis/test/workload/Converge.cs#L371) |
| `Always` | acknowledged write missing on a node after the convergence window | [Guarantee 5](speedrun-report.md#guarantee-5) | [Converge.cs line 458](antithesis/test/workload/Converge.cs#L458) |
| `Always` | shared document holds content no writer attempted after convergence | [Guarantee 5](speedrun-report.md#guarantee-5) | [Converge.cs line 467](antithesis/test/workload/Converge.cs#L467) |
| `Sometimes` | a converged document carries changes made through more than one node | [Guarantee 5](speedrun-report.md#guarantee-5) | [Converge.cs line 383](antithesis/test/workload/Converge.cs#L383) |

<a id="eventually_tx_all_or_nothing"></a>
### `eventually_tx_all_or_nothing.sh`

**Kind:** eventually · **Guarantees:** [Guarantee 4](speedrun-report.md#guarantee-4) · **Code:** [eventually_tx_all_or_nothing.sh](antithesis/test/v1/main/eventually_tx_all_or_nothing.sh) runs [`TxGroupsEventually` in TxGroups.cs](antithesis/test/workload/TxGroups.cs#L404) (subcommand `tx-groups-eventually`)

Reads groups the Guarantee 4 drivers created on every server, in every read style, and checks each
read is all-or-nothing.

How it works: it picks up to 30 groups at random from the ledger and reads each on each server
through that server's own store (failover and HTTP cache off), by id load, prefix scan and query. A
failed read is retried a few times, 2 seconds apart, then that server is skipped for that group.
Servers may still differ while replication catches up; only a mix within one read is a violation.

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Always` | load after faults stopped returned only part of a transaction or mixed transactions | [Guarantee 4](speedrun-report.md#guarantee-4) | [TxGroups.cs line 450](antithesis/test/workload/TxGroups.cs#L450) |
| `Always` | prefix scan after faults stopped returned only part of a transaction or mixed transactions | [Guarantee 4](speedrun-report.md#guarantee-4) | [TxGroups.cs line 453](antithesis/test/workload/TxGroups.cs#L453) |
| `Always` | query after faults stopped returned documents of one group from different transactions | [Guarantee 4](speedrun-report.md#guarantee-4) | [TxGroups.cs line 456](antithesis/test/workload/TxGroups.cs#L456) |
| `Sometimes` | group rewritten by several transactions read whole after faults stopped | [Guarantee 4](speedrun-report.md#guarantee-4) | [TxGroups.cs line 459](antithesis/test/workload/TxGroups.cs#L459) |
| `Sometimes` | group of 16 or more documents read whole after faults stopped | [Guarantee 4](speedrun-report.md#guarantee-4) | [TxGroups.cs line 461](antithesis/test/workload/TxGroups.cs#L461) |

## Setup

<a id="setup"></a>
- [antithesis/test/entrypoint.sh](antithesis/test/entrypoint.sh): the workload container's
  entry point. Runs the `setup` command, then stays idle while Antithesis runs the test commands.
- [Setup.cs](antithesis/test/workload/Setup.cs): forms the three-server cluster through the admin API (bootstrap the
  first server, add the other two, wait for three members and a leader), creates the test database
  with replication factor 3, waits until it is on all three servers, then makes the two assertions
  below and signals `setup_complete`. Every step is retried every 2 seconds, for up to 10 minutes.
- [antithesis/test/Dockerfile](antithesis/test/Dockerfile): builds the workload program with the
  .NET SDK and copies it, the test commands and the entry point into the workload image.

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Always` | Setup: cluster has 3 members and the test database is on all 3 | none | [Setup.cs line 106](antithesis/test/workload/Setup.cs#L106) |
| `Reachable` | Setup: workload reached the ready state | none | [Setup.cs line 108](antithesis/test/workload/Setup.cs#L108) |

## Shared code

| File | What it holds |
|---|---|
| [Program.cs](antithesis/test/workload/Program.cs) | The entry point: maps each subcommand to its class, prints and records any exception that escapes a command or a background task, and turns it into exit code 1. |
| [Config.cs](antithesis/test/workload/Config.cs) | The three server URLs and the database name (overridable by environment variables). |
| [Common.cs](antithesis/test/workload/Common.cs) | Stores of both client styles with the 15-second request timeout, the 60-second guard for hung calls, the node-fault classifier, the errors file, SDK randomness, and the ledger. |
| [Workload.csproj](antithesis/test/workload/Workload.csproj) | The project file: .NET 10, RavenDB.Client 6.0.105 and the Antithesis SDK. |
| [`AckedWritesCommon` in AckedWrites.cs](antithesis/test/workload/AckedWrites.cs#L33) | Guarantee 1: building write-once documents with checksums, content checks, and asking every server directly for a document. |
| [`ClusterTxCommon` in ClusterTx.cs](antithesis/test/workload/ClusterTx.cs#L46) | Guarantee 2: the account pool, the outcome rules (a concurrency error is a rejection only after a single send), and the handler for errors no node fault explains. It makes one check, used by both Guarantee 2 drivers and the Guarantee 2 checker (table below). |
| [`CmpXchgCommon` in CmpXchg.cs](antithesis/test/workload/CmpXchg.cs#L33) | Guarantee 3: the key pool and the one function that sends a compare-exchange write, recording intent and outcome. It checks every definite answer the server gives, for both Guarantee 3 drivers (table below). |
| [`TxGroupsCommon` in TxGroups.cs](antithesis/test/workload/TxGroups.cs#L30) | Guarantee 4: group document ids, per-server read stores, and the read that classifies what a reader saw (complete, consistent, which transaction). |
| [`ConvergeCommon` in Converge.cs](antithesis/test/workload/Converge.cs#L30) | Guarantee 5: the shared document pool, content checks, and reading each server's full list of documents and change vectors. |

<a id="shared-code-for-guarantee-2"></a>
Checks made in the shared code for Guarantee 2, by all three Guarantee 2 commands:

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Unreachable` | unexpected server error during a cluster-wide transaction | [Guarantee 2](speedrun-report.md#guarantee-2) | [ClusterTx.cs line 108](antithesis/test/workload/ClusterTx.cs#L108) |

<a id="shared-code-for-guarantee-3"></a>
Checks made in the shared code for Guarantee 3, on every acknowledged or rejected compare-exchange
write of both Guarantee 3 drivers:

| Type | Assertion | Guarantee | Where |
|---|---|---|---|
| `Always` | successful compare-exchange write returned an index or value other than its own | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 111](antithesis/test/workload/CmpXchg.cs#L111) |
| `Always` | rejected compare-exchange write was told the index it expected is current | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 116](antithesis/test/workload/CmpXchg.cs#L116) |
| `Always` | compare-exchange write reported as rejected although its own value is stored | [Guarantee 3](speedrun-report.md#guarantee-3) | [CmpXchg.cs line 118](antithesis/test/workload/CmpXchg.cs#L118) |
