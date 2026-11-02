namespace RavenAntithesis;

public static class Config
{
    // Hostnames equal container names (see antithesis/config/docker-compose.yaml).
    public static readonly string[] Nodes =
        (Environment.GetEnvironmentVariable("RAVEN_NODES")
         ?? "http://ravendb-raven1:8080,http://ravendb-raven2:8080,http://ravendb-raven3:8080")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static readonly string Database = Environment.GetEnvironmentVariable("RAVEN_DATABASE") ?? "antithesis";
}
