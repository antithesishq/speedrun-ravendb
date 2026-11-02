# hunt-6 · 81c696678969d77ecb38b5895f3b188c-64-9 · current@b8441640 · completed · 300 m
Report: https://honey-whale.antithesis.com/report/vL_vHHb-wonzymETFlzJ13dq/Q-wVGip4SgYRxZ4jVxhhg_7L4zYBspTO9b2vr5Q0xL8.html?auth=v2.public.eyJuYmYiOiIyMDI2LTExLTAxVDE3OjQ0OjIzLjY0MDUyNTUwOVoiLCJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiUS13VkdpcDRTZ1lSeFo0alZ4aGhnXzdMNHpZQnNwVE85YjJ2cjVRMHhMOC5odG1sIiwicmVwb3J0X2lkIjoidkxfdkhIYi13b256eW1FVEZsekoxM2RxIn19feCl_Zf0h0cQcX-YWcBz2lX3uXUTxwCAAckkxhrRtjt3_OwUJi8ya1h1RMHMbWOSC38A5Nd5svNBFBNmEoUmoQI
Turbo, `custom.memory=20`, workload 66f24079. Faults: network, node pause and node termination only (`custom.clock_skip=false`, `custom.cpu_mod=false`).

| Property | Status | Examples | Counterexamples |
|---|---|---|---|
| Always: Missed Always: account balance does not match the transfer records into and out of it | Failing | 1102 | 175 |
| Always: Missed Always: account balances do not sum to the opening balances of the accounts present | Failing | 20013 | 5050 |
| Always: Missed Always: account created by an acknowledged cluster-wide open names a different creator | Failing | 5618 | 754 |
| Always: Missed Always: account created by more than one acknowledged cluster-wide open | Failing | 3529 | 164 |
| Always: Missed Always: account creator differs from its acknowledged cluster-wide open | Failing | 1140 | 117 |
| Always: Missed Always: compare-exchange key granted to a second claim without a release of the first | Failing | 982 | 97 |
| Always: Missed Always: compare-exchange key holds neither its last acknowledged state nor a later state an unknown write could produce | Failing | 413 | 96 |
| Always: Missed Always: rejected compare-exchange write was told the index it expected is current | Failing | 30682 | 98 |
| Always: Missed Always: successful compare-exchange write returned an index or value other than its own | Failing | 27931 | 140 |
| Always: Missed Always: transfer record missing after its acknowledged cluster-wide transaction | Failing | 971 | 107 |
| Always: Missed Always: two acknowledged compare-exchange writes expected the same index | Failing | 3251 | 103 |
| Always: Missed Always: two acknowledged compare-exchange writes in one command expected the same index | Failing | 46670 | 144 |
| Always: Missed Always: two acknowledged compare-exchange writes in one command produced the same index | Failing | 46513 | 301 |
| Always: Missed Always: two acknowledged compare-exchange writes produced the same index | Failing | 3183 | 171 |
| Always: Unreachable: unexpected server error during a cluster-wide transaction | Failing | 0 | 205 |

## Reading

- Purpose: are the findings reached without clock jumps or CPU throttling? Yes. Both [duplicate-create-both-acknowledged](../violations/duplicate-create-both-acknowledged.md) (164 failing checks of "account created by more than one acknowledged cluster-wide open") and [claim-acknowledged-for-two-clients](../violations/claim-acknowledged-for-two-clients.md) (140 failing checks of "successful compare-exchange write returned an index or value other than its own") appear, with the server error that goes with the second (205).
- "Compare-exchange key holds neither its last acknowledged state…" (96) and "transfer record missing after its acknowledged cluster-wide transaction" (107) are the same effects of the double-grant bug already seen in [hunt-1](hunt-1.md) and [hunt-3](hunt-3.md) (see [false-positives.md](../false-positives.md) and the [RCA](../rca/claim-acknowledged-for-two-clients.md)).
- No server abort, no container exit. Guarantees 1, 4, 5 and 6 held; every Sometimes marker was hit.
- Second plain hunt in a row with no new signature ([hunt-5](hunt-5.md) was the first), so plain hunts on current stop here.
