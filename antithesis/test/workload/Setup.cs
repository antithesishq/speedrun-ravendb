using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Antithesis.SDK;
using Raven.Client.Documents;
using Raven.Client.Exceptions;
using Raven.Client.Exceptions.Database;
using Raven.Client.ServerWide;
using Raven.Client.ServerWide.Operations;

namespace RavenAntithesis;

// Bring the system to a ready state the way an operator would, then tell Antithesis to start testing:
//   1. wait for every server to answer;
//   2. bootstrap raven1 as a one-node cluster, so it activates the licence from License.Path;
//   3. from raven1 add raven2 and raven3 (PUT /admin/cluster/node), tolerating "already a member";
//   4. wait for 3 members and a leader;
//   5. create the test database with replication factor 3;
//   6. emit the bootstrap assertions and setup_complete.
public static class Setup
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly TimeSpan Deadline = TimeSpan.FromMinutes(10);

    private static void Log(string msg) => Console.WriteLine($"{DateTime.UtcNow:O} setup: {msg}");

    public static async Task<int> RunAsync()
    {
        var first = Config.Nodes[0];
        var start = DateTime.UtcNow;
        bool TimedOut() => DateTime.UtcNow - start > Deadline;

        foreach (var node in Config.Nodes)
        {
            await RetryUntil(async () => (await Http.GetAsync($"{node}/setup/alive")).IsSuccessStatusCode,
                $"{node} alive", TimedOut);
        }

        await RetryUntil(async () => (await Http.PostAsync($"{first}/admin/cluster/bootstrap", null)).IsSuccessStatusCode,
            $"bootstrap {first}", TimedOut);

        await RetryUntil(async () =>
        {
            var status = await Http.GetFromJsonAsync<JsonObject>($"{first}/license/status");
            var type = status?["Type"]?.ToString();
            // Never log the licence itself; its type is enough.
            Log($"licence type on {first}: {type}");
            return type is not null && type != "None" && type != "Invalid";
        }, "licence active", TimedOut);

        foreach (var node in Config.Nodes.Skip(1))
        {
            await RetryUntil(async () =>
            {
                if (await IsMember(first, node))
                    return true;
                var resp = await Http.PutAsync($"{first}/admin/cluster/node?url={Uri.EscapeDataString(node)}", null);
                var body = await resp.Content.ReadAsStringAsync();
                if (resp.IsSuccessStatusCode || body.Contains("already used by node"))
                    return true;
                Log($"add {node}: HTTP {(int)resp.StatusCode}: {Truncate(body)}");
                return false;
            }, $"add {node}", TimedOut);
        }

        JsonObject? topology = null;
        await RetryUntil(async () =>
        {
            topology = await Http.GetFromJsonAsync<JsonObject>($"{first}/cluster/topology");
            var members = topology?["Topology"]?["Members"]?.AsObject();
            var leader = topology?["Leader"]?.ToString();
            Log($"members={members?.Count ?? 0} leader={leader}");
            return members?.Count == Config.Nodes.Length && !string.IsNullOrEmpty(leader);
        }, "cluster of all nodes with a leader", TimedOut);

        using var store = new DocumentStore { Urls = Config.Nodes, Database = Config.Database }.Initialize();
        await RetryUntil(async () =>
        {
            try
            {
                await store.Maintenance.Server.SendAsync(
                    new CreateDatabaseOperation(new DatabaseRecord(Config.Database), Config.Nodes.Length));
                Log($"database '{Config.Database}' created");
            }
            catch (ConcurrencyException) { Log("database already exists"); }
            catch (Exception e) when (e.Message.Contains("already exists")) { Log("database already exists"); }
            return true;
        }, "create database", TimedOut);

        int dbMembers = 0;
        await RetryUntil(async () =>
        {
            var record = await store.Maintenance.Server.SendAsync(new GetDatabaseRecordOperation(Config.Database));
            dbMembers = record?.Topology?.Members?.Count ?? 0;
            Log($"database '{Config.Database}' members={dbMembers}");
            return dbMembers == Config.Nodes.Length;
        }, "database on all nodes", TimedOut);

        var clusterMembers = topology?["Topology"]?["Members"]?.AsObject().Count ?? 0;
        var details = new JsonObject
        {
            ["cluster_members"] = clusterMembers,
            ["database_members"] = dbMembers,
            ["leader"] = topology?["Leader"]?.ToString(),
        };
        Assert.Always(clusterMembers == Config.Nodes.Length && dbMembers == Config.Nodes.Length,
            "Setup: cluster has 3 members and the test database is on all 3", details);
        Assert.Reachable("Setup: workload reached the ready state", details);
        Lifecycle.SetupComplete(details);
        Log($"setup complete: {details.ToJsonString()}");
        return 0;
    }

    private static async Task<bool> IsMember(string first, string node)
    {
        var t = await Http.GetFromJsonAsync<JsonObject>($"{first}/cluster/topology");
        var all = new List<JsonNode?>();
        foreach (var kind in new[] { "Members", "Promotables", "Watchers" })
            if (t?["Topology"]?[kind] is JsonObject o) all.AddRange(o.Select(kv => kv.Value));
        return all.Any(v => string.Equals(v?.ToString()?.TrimEnd('/'), node.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));
    }

    private static async Task RetryUntil(Func<Task<bool>> attempt, string what, Func<bool> timedOut)
    {
        while (true)
        {
            try
            {
                if (await attempt())
                {
                    Log($"ok: {what}");
                    return;
                }
            }
            catch (Exception e)
            {
                Log($"waiting for {what}: {e.GetType().Name}: {Truncate(e.Message)}");
            }
            if (timedOut())
                throw new TimeoutException($"setup timed out waiting for {what}");
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static string Truncate(string s) => s.Length > 300 ? s[..300] + "..." : s;
}
