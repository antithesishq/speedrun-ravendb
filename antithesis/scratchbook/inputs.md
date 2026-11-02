# Inputs: RavenDB

| Field | Content |
|---|---|
| Customer | RavenDB Ltd (formerly Hibernating Rhinos), Hadera, Israel. https://ravendb.net |
| Product | RavenDB, an ACID document database written in C# (.NET), with its own Raft implementation (Rachis) for cluster state and multi-master replication between database copies |
| Repo | https://github.com/ravendb/ravendb |
| Deadline | 22:00 US Eastern on 2026-11-01, given in the invocation |
| Pre-existing artifacts | none |

## Internal notes (Glean, one read-only search)

- **Salesforce account** ([link](https://customization-innovation-129.lightning.force.com/lightning/r/Account/001Hs00002qfTHVIA2/view)):
  prospect, account score A Plus, EMEA/Israel. Outreach in 2026 to Oren Eini (founder, writes ayende.com)
  and engineers. The account notes cite RavenDB postmortems on premature node promotion serving stale
  data (a race between replication catch-up and Raft membership promotion), cluster instability under
  memory pressure, and latency-induced I/O spikes.
- **2022 proof of concept, closed lost** (Feb 2023, deferred for economic reasons):
  - Zulip: [RavenDB POC topic](https://antithesis.zulipchat.com/#narrow/stream/232425/topic/RavenDB%20POC/near/314494447).
    Found a NullReferenceException in Rachis ("Failed to talk to candidate"), filed as
    [RavenDB-19632](https://issues.hibernatingrhinos.com/issue/RavenDB-19632/Failed-to-talk-to-candidate-A-EXCEPTION-System.NullReferenceException-Object-reference-not-set-to-an-instance-of-an-object.)
    and [GitHub #15400](https://github.com/ravendb/ravendb/issues/15400), later marked Major.
  - A Node.js client oddity: [discussion #15342](https://github.com/ravendb/ravendb/discussions/15342).
  - Notes from then: "RavenDB is written in C# and therefore can not currently be instrumented";
    the free licence limited the cluster to 3 nodes. Issue tracker: https://issues.hibernatingrhinos.com/issues?q=project:%20RavenDB
  - [What did we learn from RavenDB](https://docs.google.com/document/d/1R_k1D50wqD3ra1JRod1Ny9DsgjZLpwXYItF7HdrmO6I) (mostly an empty template).
