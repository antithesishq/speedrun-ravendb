# System Brief: RavenDB

**Target:** RavenDB server — https://github.com/ravendb/ravendb · https://ravendb.net
**Researched:** 2026-11-01 · **Code access:** public. The server is under AGPLv3 unless a commercial key is installed; client libraries are MIT (see `LICENSE.txt`). Local tree-only checkout at `src/ravendb`, branch `v7.2`.
**Purpose:** fast orientation on an unfamiliar system for an Antithesis SE.

## 1. What it is, in plain terms

RavenDB is a database that stores application data as JSON *documents* (one record looks like one JSON object, such as an order or a user) instead of rows in tables. An application writes and reads those documents through a client library, and RavenDB promises that a group of writes in one *session* either all happen or none do (an ACID transaction). It also keeps searchable *indexes* over the documents so that queries are fast. In production it usually runs as a cluster of three or more servers, each holding a full copy of each database it is assigned, so the data survives losing a machine.

How a request flows: the client sends a batch of changes over HTTP to any server that holds the database. That server commits the batch to its own disk (its storage engine is Voron, written in-house) and replies "done". After that, in the background, it pushes the change to the other copies (*replication*). Every copy accepts writes (*multi-master*), so two copies can change the same document at the same moment; a version stamp on each document (the *change vector*) detects this, and a conflict-resolution rule settles it. Separately, a consensus protocol (Rachis, RavenDB's own Raft implementation) keeps the cluster's shared settings consistent on every node: which nodes exist, which databases live where, index definitions, and *compare-exchange* values. Writes that must never conflict can be sent as a *cluster-wide transaction*, which goes through Rachis and is only acknowledged once a majority of nodes agree.

Project facts: C# on .NET 10 (about 80 MB of C#, plus about 14 MB of TypeScript for the web admin UI, *Studio*). Started in 2010 by Hibernating Rhinos, now RavenDB Ltd. The default branch is `v7.2`. Several release lines are maintained at once: 7.2.7, 6.2.20 and 7.1.12 all shipped in Sept–Oct 2026, roughly one release a month per line. Commits land daily. Customers can stay on an older line (6.2 is still patched) for a long time.

**Why this matters for testing.** RavenDB has two consistency models side by side: replication between copies that settles over time, and strong consensus for cluster-wide state and cluster transactions. The seam between them is where the trouble is. A bug here rarely crashes the server. More often it quietly does the wrong thing: a write that was acknowledged and later vanishes, a stale read from a node that was promoted too early, a conflict resolved in favour of the wrong version, or an index that never catches up.

## 2. Components and how they fit together

```mermaid
flowchart LR
  C[Client app + Raven.Client<br/>request executor] -->|HTTP REST, any node| N1
  C -->|failover / topology refresh| N2
  subgraph Cluster["Cluster: 3 nodes (A, B, C)"]
    subgraph N1["Node A: Raven.Server"]
      R1[Rachis consensus] --- SM1[Cluster state machine]
      D1[Database copy<br/>DocumentsStorage + TxMerger] --- V1[(Voron storage)]
      D1 --- I1[Indexes<br/>Lucene / Corax]
    end
    subgraph N2["Node B"]
      R2[Rachis] --- D2[Database copy]
    end
    subgraph N3["Node C"]
      R3[Rachis] --- D3[Database copy]
    end
  end
  R1 -.->|Raft log, votes, snapshots over TCP| R2
  R1 -.-> R3
  D1 ==>|document replication over TCP| D2
  D2 ==> D3
  D3 ==> D1
  SM1 -.->|database topology, cluster tx results| D1
```

*The shape comes from `docker/compose/linux-cluster/docker-compose.yml` (three `ravendb/ravendb-nightly:7.2-ubuntu-latest` containers, HTTP on 8080, cluster TCP on 38888, `Setup.Mode=None`, unsecured) and from the directory layout of `src/Raven.Server`. Solid arrows are client requests. Dotted arrows are consensus and control traffic (Rachis). Thick arrows are document replication between copies of the same database, which runs in every direction between all copies.*

| Component | What it is |
|---|---|
| **Raven.Server** | **Role:** the single server process. It holds the HTTP API, the cluster member and every database copy on that node.<br>**Note:** this is the only thing to deploy. There is no separate coordinator, metadata store or proxy. |
| **Rachis** (`src/Raven.Server/Rachis`) | **Role:** RavenDB's own Raft. It elects one leader, which orders cluster commands into a log that every node replays (`Leader`, `Follower`, `Candidate`, `Elector`, `InstallSnapshot`, `AppendEntries`).<br>**Note:** a home-grown consensus implementation. The 2022 Antithesis POC found a NullReferenceException here ("Failed to talk to candidate", RavenDB-19632). |
| **Cluster state machine** (`ServerWide/ClusterStateMachine*.cs`, `ServerStore.cs`) | **Role:** applies committed Rachis commands: database records, topology, compare-exchange, cluster transactions, licence.<br>**Note:** if this goes wrong, every node agrees on the wrong state. |
| **Cluster observer / maintenance** (`ServerWide/Maintenance`) | **Role:** the leader watches each database copy's health and progress, and moves copies between *member*, *promotable* and *rehab*.<br>**Note:** the account notes cite a postmortem where a copy was promoted to serve reads before replication had caught up. |
| **Document database** (`Documents/DocumentDatabase.cs`, `DocumentsStorage.cs`, `TransactionMerger`) | **Role:** one database copy. Concurrent client transactions are merged into a single storage write transaction to save fsyncs.<br>**Note:** this merging is in the path of every single write. |
| **Replication** (`Documents/Replication`: `Incoming`, `Outgoing`, `ConflictManager`, `ChangeVector*`) | **Role:** streams changes between copies of a database, plus *external* and *pull* replication to other clusters.<br>**Note:** change-vector comparison and conflict handling decide which version survives. |
| **Voron** (`src/Voron`) | **Role:** the storage engine. Memory-mapped B+trees with a write-ahead journal, built in-house.<br>**Note:** it handles crash recovery and fsync behaviour; it has `NonDurabilitySupport` and `RecoveryError` events. |
| **Indexing: Lucene.Net (forked) and Corax** (`src/Corax`, `Documents/Indexes`) | **Role:** indexes are updated in the background after commit. Corax is the newer in-house search engine.<br>**Note:** queries are *eventually* consistent with writes unless the client asks to wait for indexing. |
| **Sharding** (`Documents/Sharding`, `ServerWide/Sharding`) | **Role:** splits one database across groups of nodes by *bucket*, and moves buckets between groups (*bucket migration*).<br>**Note:** this is newer code (6.0+), and migration moves data around while live writes continue. |
| **Raven.Client** | **Role:** the .NET client. It tracks cluster topology, fails over between nodes and picks a node per request.<br>**Note:** how the client fails over sets what the application sees during a failover. Clients in other languages live in separate repos. |
| **Licence manager** (`src/Raven.Server/Commercial`) | **Role:** enforces licence limits on cluster size, cores, memory and features.<br>**Note:** it decides how large a test cluster can be (see Open Questions). |

**Vocabulary**

- *Node tag*: a short letter (A, B, C) naming each server in the cluster. Logs and topology always use these letters.
- *Database group / topology*: the list of nodes that hold a copy of a given database. Not every node holds every database.
- *Member / Promotable / Rehab*: a copy's status. A *member* serves traffic. A *promotable* copy is still catching up after being added. A copy goes to *rehab* when it has fallen behind or been unreachable.
- *Change vector*: a version stamp on every document listing, per node, how many changes that node has made. Comparing two change vectors tells you whether one version came after the other or whether they are in conflict.
- *Conflict*: two copies changed the same document without seeing each other's change. RavenDB resolves it with the latest-wins rule, a script, or by keeping both for the user to resolve.
- *Compare-exchange*: a cluster-wide key/value that can only be changed if its current version matches. It goes through Rachis, so it is strongly consistent. Used for uniqueness constraints and locks.
- *Cluster-wide transaction*: a session committed through Rachis instead of to one node. It is all-or-nothing across the cluster and checks compare-exchange guards.
- *Etag*: a local, ever-increasing sequence number for changes on one copy. Replication and indexing use it to remember how far they have got.
- *Tombstone*: a marker left behind when a document is deleted, so that the deletion can replicate. If tombstones are cleaned up too early, deleted documents can come back.
- *Write assurance* (`WaitForReplicationAfterSaveChanges`): the client asks the server not to reply until N other copies have the write.

## 3. Where the hard problems are

1. **Acknowledged writes lost during failover or promotion.** A normal write is acknowledged once one node has committed it. If that node dies before replicating, or if a copy that is behind becomes the one serving traffic, the write can vanish or reads can go back in time. Tests: `test/SlowTests/Server/Replication/ReplicationWriteAssurance.cs`, `test/SlowTests/Cluster/ClusterMaintenanceTest.cs`, `ClusterObserverTests.cs`, `test/RachisTests/DatabaseCluster`.
2. **Conflict resolution choosing the wrong version, or deleted data coming back.** Change-vector comparison, the latest-wins rule and tombstone cleanup together decide which version survives. A mistake here is invisible until someone reads the document. Tests: `ReplicationConflictsTests.cs`, `ReplicationAutomaticConflictResolution.cs`, `ReplicationTombstoneTests.cs`, `ReplicationCleanTombstones.cs`.
3. **Cluster-wide transactions and compare-exchange.** These promise all-or-nothing behaviour and uniqueness across the cluster. They mix Rachis ordering with each node's local apply, and with replication of the same documents. Tests: `test/SlowTests/Cluster/ClusterTransactionTests.cs`, `ParallelClusterTransactionsTests.cs`, `CompareExchangeTests.cs`, `test/StressTests/Cluster/ClusterTransactionTestsStress.cs`.
4. **Rachis itself.** Elections, log divergence, snapshot install and topology changes in a Raft implementation the maintainers wrote themselves. Tests: `test/RachisTests/ElectionTests.cs`, `LogDivergenceTests.cs`, `TopologyChangesTests.cs`, `AddNodeToClusterTests.cs`, `EmergencyOperations.cs`, `test/StressTests/Rachis`.
5. **Sharding bucket migration.** Moving buckets of documents between shards while writes continue, with replication and cluster transactions in play. Tests: `test/SlowTests/Sharding/BucketMigration`, `Sharding/Cluster`, `Sharding/Replication`.
6. **Storage durability and crash recovery (Voron).** Journal replay after a torn write or power loss, and fsync handling. Tests: `test/SlowTests/Voron`, `test/StressTests/Voron`.
7. **Index correctness and staleness.** An index that silently misses a document, or claims to be up to date when it is not. This is quieter than a crash but easy to check. Tests: `test/SlowTests/Server/Documents/Indexing`, `test/StressTests/Corax`.
8. **Mixed-version clusters during a rolling upgrade.** `test/InterversionTests` (`MixedClusterTests.cs`, `ClusterMaintenanceSupervisorInterversionTests.cs`) shows that the maintainers worry about nodes on different versions sharing one cluster.

**How the project tests itself today**

- xUnit v3 suites: `FastTests`, `SlowTests` (plus `SlowTests.Issues`, mostly tests named after tracker issues `RavenDB_NNNNN`), `RachisTests`, `StressTests`, `InterversionTests`, `LicenseTests`, `EmbeddedTests`.
- Clusters run inside a single test process. The test infrastructure (`test/Tests.Infrastructure`) starts several servers in one process, which is how most cluster tests run. `Raven.Embedded` and `Raven.TestDriver` also start a server in-process for users.
- Randomized and stress-style tests exist: `test/SlowTests/Voron/CompactTrees/FuzzyUpserts.cs`, `CollisionsOfReduceKeyHashes_StressTests.cs`, and the `StressTests` tree (cluster, attachments, time series).
- Microbenchmarks live under `bench/` (BenchmarkDotNet), including `SubscriptionFailover.Benchmark`.
- The repo ships `AGENTS.md`, `CLAUDE.md` and a `.agents` directory, so the maintainers use AI coding agents.

## 4. How it might be tested

**Environment.** Three `ravendb/ravendb` containers, the layout of the repo's own `docker/compose/linux-cluster/docker-compose.yml`: `Setup.Mode=None`, `Security.UnsecuredAccessAllowed=PublicNetwork`, `License.Eula.Accepted=true`, plus a workload container using a client (the .NET `Raven.Client`, or the Node, Python or Go client). There are no external dependencies: no ZooKeeper, no object store and no separate metadata database. The nodes are joined into a cluster through the admin HTTP API (`/admin/cluster/node`). After that, a database is created with replication factor 3. Licensing caps cluster size (see Open Questions). The smallest useful topology is a 3-node cluster holding one database with replication factor 3.

**What to check.**
- An acknowledged write sent with write assurance to a majority is readable from every member copy once the faults stop and the cluster settles.
- Every copy of a database converges to identical document contents and change vectors once the faults stop.
- A cluster-wide transaction that was acknowledged is never partly applied. A compare-exchange key never has two values accepted at the same version.
- Uniqueness built on compare-exchange holds: two clients reserving the same key cannot both succeed.
- A conserved total holds: money moved between documents in cluster-wide transactions keeps the same sum on every copy after settling.
- A deleted document never comes back after tombstone cleanup and replication.
- Once a waited-for-indexing query returns, its results match a brute-force scan of the documents.
- Raft safety: at most one leader per term, and committed cluster log entries are never reordered or lost.

**What to do to it.** Kill and restart nodes, and partition the leader or a minority, while writes continue. Add and remove nodes. Add a database copy and let it go from promotable to member under load, which is the premature-promotion race from the account notes. Move the database's preferred node. Run a rolling upgrade across versions (6.2 → 7.x). Back up and restore, compact a database, cause memory pressure and slow disks (the account notes cite instability under memory pressure and latency-induced I/O spikes), and in sharded mode, migrate buckets.

**System-specific oracle.** Compare a single node with no faults against a clustered database running the same operation history. Compare copies against each other, since every copy must converge. Check cluster-transaction results against a serial model of compare-exchange.

## Open questions

- **Licensing for a multi-node test cluster.** The 7.x docs say an unlicensed server runs unsecured only, with at most 1 node, 3 cores and 6 GB RAM. A 3-node cluster therefore needs a licence key. The free options are the *Community* licence (1 year, renewable, 60-core cap per customer, index and subscription limits, must run the latest major version) and the *Developer* licence (6 months, development use only, fully featured). An unofficial mirror lists the developer licence at 9 cores, 36 GB and 3 nodes, but that is unconfirmed. The 2022 POC notes say the free licence limited the cluster to 3 nodes. Not established: whether the key can be passed by environment variable (`RAVEN_License` / `License.Path`) without a network call home, and whether licence validation reaches the network, which matters in an isolated test environment. Clusters larger than 3 nodes, and sharding across many nodes, likely need a commercial or trial key.
- Which release line paying customers mostly run (6.2 LTS, 7.1 or 7.2), and how many run sharding versus classic replication.
- Whether customers rely mainly on cluster-wide transactions or on the default single-node commit with eventual replication. This decides which of items 1–3 in [Where the hard problems are](#3-where-the-hard-problems-are) matters most.
- Whether RavenDB Cloud (the managed service) runs any patches or configuration that differ from the open-source tree.
- Other systems not briefed: RavenDB Cloud (the managed hosting control plane), Studio (the web admin UI, inside this repo), the client SDKs in separate repos, and Raven.Quill (`src/Raven.Quill`, purpose not established).

## Sources and assumptions

- `gh api repos/ravendb/ravendb`: C#, about 955 MB, created 2010-03, last pushed 2026-10-30, default branch `v7.2`. Releases from the same API.
- Tree-only checkout at `/home/exedev/ravendb/src/ravendb` (HEAD `c4fd7d4ae`). Only directory and file names were read, plus `docker/compose/linux-cluster/docker-compose.yml`, `Directory.Packages.props` and `LICENSE.txt`. No source files were opened. Nothing was built or run, and the compose topology comes from the config file, not from running it.
- Licence limits come from a web search over docs.ravendb.net (`/7.2/licensing/overview`, `/start/licensing/licensing-overview`, the setup-wizard licence-key page). The developer-licence resource figures come from an unofficial mirror and are unconfirmed.
- Account context (POC history, postmortem themes) comes from `antithesis/scratchbook/inputs.md`, which draws on internal Salesforce and Zulip notes.
- **OSS components seen in use** (from `Directory.Packages.props`, `libs/`, docker files):
  - Search and indexing: Lucene.Net 3.0 (a RavenDB-built package in `libs/`), Lucene.Net.Contrib.Spatial.NTS, Spatial4n. Corax is in-house.
  - Scripting: Jint (JavaScript interpreter for patches, ETL and subscriptions; a `-ravendb` fork in `libs/`).
  - Storage and compression: Voron (in-house), zstd (`libs/libzstd`, ZstdSharp), Snappier, SharpCompress. The native platform layer is `libs/librvnpal`.
  - Crypto: libsodium, BouncyCastle.
  - Runtime and web: .NET 10 and ASP.NET Core (Kestrel), Newtonsoft.Json, System.Text.Json, NLog, OpenTelemetry (OTLP exporter), Polly, Nito.AsyncEx, NodaTime, NCrontab, YamlDotNet, McMaster CommandLineUtils, Lextm SharpSnmpLib (SNMP monitoring), Microsoft.Diagnostics.Runtime (a fork in `libs/`).
  - ETL, queue and CDC integrations: Confluent.Kafka, RabbitMQ.Client, Azure Service Bus and Queues, Npgsql and Pgvector, MySqlConnector and MySqlCdc, Microsoft.Data.SqlClient, Oracle.ManagedDataAccess, Snowflake.Data, Elastic.Clients.Elasticsearch, Parquet.Net, CloudNative.CloudEvents.
  - Backup targets: AWS SDK (S3, Glacier), Azure Blob Storage, Google Cloud Storage, FluentFTP.
  - AI features: Microsoft.ML.OnnxRuntime, ML.Tokenizers, Semantic Kernel connectors (OpenAI, Azure OpenAI, Ollama, Mistral, Google, HuggingFace), OllamaSharp, SmartComponents.LocalEmbeddings.
  - Testing: xUnit v3, xRetry, BenchmarkDotNet.
  - Deployment: Docker images `ravendb/ravendb` and `ravendb/ravendb-nightly`, plus Ubuntu and Windows nanoserver Dockerfiles under `docker/`.
