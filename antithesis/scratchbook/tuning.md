# Tuning: RavenDB under test

Every setting is applied identically to every version tested.

| Setting | Value | Production default | Behaviour class it targets | Source |
|---|---|---|---|---|
| `Cluster.TimeBeforeMovingToRehabInSec` | 15 | 60 | failure detection on the timescale of injected faults: a partitioned replica is moved to rehab and back within a test | our choice |
| `Cluster.TimeBeforeAddingReplicaInSec` | 60 | 900 | the cluster observer reacting to a long-lost replica within test time | our choice |
| `Replication.RetryMaxTimeoutInSec` | 30 | 300 | failure detection on the timescale of injected faults: replication reconnect backoff (1 s doubling, capped by this value, `src/Raven.Server/Documents/Replication/ConnectionShutdownInfo.cs:43-51`) resumes within seconds of a partition healing, so convergence after faults stop fits a 120 s window instead of about 315 s | our choice (from code reading, see [replicas-converge](properties/replicas-converge.md#convergence-window)) |
| `Replication.RetryReplicateAfterInSec` | default (15) | 15 | | not changed |
| `Storage.MaxNumberOfRecyclableJournals` | 2 | 32 | storage footprint: keeps the 5–10 GB simulated disk from filling with recycled journal files over a long run (journal size and write behaviour unchanged) | our choice (applied 2026-11-01, after a hunt filled the disk) |
| `custom.memory` (Antithesis simulated machine) | 20 GB (disk 10 GB) | 10 GB (disk 5 GB) | room for three servers' journals and indexes over a multi-hour run, after shrinking payloads first | our choice (applied from the both-fixes fix-check and later hunts) |
| `License.DisableAutoUpdate`, `License.DisableAutoUpdateFromApi`, `License.DisableLicenseSupportCheck` | true | false | environment only: no internet in Antithesis | environment |
| `Logs.Mode` | Information | Operations | environment only: server logs visible to triage | environment |

Candidates kept in reserve if `Sometimes` markers show these paths are rare: smaller
`Replication.MaxItemsCount` (more, smaller replication batches); `Cluster.LogHistoryMaxEntries`
and Raft snapshotting frequency (log truncation and snapshot install).
Raft log truncation has no frequency setting: the leader truncates continuously below the lowest
index applied on every node (`src/Raven.Server/Rachis/Commands/LowestIndexUpdateCommand.cs:23`), so
snapshot install only happens for a node that falls behind a truncated log.

<a id="disk-footprint-candidates"></a>
## Disk-footprint candidates (proposed, not applied)

The simulated machine has ~5 GB of disk shared by the three servers ([false-positives](false-positives.md#disk-full-server-unresponsive)).
Documented settings that bound Voron's on-disk footprint without changing replication, cluster or
transaction semantics (they change only how much preallocated space is kept):

| Setting | Proposed | Default | Effect |
|---|---|---|---|
| `Storage.MaxNumberOfRecyclableJournals` | 2 | 32 | flushed journals are deleted instead of kept (up to 32 × 256 MB per environment) for reuse |
| `Storage.MaxScratchBufferSizeInMb` | 64 | 256 | caps each scratch `.buffers` file |
| `custom.memory` (launch parameter) | raise | — | simulated disk is half of it |

Not proposed: `Storage.ForceUsing32BitsPager` (would cap journals at 32 MB but swaps the pager, which is behaviour under test).
