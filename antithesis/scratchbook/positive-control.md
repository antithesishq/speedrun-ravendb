# Positive control: two cluster-wide sessions both create the same document, and neither gets a ConcurrencyException

- **Kind:** historical (a real bug that shipped), run on the old release just before the fix.
- **Public reference:** [RavenDB-22294][issue], "Creating the same document with atomic guard doesn't throw a concurrency exception". Fix commits: [`f39c9e255`][c1], [`214fe191d`][c2] ([PR #18503][pr1], [v6 PR #18931][pr2]), [`3d8485e59`][c3], [`208380c5e`][c4].
- **Violates:** [Guarantee 2](guarantees.md#guarantee-2) (cluster-wide transactions are conflict-free), "Two cluster-wide transactions that modify the same document never both succeed: each acknowledged cluster-wide transaction is applied exactly once, and a conflicting one fails with a `ConcurrencyException`".
- **Trigger:** a race. Session A's cluster-wide create of document X is committed in Raft and its atomic guard is applied, but the document isn't applied to the database yet (the transaction merger is behind), and some other Raft command bumps the Raft index meanwhile. Session B's load of X waits only for the Raft index (not for the last *completed* cluster-wide transaction), gets nothing back, and creates X too; its guard check then passes. Thread scheduling, pauses and CPU starvation widen the window.
- **Expected symptom:** two cluster-wide sessions that each create the same new document ID both get a successful `SaveChanges` (no `ConcurrencyException`), and only one version survives, so one acknowledged cluster-wide transaction is lost. In a ledger or transfer checker: an entry or account created by two acknowledged transactions, or a final total that doesn't equal the starting total plus the acknowledged transactions.
- **Refs:** `prefix_ref` = `da8f8e6b13e9094f119f2fba846c94005b4bff43` (tag [6.0.105][t105], 2024-07-16). Why: the fix is a multi-commit series merged into the v6.0 release branch, not one squash commit, so `fix_ref^` isn't meaningful; 6.0.105 is the last 6.0 release containing none of it. `fix_ref` = `12288ed60c750784b78431192f6f4f1facf1a930` (tag [6.0.106][t106], the first 6.0 release with the whole series). Confirmed locally with `git merge-base --is-ancestor`: all four named fix commits are ancestors of 6.0.106 and none of 6.0.105; `git log 6.0.105..6.0.106` lists 20 commits tagged RavenDB-22294.
- **Fix present at fix_ref, absent at prefix_ref:** the load path in `src/Raven.Server/Documents/Handlers/Processors/Documents/DocumentHandlerProcessorForGet.cs:75` reads `RequestHandler.Database.RachisLogIndexNotifications.LastModifiedIndex` (the Raft index, pre-fix) at 6.0.105, and `RequestHandler.Database.ClusterWideTransactionIndexWaiter.LastIndex` at 6.0.106. That is the heart of [`f39c9e255`][c1] (written against the older `DocumentHandler.cs` on the development line, later moved into the processor). `git diff --stat 6.0.105 6.0.106` also touches `ClusterTransactionRequestProcessor.cs`, `AbstractDocumentHandlerProcessorForGet.cs` and `IncludeCompareExchangeValuesCommand.cs`, the other parts of the series.
- **How it is run:** the old release, not the fix reverted on 7.2.7. Reverting is impractical: the series is about 20 commits, adds a new index waiter and changes compare-exchange tombstone cleanup, and the code has been refactored since.
- **Affected releases:** 5.4 before 5.4.202; 6.0 before 6.0.106 (6.0.105 and earlier). Fixed in 5.4.202, 6.0.106 and 6.2.0.
- **Build:** ok, on the second attempt. Toolchain `mcr.microsoft.com/dotnet/sdk:8.0.303`, runtime `mcr.microsoft.com/dotnet/runtime-deps:8.0`. Image `ravendb-ravendb:6.0.105-p6b` (548 MB). Log: [build-prefix-ravendb-22294.txt](logs/build-prefix-ravendb-22294.txt); the failed first attempt is in [build-prefix-ravendb-22294.attempt1.txt](logs/build-prefix-ravendb-22294.attempt1.txt).

## Build details

- **Dockerfile:** [p6b/Dockerfile](p6b/Dockerfile), modelled on the skill's `Dockerfile.pinned`. Context `antithesis/`, source cloned inside the build (`git clone --filter=blob:none` then `git checkout --detach $SUT_REF`), no source copied in; `patches/common/` is empty.
- **Command:**
  `docker build -f antithesis/scratchbook/p6b/Dockerfile --build-arg SUT_REPO=https://github.com/ravendb/ravendb --build-arg SUT_REF=da8f8e6b13e9094f119f2fba846c94005b4bff43 --build-arg PATCH_SET=common --build-arg TOOLCHAIN_IMAGE=mcr.microsoft.com/dotnet/sdk:8.0.303 --build-arg RUNTIME_IMAGE=mcr.microsoft.com/dotnet/runtime-deps:8.0 -t ravendb-ravendb:6.0.105-p6b antithesis/`
- **Build step inside:** `dotnet publish src/Raven.Server/Raven.Server.csproj -c Release -r linux-x64 --self-contained true -p:DebugType=portable -o /out/server`, then `echo '{}' > settings.json`. Studio isn't built. Self-contained because the project pins `RuntimeFrameworkVersion` 8.0.7. Entrypoint `/opt/ravendb/server/Raven.Server`. The image runs as root with `RAVEN_DataDir=/var/lib/ravendb/data`.
- **Attempt 1** (`sdk:8.0`, the current 8.0.4xx SDK) failed with 29 errors `CS0214 Pointers and fixed size buffers may only be used in an unsafe context` in `src/Voron/Data/Tables/Table.cs`. The repo sets `LangVersion=preview` in `Directory.Build.props`, and the newer compiler's preview language makes iterator bodies a safe context. **Attempt 2** pinned the SDK of the same date as runtime 8.0.7 (`sdk:8.0.303`, C# 12) and built cleanly in about 2 minutes.
- **The harness Dockerfile (P5) must pin `TOOLCHAIN_IMAGE=mcr.microsoft.com/dotnet/sdk:8.0.303` for the pre-fix variant**, never the floating `sdk:8.0`.
- **Smoke check:** one container (`ravendb-p6b-check`, since removed) started with `Setup.Mode=None`, unsecured, on port 8080. `/build/version` returned `FullVersion 6.0.105-custom-60`, `ProductVersion 6.0`, `BuildVersion 60` (the `CommitHash` field shows `a377982`, a value stamped in the source tree, not the checkout; the image's `SPEEDRUN_SUT_REF` is `da8f8e6b…`). The tuning keys in [tuning.md](tuning.md) (`Cluster.TimeBeforeMovingToRehabInSec`, `Cluster.TimeBeforeAddingReplicaInSec`, the three `License.*` switches, `Logs.Mode`) all exist in the 6.0.105 server binary.

## Licence on the pre-fix release

Accepted. With `RAVEN_License_Path=/lic/license.json` (mounted read-only) and the three auto-update and support-check switches off, `/license/status` first reports `Type: None` (AGPL) on a fresh, passive node. The licence is activated from the path **when the node bootstraps a cluster and becomes leader**: after creating one database, the same endpoint reported `Type: Community`, `Expired: false`, expiry 2027-05-04, `MaxClusterSize: 3`, `DistributedCluster: true`. A 3-node cluster on 6.0.105 is therefore licensed, as long as the setup step bootstraps the cluster on a node that has the file (every node mounts it, per [deployment-topology.md](deployment-topology.md)) before adding the other two.

## Client version

RavenDB's [backward-compatibility FAQ][compat] (7.2 docs) says: "Starting with version 4.2, RavenDB clients are compatible with any server of their own version **and higher**", and that the server throws an exception for a client version it doesn't support. A 7.x client against a 6.0 server is therefore not supported.

**Recommendation: pin the workload to `RavenDB.Client` 6.0.105** (on NuGet), the same version as the pre-fix server, and use it against both 6.0.105 and 7.2.7. It is documented as compatible with both, and it is the only choice that keeps the workload byte-identical across the two versions. The current workload references 7.2.7 in `antithesis/test/workload/Workload.csproj` and must be changed. The package targets .NET 8 / .NET Standard, so the workload's `net10.0` target can keep it. Everything Guarantee 2 and Guarantee 3 need (cluster-wide sessions, atomic guards, compare-exchange operations) is in the 6.0 client. Avoid 7.x-only client APIs.

## Fault needs

The trigger is a race between two clients and the cluster-wide transaction applier, so no special fault is needed. What widens the window:
- **thread scheduling** (Antithesis's deterministic scheduler, always on);
- **node pause** (`custom.include_for_node_pause`) on the SUT containers: freezing a node between the Raft commit and the database apply;
- **node throttling** (`custom.include_for_node_throttle`): CPU starvation slows the transaction merger.

Both are in the Antithesis fault set ([fault injection][faults]; the skill reference `faults-and-launchers.md` lists them as `custom.include_for_node_pause` and `custom.include_for_node_throttle`). Nothing is missing, so no "Missing fault type" message is needed. Crashes and partitions aren't required but don't hurt.

## Criteria

| | Criterion | Evidence |
|---|---|---|
| a | Violates a T2 guarantee | Two acknowledged cluster-wide transactions on the same new document ID, no `ConcurrencyException`, one lost: a direct breach of [Guarantee 2](guarantees.md#guarantee-2) as written |
| b | Needs faults/concurrency | A race between two sessions and the lagging cluster-transaction applier; the fix's tests reproduce it only with concurrent sessions plus an interleaved Raft command |
| c | Public and recognizable | Public tracker issue [RavenDB-22294][issue], a 4-month fix series with public PRs ([#18503][pr1], [#18931][pr2]) in RavenDB's flagship ACID feature |
| d | Cheap to build | Built from source at 6.0.105 in about 2 minutes with `sdk:8.0.303`; all NuGet dependencies still resolve |

## Other candidates considered

- [RavenDB-22230][issue2] (a compare-exchange put with a non-zero index creates a missing key, [Guarantee 3](guarantees.md#guarantee-3)): kept as the backup, buildable by reverting the five-line guard of [`acf56bf05`][c5] on 7.2.7. Not chosen: weak on criterion (b), since a single-threaded test shows it, and the leading candidate built.
- The rest (RavenDB-23627, RavenDB-26877, RavenDB-26798, the Jepsen reports, RavenDB-26876) were screened out in P3; see [sut-choice.md](sut-choice.md#positive-control-candidates-handed-to-p6b).

## Considered and not used

These would raise the odds of this particular bug, and are rejected as bug-specific tuning:
- Slowing the cluster-transaction applier on purpose (a tiny merger batch size or an injected delay between the Raft commit and the document write).
- Having the workload issue unrelated Raft commands (index creation, stray compare-exchange puts) just to bump the Raft index between a create and a load.
- A single-node topology chosen only because the issue reproduces there.
- Narrowing the workload's key space to a few document IDs so that two creates of the same ID become frequent. The Guarantee 2 workload already creates new documents in cluster-wide sessions over a small shared ID space as part of its normal design; it shouldn't be shrunk further for this bug.

[issue]: https://issues.hibernatingrhinos.com/issue/RavenDB-22294
[issue2]: https://issues.hibernatingrhinos.com/issue/RavenDB-22230
[c1]: https://github.com/ravendb/ravendb/commit/f39c9e255fead58fde55378722a798641abaa7f4
[c2]: https://github.com/ravendb/ravendb/commit/214fe191d3491385dd72a726db4f02666f16d025
[c3]: https://github.com/ravendb/ravendb/commit/3d8485e590be86e92e40e6f652d7a2db01e463b3
[c4]: https://github.com/ravendb/ravendb/commit/208380c5ea2831cdbe466fa72e4cf46c207ccc32
[c5]: https://github.com/ravendb/ravendb/commit/acf56bf052f18c8f1b5cfecd1bb27ccee3a8a748
[pr1]: https://github.com/ravendb/ravendb/pull/18503
[pr2]: https://github.com/ravendb/ravendb/pull/18931
[t105]: https://github.com/ravendb/ravendb/tree/6.0.105
[t106]: https://github.com/ravendb/ravendb/tree/6.0.106
[compat]: https://docs.ravendb.net/7.2/client-api/faq/backward-compatibility
[faults]: https://antithesis.com/docs/environment/fault_injection/
