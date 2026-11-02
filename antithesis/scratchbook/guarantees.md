# Guarantees: RavenDB

Written for RavenDB's engineers. Each row is a promise RavenDB makes to its own clients,
stated in plain technical language.
Ranked: faults/concurrency-sensitivity × business impact, with client-checkability as the tie-breaker.
Sources are RavenDB's 7.1 documentation (docs.ravendb.net), the current docs line for the 7.x server.

| Guarantee | Statement | Source | Breaks under | Property slug | Type |
|---|---|---|---|---|---|
| [Guarantee 1](#guarantee-1) | Once `SaveChanges` returns success, every change in it is on disk and survives a crash and restart of the server that acknowledged it (durability) | [Transaction support](https://docs.ravendb.net/7.1/client-api/faq/transaction-support): "If an operation has been completed successfully, it is fsync'ed to disk." [Saving changes](https://docs.ravendb.net/7.1/client-api/session/saving-changes): "it is guaranteed that all changes are persisted in the database." | crash / restart, partition between client and server | `acked-writes-survive` | Safety |
| [Guarantee 2](#guarantee-2) | Two cluster-wide transactions that modify the same document never both succeed: each acknowledged cluster-wide transaction is applied exactly once, and a conflicting one fails with a `ConcurrencyException` (serializable, conflict-free cluster-wide transactions via atomic guards) | [Cluster transaction overview](https://docs.ravendb.net/7.1/client-api/session/cluster-transaction/overview): "Cluster-wide transactions are conflict-free." [Transaction support](https://docs.ravendb.net/7.1/client-api/faq/transaction-support): "a `ConcurrencyException` will be thrown." | crash / restart, partition, leader change, race between clients | `cluster-tx-no-lost-update` | Safety |
| [Guarantee 3](#guarantee-3) | A compare-exchange key created with "only if absent" is granted to at most one client, and a compare-exchange update succeeds only if the item's index still matches the one the client read (linearizable compare-and-set, uniqueness) | [Compare-exchange overview](https://docs.ravendb.net/7.1/compare-exchange/overview): "atomic updates, version-based conflict prevention, and Raft-based consistency"; used to "enforce uniqueness across all cluster nodes" | crash / restart, partition, leader change, race between clients | `cmpxchg-unique-claims` | Safety |
| [Guarantee 4](#guarantee-4) | A read, on any node, sees either all of a `SaveChanges` transaction's writes or none of them (atomicity with snapshot-isolated reads; a transaction replicates as one batch) | [Saving changes](https://docs.ravendb.net/7.1/client-api/session/saving-changes): "Either all operations will be saved as a single, atomic transaction or none of them will be." [Transaction support](https://docs.ravendb.net/7.1/client-api/faq/transaction-support): "_Snapshot_ isolation for read operations". [Replication overview](https://docs.ravendb.net/7.1/server/clustering/replication/replication-overview): modifications in the same transaction "will always be replicated to the destination in a single batch" | crash / restart mid-transaction, partition during replication | `tx-all-or-nothing-visible` | Safety |
| [Guarantee 5](#guarantee-5) | Once faults stop, every node in a database group converges to the same documents: a write acknowledged by any node reaches every other node (multi-master replication, eventual consistency) | [Replication overview](https://docs.ravendb.net/7.1/server/clustering/replication/replication-overview): "that write will be recorded and automatically replicated to all other nodes in the database-group"; if replication fails the node "will still accept that 'write action' and send it later" | partition, crash / restart, node moved to rehab | `replicas-converge` | Liveness / Safety |
| [Guarantee 6](#guarantee-6) | Once failures stop, a document write and a read of it succeed again within 120 s (availability after recovery) | Window inferred: no documented recovery time. [Replication overview](https://docs.ravendb.net/7.1/server/clustering/replication/replication-overview): "Data is highly available as Reads & Writes can be done on any cluster node." | faults stopping | `recovers-after-faults` | Liveness |

## Notes per guarantee

<a id="guarantee-1"></a>
### Guarantee 1: acknowledged writes survive
- **The check, in one sentence:** record every document write whose `SaveChanges` returned success (and the ones with unknown outcome separately); after faults stop, `Always` every acknowledged document reads back with its acknowledged content or a later acknowledged one.
- **Inherited from:** customer's own (Voron storage engine's fsync path).
- **Why it matters to RavenDB:** "fully ACID" is the product's headline claim (the repo's tagline is "ACID Document Database"); lost acknowledged data is the incident every database user fears.

<a id="guarantee-2"></a>
### Guarantee 2: cluster-wide transactions are conflict-free
- **The check, in one sentence:** clients move value between account documents with cluster-wide sessions; `Always` the total is conserved and each account's final balance equals its start plus exactly the acknowledged transfers (unknown outcomes allowed either way).
- **Inherited from:** customer's own (Rachis, RavenDB's Raft, plus atomic guards).
- **Why it matters to RavenDB:** cluster-wide transactions are how RavenDB users get strong consistency for money-like data; a lost update there breaks the one mode sold as conflict-free.

<a id="guarantee-3"></a>
### Guarantee 3: compare-exchange claims are unique
- **The check, in one sentence:** many clients race to claim the same compare-exchange keys with "create if absent" and index-checked updates; `Always` at most one claim per key succeeds and the final value matches the last acknowledged update.
- **Inherited from:** customer's own (Rachis).
- **Why it matters to RavenDB:** RavenDB documents compare-exchange as the way to enforce uniqueness (e.g. unique usernames or emails); a double grant is a correctness incident for every application built on it.

<a id="guarantee-4"></a>
### Guarantee 4: transactions are all-or-nothing to readers
- **The check, in one sentence:** each transaction writes a group of documents stamped with one transaction id; `Always` any read of the group (load or query, on any node) sees one consistent stamp across all of them.
- **Inherited from:** customer's own (Voron transactions, replication batching).
- **Why it matters to RavenDB:** applications rely on multi-document `SaveChanges` being atomic (an order and its line items); a half-visible transaction is silent corruption.

<a id="guarantee-5"></a>
### Guarantee 5: replicas converge
- **The check, in one sentence:** after faults stop and a settling period, `Always` every node of the database group returns the same set of documents with the same change vectors, including every acknowledged write.
- **Inherited from:** customer's own (multi-master replication, change vectors, conflict resolution).
- **Why it matters to RavenDB:** RavenDB's postmortems (cited in our account notes) include a node promoted before it caught up and served stale data; divergence between replicas is exactly that class.
- **Note:** needs a database group of two or more nodes, which needs a RavenDB licence key (an unlicensed server is limited to one node).

<a id="guarantee-6"></a>
### Guarantee 6: recovers after faults
- **The check, in one sentence:** after Antithesis stops injecting faults, retry a document write and read-back (through the normal client, which fails over between nodes) until it succeeds; `Always` it succeeded within 120 s, and `Sometimes` a first attempt failed and a later one succeeded.
- **Inherited from:** customer's own.
- **Why it matters to RavenDB:** a database that stops answering after a network blip is an outage, and the safety checks mean little against a server that accepts nothing.
