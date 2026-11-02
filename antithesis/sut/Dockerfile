# speedrun: pinned-ref RavenDB server image. One Dockerfile builds any ref; only build args change.
# Build context: antithesis/ (so patches/, sut/ and config/license.json are reachable).
#   7.2.x (default):  TOOLCHAIN_IMAGE=mcr.microsoft.com/dotnet/sdk:10.0 RUNTIME_IMAGE=mcr.microsoft.com/dotnet/runtime-deps:10.0-noble
#   6.0.x:            TOOLCHAIN_IMAGE=mcr.microsoft.com/dotnet/sdk:8.0  RUNTIME_IMAGE=mcr.microsoft.com/dotnet/runtime-deps:8.0
ARG TOOLCHAIN_IMAGE=mcr.microsoft.com/dotnet/sdk:10.0
ARG RUNTIME_IMAGE=mcr.microsoft.com/dotnet/runtime-deps:10.0-noble

FROM ${TOOLCHAIN_IMAGE} AS build
ARG SUT_REPO=https://github.com/ravendb/ravendb
ARG SUT_REF
ARG PATCH_SET=common
RUN apt-get update && apt-get install -y --no-install-recommends git ca-certificates && rm -rf /var/lib/apt/lists/* || true
RUN git clone --filter=blob:none --no-checkout "${SUT_REPO}" /src && git -C /src checkout --detach "${SUT_REF}"
COPY patches/ /patches/
RUN set -e; if ls /patches/${PATCH_SET}/*.patch >/dev/null 2>&1; then \
      for p in /patches/${PATCH_SET}/*.patch; do echo "applying $p"; git -C /src apply --whitespace=nowarn "$p"; done; \
    fi
WORKDIR /src
# Server only (no Studio/npm). The target framework comes from the csproj (single TargetFramework).
# Self-contained so the csproj's pinned RuntimeFrameworkVersion travels with it. Not single-file, not
# trimmed, not ReadyToRun: plain IL assemblies, so Antithesis can weave coverage into them.
# Assemblies are strong-named only on Windows, so this Linux build is unsigned (instrumentable).
RUN dotnet publish src/Raven.Server/Raven.Server.csproj -c Release -r linux-x64 --self-contained true \
      -p:PublishSingleFile=false -p:PublishTrimmed=false -p:PublishReadyToRun=false \
      -p:DebugType=portable -o /out/server \
    && echo '{}' > /out/server/settings.json

FROM ${RUNTIME_IMAGE}
ARG SUT_REF
RUN apt-get update && apt-get install -y --no-install-recommends curl ca-certificates && rm -rf /var/lib/apt/lists/*
ENV NO_COLOR=1 DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    SPEEDRUN_SUT_REF=${SUT_REF} \
    RAVEN_IN_DOCKER=true \
    RAVEN_DataDir=/var/lib/ravendb/data \
    RAVEN_Logs_Path=/var/log/ravendb/logs \
    RAVEN_License_Path=/opt/ravendb/license.json
COPY --from=build /out/server/ /opt/ravendb/server/
COPY sut/nlog.config /opt/ravendb/nlog.config
COPY config/license.json /opt/ravendb/license.json
# Coverage instrumentation: Antithesis weaves *.dll found under /opt/antithesis/catalog/ (following one
# symlink hop; System.*/Microsoft.* and strong-named assemblies are skipped). Expose only RavenDB's own
# assemblies (Raven.Server, Raven.Client, Sparrow, Sparrow.Server, Voron, Corax), not the ~300 third-party
# DLLs, via one-hop symlinks into the server directory the process actually loads from. The deps.json
# names the coverage module "Raven.Server"; the pdbs give symbols.
RUN mkdir -p /var/lib/ravendb/data /var/log/ravendb/logs /opt/antithesis/catalog/ravendb \
    && cd /opt/ravendb/server \
    && for f in Raven.Server.deps.json Raven.*.dll Raven.*.pdb Sparrow*.dll Sparrow*.pdb Voron.dll Voron.pdb Corax.dll Corax.pdb; do \
         [ -e "$f" ] && ln -s "/opt/ravendb/server/$f" "/opt/antithesis/catalog/ravendb/$f"; \
       done; \
    ls -l /opt/antithesis/catalog/ravendb
WORKDIR /opt/ravendb/server
EXPOSE 8080 38888
ENTRYPOINT ["/opt/ravendb/server/Raven.Server"]
