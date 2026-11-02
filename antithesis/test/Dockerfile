# Workload/client image for the RavenDB harness. Build context: antithesis/test.
# Independent of the SUT ref: talks to the servers over HTTP with the official RavenDB.Client.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ENV DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
WORKDIR /build
COPY workload/*.csproj workload/
RUN dotnet restore workload/Workload.csproj
COPY workload/ workload/
RUN dotnet publish workload/Workload.csproj -c Release --no-restore -o /out/workload

FROM mcr.microsoft.com/dotnet/runtime:10.0
ENV NO_COLOR=1 PYTHONDONTWRITEBYTECODE=1 DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
RUN apt-get update && apt-get install -y --no-install-recommends curl ca-certificates && rm -rf /var/lib/apt/lists/*
COPY --from=build /out/workload/ /opt/workload/
COPY v1/ /opt/antithesis/test/v1/
COPY entrypoint.sh /opt/antithesis/entrypoint.sh
RUN chmod +x /opt/antithesis/entrypoint.sh && find /opt/antithesis/test -type f -name '*.sh' -exec chmod +x {} +
ENTRYPOINT ["/opt/antithesis/entrypoint.sh"]
