# speedrun P6b: pinned-ref RavenDB server image (temporary build check). Context: antithesis/
ARG TOOLCHAIN_IMAGE=mcr.microsoft.com/dotnet/sdk:8.0
ARG RUNTIME_IMAGE=mcr.microsoft.com/dotnet/runtime-deps:8.0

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
# Server only, no Studio. Self-contained so the pinned RuntimeFrameworkVersion travels with it.
RUN dotnet publish src/Raven.Server/Raven.Server.csproj -c Release -r linux-x64 --self-contained true \
      -p:DebugType=portable -o /out/server \
    && echo '{}' > /out/server/settings.json

FROM ${RUNTIME_IMAGE}
ARG SUT_REF
RUN apt-get update && apt-get install -y --no-install-recommends curl ca-certificates && rm -rf /var/lib/apt/lists/*
ENV NO_COLOR=1 SPEEDRUN_SUT_REF=${SUT_REF} \
    RAVEN_IN_DOCKER=true \
    RAVEN_DataDir=/var/lib/ravendb/data \
    RAVEN_Logs_Path=/var/log/ravendb/logs
COPY --from=build /out/server/ /opt/ravendb/server/
RUN mkdir -p /var/lib/ravendb/data /var/log/ravendb/logs
WORKDIR /opt/ravendb/server
EXPOSE 8080 38888
ENTRYPOINT ["/opt/ravendb/server/Raven.Server"]
