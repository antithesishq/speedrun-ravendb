---
commit: b84416401c6cd51a7d9a17f6d2fc7604b739fdf7
updated: 2026-11-01
---
# Deployment topology: RavenDB 7.2.7

Three RavenDB servers form one cluster, and one workload container runs the test commands.
That is the smallest cluster where Rachis (RavenDB's Raft) keeps a majority after one server fails,
and where a database group of 3 replicas has two survivors to replicate to.

```text
                      +----------------------------+
                      | ravendb-client (workload)  |
                      | .NET test commands, C#     |
                      | official RavenDB.Client    |
                      +-------------+--------------+
                                    | HTTP :8080 (client API, failover across nodes)
          +-------------------------+--------------------------+
          v                         v                          v
 +------------------+     +------------------+       +------------------+
 | ravendb-raven1   |<--->| ravendb-raven2   |<----->| ravendb-raven3   |
 | RavenDB 7.2.7    |     | RavenDB 7.2.7    |       | RavenDB 7.2.7    |
 +------------------+     +------------------+       +------------------+
      TCP :38888 between servers: Rachis (Raft) and database replication
```

| Container | Image | Role | Runs | Connections | Replicas |
|---|---|---|---|---|---|
| `ravendb-raven1` … `ravendb-raven3` | `ravendb-ravendb:<shortref>`, built from source at the pinned ref (new Dockerfile from `templates/Dockerfile.pinned`, modelled on the repo's `docker/ravendb-ubuntu` image) | SUT | `Raven.Server`, unsecured HTTP on 8080, cluster TCP on 38888, `Setup.Mode=None`, licence from `license.json` | each other (TCP 38888), client (HTTP 8080) | 3 |
| `ravendb-client` | `ravendb-workload:<hash>`, built from `antithesis/test` | Workload | waits for the 3 servers, forms the cluster, creates the test database with replication factor 3, emits `setup_complete`, then sleeps; test commands are run by Antithesis | all servers over HTTP | 1 |

**Dependencies:** none. RavenDB has no external services.

**Cluster formation (setup, before `setup_complete`):** the client uses the admin API as an operator
would: add `raven2` and `raven3` to `raven1`'s cluster (`PUT /admin/cluster/node`), wait until the
topology shows three members and a leader, then create database `antithesis` with replication
factor 3. The licence is put on every server from the image or a mounted file
(`RAVEN_License_Path`), so whichever server is leader holds it.

**Licence:** a licence key supplied by the user (an unlicensed server is limited to one node). It
lives in `antithesis/config/license.json`, is never printed or quoted, and the servers are told not
to call home (`License.DisableAutoUpdate`, `License.DisableAutoUpdateFromApi`,
`License.DisableLicenseSupportCheck`, `License.SkipLeasingErrorsLogging`); there is no internet in
Antithesis.

**SDK:** the workload uses the Antithesis .NET SDK for assertions. SUT coverage
instrumentation for .NET is decided in setup (see `sut-choice.md`).

**Staying available after one failure:** 3 Raft members keep a majority with one down; the database
has replication factor 3, so with one replica down the other two keep accepting writes and the
client fails over (its topology lists all three). No role is pinned to a server.

**Roles for faults (`launchers.roles`):** SUT = the three servers (network faults, pause, throttle,
termination). Workload = `ravendb-client` (network faults only). No monitor.
