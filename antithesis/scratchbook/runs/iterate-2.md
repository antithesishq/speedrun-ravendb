# iterate-2 · 05fe1e66cfddc7b471cd2d35cc9d8788-64-9 · current@b8441640 · completed · 30 m
Report: https://honey-whale.antithesis.com/report/ldY31A1TtJXG555CuwhJ8FsG/cGAnLgt2NSf5pF-gzLWaKq4P_qwhm6eloDpZNIMtgUk.html?auth=v2.public.eyJuYmYiOiIyMDI2LTExLTAxVDA0OjIyOjI3LjIzMzA3NTA3OFoiLCJzY29wZSI6eyJSZXBvcnRTY29wZVYxIjp7ImFzc2V0IjoiY0dBbkxndDJOU2Y1cEYtZ3pMV2FLcTRQX3F3aG02ZWxvRHBaTklNdGdVay5odG1sIiwicmVwb3J0X2lkIjoibGRZMzFBMVR0SlhHNTU1Q3V3aEo4RnNHIn19ffenuqXsc0pkxjV1Le2rJSe2OKLoLlgW8z1zVS8-esyLfjBkkNqpn6XwniuLSajotv7ifoDKiLA494XJ1LuxvgE

| Property | Status | Examples | Counterexamples |
|---|---|---|---|
| No unexpected crashes: dotnet | Failing | 0 | 294 |

## Reading

- Network faults only, workload 1a271c0d. Guarantees 1–3: every Always check passed, all 20 Sometimes markers hit. The only failure is the test-client crash ([false positives](../false-positives.md#workload-dotnet-process-crash)), fixed later.
