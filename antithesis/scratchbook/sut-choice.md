# System under test: RavenDB

**Decision:** RavenDB server @ 7.2.7 (`b84416401c6cd51a7d9a17f6d2fc7604b739fdf7`), chosen by rank 0: the customer's own software is open source and buildable.
`sut.system_label` = `ravendb`. Planned topology: a 3-node cluster (licensed, key in `antithesis/config/license.json`) plus 1 workload container.

## Why RavenDB's engineers will recognize this

It is RavenDB itself: the AGPLv3 server from [github.com/ravendb/ravendb](https://github.com/ravendb/ravendb), built from the 7.2.7 release tag, the latest release on the current default branch `v7.2`. Every guarantee in [guarantees.md](guarantees.md) is a promise from RavenDB's own documentation, checked against RavenDB's own code paths: Voron's fsync and journal recovery, Rachis (their Raft), atomic guards on cluster-wide transactions, compare-exchange, and multi-master replication. The cluster layout copies the repo's own `docker/compose/linux-cluster/docker-compose.yml` (three nodes, unsecured, `Setup.Mode=None`). Antithesis has tested RavenDB before: the 2022 proof of concept found a NullReferenceException in Rachis ([RavenDB-19632](https://issues.hibernatingrhinos.com/issue/RavenDB-19632), [GitHub #15400](https://github.com/ravendb/ravendb/issues/15400)). It ran without coverage instrumentation, which .NET now supports (see [Build and instrumentation notes](#build-and-instrumentation-notes)).

## Guarantee coverage on RavenDB (3-node cluster, licensed)

| Guarantee | Expressible on RavenDB? | How / why not |
|---|---|---|
| [Guarantee 1](guarantees.md#guarantee-1) (acknowledged writes survive) | yes | ordinary sessions against any node; kill and restart nodes; read back after faults stop |
| [Guarantee 2](guarantees.md#guarantee-2) (cluster-wide transactions are conflict-free) | yes | `TransactionMode.ClusterWide` sessions through Rachis, with atomic guards; transfers between account documents, plus creating new ones |
| [Guarantee 3](guarantees.md#guarantee-3) (compare-exchange claims are unique) | yes | `PutCompareExchangeValueOperation` with index 0 (create if absent) and index-checked updates/deletes, through Rachis |
| [Guarantee 4](guarantees.md#guarantee-4) (transactions are all-or-nothing to readers) | yes | multi-document `SaveChanges` with one stamp; read with a single multi-load request or query, on any node (replication batches the transaction) |
| [Guarantee 5](guarantees.md#guarantee-5) (replicas converge) | yes | database with replication factor 3; after faults stop, compare documents and change vectors on every node |
| [Guarantee 6](guarantees.md#guarantee-6) (recovers after faults) | yes | client with failover across the 3 nodes; retry write and read back for up to 120 s after faults stop |

**Fallback without a licence (single node):** Guarantees 1, 2, 3, 4 and 6 remain expressible on a one-node cluster (cluster-wide transactions and compare-exchange still go through Rachis with a single voter, and Guarantee 4 then only covers the local node). Guarantee 5 is `n/a on single node`. An unlicensed server is capped at one node (`LicenseStatus.MaxClusterSize` defaults to 1, `LicenseManager.AssertCanAddNode` throws).

**Licence caveat for old versions:** a Community licence is only valid on the latest major version, so a pre-fix build from the 6.0 line (the leading control candidate below) may refuse the key. The leading candidate reproduces on a single node, so the pre-fix variant can fall back to one unlicensed node if needed. P6b checks this.

## Candidates considered

| Candidate | Rank | Buildable + licence | Topology ≤4+1 | ≥2 of top-3 guarantees | Control candidate | Runs in Antithesis | Verdict |
|---|---|---|---|---|---|---|---|
| RavenDB server 7.2.7 | 0 | ☑ AGPLv3, .NET 10 SDK, Linux build in a container | ☑ 3 nodes + 1 client | ☑ all of Guarantees 1–3 | ☑ two real candidates (below) | ☑ no external dependencies; licence works offline from a key | **chosen** |

No substitutes were evaluated: rank 0 outranks everything else.

## Positive-control candidates (handed to P6b)

1. **Two cluster-wide sessions both create the same document; the second gets no `ConcurrencyException`** ("Creating the same document with atomic guard doesn't throw a concurrency exception"): [RavenDB-22294](https://issues.hibernatingrhinos.com/issue/RavenDB-22294). Violates [Guarantee 2](guarantees.md#guarantee-2).
   - **Fix:** a series of commits by Igal Merhavia, Apr–Aug 2024. The first is [`f39c9e255fead58fde55378722a798641abaa7f4`](https://github.com/ravendb/ravendb/commit/f39c9e255fead58fde55378722a798641abaa7f4): document loads in a cluster-wide session wait on `LastCompletedClusterTransactionIndex` instead of the Raft index. Follow-ups are [`3d8485e59`](https://github.com/ravendb/ravendb/commit/3d8485e590be86e92e40e6f652d7a2db01e463b3), [`214fe191d`](https://github.com/ravendb/ravendb/commit/214fe191d3491385dd72a726db4f02666f16d025) ([PR #18503](https://github.com/ravendb/ravendb/pull/18503), [v6 PR #18931](https://github.com/ravendb/ravendb/pull/18931)) and [`208380c5e`](https://github.com/ravendb/ravendb/commit/208380c5ea2831cdbe466fa72e4cf46c207ccc32). All of them first appear in 5.4.202, 6.0.106 and 6.2.0.
   - **Refs:** the fix is a multi-commit series merged into a release branch, so `prefix_ref` = tag **6.0.105** (`da8f8e6b13e9094f119f2fba846c94005b4bff43`, 2024-07-16), the last 6.0 release with none of the series. `fix_ref` = tag **6.0.106** (`12288ed60c750784b78431192f6f4f1facf1a930`). The first fix commit is `f39c9e255`. 6.0.105 targets net8.0 (runtime 8.0.7). Reverting the series on 7.2.7 isn't practical (too many commits, refactored since).
   - **Affected:** 5.4 before 5.4.202, 6.0 before 6.0.106.
   - **Trigger:** a race. Session A commits a cluster-wide create of document X. Its compare-exchange guard is applied, but the document isn't applied to the database yet (the transaction merger is slow). Another Raft command (index creation, any compare-exchange put) bumps the Raft index in between. Session B then loads X, gets nothing back, and creates X too. Thread scheduling and pauses widen the window. It reproduces on a single node and on 3 nodes.
   - **Expected symptom:** two cluster-wide sessions that each create the same new document ID both get a successful `SaveChanges`. Only one version survives, so one acknowledged cluster-wide transaction is lost. For a transfer or ledger checker: an account or entry created by two acknowledged transactions, or a final total that doesn't equal the start plus the acknowledged transactions. The Guarantee 2 workload must create new documents in cluster-wide sessions (a core use of atomic guards), not only update ones created up front.
2. **A compare-exchange put with a non-zero index creates a missing key**: [RavenDB-22230](https://issues.hibernatingrhinos.com/issue/RavenDB-22230) (priority High). Violates [Guarantee 3](guarantees.md#guarantee-3).
   - **Fix:** [`acf56bf052f18c8f1b5cfecd1bb27ccee3a8a748`](https://github.com/ravendb/ravendb/commit/acf56bf052f18c8f1b5cfecd1bb27ccee3a8a748), which adds `if (Index != 0) return new CompareExchangeResult { Index = 0 };` in `CompareExchangeCommands.cs`. First in 6.2.0.
   - **Refs:** `prefix_ref` = `fix_ref^` = `6ae5d69e9888ff917db0e1167544ca0abf549013` (the v6.1 development line, net8.0).
   - **Revert option:** reverting just this fix on 7.2.7 is clean. The five-line guard is still verbatim at `src/Raven.Server/ServerWide/Commands/CompareExchangeCommands.cs:389`, so this is a cheap control to build.
   - **Affected:** every release before 6.2.0 (5.4.x, all of 6.0.x through 6.0.110).
   - **Trigger:** client A reads key K at index i, client B deletes K, then A's update "only if index = i" succeeds and re-creates K. This needs a delete racing an index-checked update. It is weak on criterion (b): a single-threaded test also shows it.
   - **Expected symptom:** an index-checked update succeeds on a key that was deleted (the index no longer matches), so two clients both believe they hold the claim, or the final value isn't the last acknowledged update.

Leading candidate: number 1, so `control: true` goes on Guarantee 2. If the 6.0.105 build fails in P6b, use number 2 with the fix reverted on 7.2.7, else the mutation fallback.

### Evaluated and not used

| Candidate | Why not |
|---|---|
| [RavenDB-23627](https://issues.hibernatingrhinos.com/issue/RavenDB-23627): a node promoted before it had all documents (fix [`7d24fa5ec`](https://github.com/ravendb/ravendb/commit/7d24fa5ec3c983190ec6e6e74b952b361b07a039), [`b3bfc12c`](https://github.com/ravendb/ravendb/commit/b3bfc12c3b73136a068a0d30063161436cfd7b6e), 5.4.210 and later) | Matches the "premature promotion" postmortem in the account notes, but fails (a): a stale read from a promoted node isn't one of our guarantees as written, and the copies still converge afterwards (Guarantee 5). The trigger also needs removing and re-adding a node during a backup. |
| [RavenDB-26877](https://issues.hibernatingrhinos.com/issue/RavenDB-26877): Voron recovery overwrites flushed data when invalid journals are skipped (fix [`690c3222`](https://github.com/ravendb/ravendb/commit/690c32221fff2982ee8551c0c6e4e1e1068d1567), 6.2.18) | Would break Guarantee 1, but only with the non-default `IgnoreInvalidJournalErrors` setting plus a corrupt journal file. Antithesis's default faults don't cause that. |
| [RavenDB-26798](https://issues.hibernatingrhinos.com/issue/RavenDB-26798): majority write assurance counts the wrong siblings (fix [`7238098f`](https://github.com/ravendb/ravendb/commit/7238098fde6a86bfa6e9d71396c126bf8684ac71), 6.2.18) | Write assurance (`WaitForReplicationAfterSaveChanges`) isn't one of the guarantees. |
| Jepsen reports [#17927](https://github.com/ravendb/ravendb/issues/17927), [#17928](https://github.com/ravendb/ravendb/issues/17928), [#17929](https://github.com/ravendb/ravendb/issues/17929) (aphyr, Dec 2023, RavenDB 6.0.2): lost update and fractured read across a session | The most recognizable reports, but closed as by design with a docs change ([ravendb/docs#1766](https://github.com/ravendb/docs/pull/1766)): a transaction is one HTTP request, not a session. No code fix exists, and they don't break the guarantees as written. |
| [RavenDB-26876](https://issues.hibernatingrhinos.com/issue/RavenDB-26876): a recreate after a cluster-wide delete is dropped by replication (fix [`5cb4aa03`](https://github.com/ravendb/ravendb/commit/5cb4aa03cb98c109ebc293bd87685208797b0c22), 7.2.5) | Screened only: the issue says it happens only on *external* replication; internal database-group replication already handles it. |

## Build and instrumentation notes

**Build from source.**
- `global.json` pins .NET SDK 10.0.401 (`rollForward: latestFeature`). Use the `mcr.microsoft.com/dotnet/sdk:10.0` image.
- The repo's `build.sh` wraps `build.ps1` (PowerShell). `debug.Dockerfile` shows the simplest container build: copy `*.sln`, `NuGet.Config`, `*.snk`, `libs/` and `src/`, run `dotnet restore` and `dotnet build src/Raven.Server/Raven.Server.csproj`, and run `Raven.Server.dll`. Studio (npm/gulp) is optional and can be skipped.
- The runtime image follows `docker/ravendb-ubuntu/Dockerfile.x64` (`runtime-deps` base, `run-raven.sh`, `RAVEN_*` environment variables).
- Prebuilt native libraries (`librvnpal.linux.x64.so`, `libzstd.linux.x64.so`) are in `libs/` (12 MB). `src/` is about 68 MB.
- The 6.0.105 pre-fix build targets net8.0 (runtime 8.0.7) and has no `global.json`, so it needs the `dotnet/sdk:8.0` image and a `runtime-deps:8.0` base.

**Estimate for about 4 builds** (current, pre-fix, two fix-verify):
- SDK image about 1 GB, shared. NuGet cache about 2 GB per SDK line.
- Builder stage about 3–4 GB of obj/bin per build. Final image about 0.6 GB each.
- Total about 20–25 GB of disk, peak 6–8 GB RAM per `dotnet build`, about 6–12 min each on 16 cores.
- The machine has 16 CPU, 62 GB RAM and 139 GB free disk, which is enough (no stop needed).

**Coverage instrumentation.** Supported for .NET:
- Antithesis instruments compiled .NET assemblies by bytecode weaving. Place the server's `*.dll` under `/opt/antithesis/catalog/` in the image. `System.*` and `Microsoft.*` are excluded by default ([.NET instrumentation](https://antithesis.com/docs/reference/sdk/dotnet/instrumentation/)).
- Strong-named (signed) assemblies are skipped. RavenDB signs only on Windows (`src/Directory.Build.props`: `SignAssembly Condition="'$(OS)' == 'Windows_NT'"`), so a Linux source build is unsigned and can be instrumented.
- The [.NET SDK](https://antithesis.com/docs/reference/sdk/dotnet/) is for .NET 10 or later. That fits 7.2.7. SDK assertions in the pre-fix 6.0.105 build (net8.0) may not be supported, but the workload's assertions live in the client anyway.
- General page: [Coverage instrumentation](https://antithesis.com/docs/product/writing_tests/instrumentation/coverage_instrumentation/).
- The 2022 POC note "C# can not currently be instrumented" no longer holds.
