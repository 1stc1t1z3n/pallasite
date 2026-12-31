FROM mcr.microsoft.com/dotnet/sdk:11.0-alpine AS build
# the context is the root of the repository: the quests that ship with the server are in content/
COPY src /src
COPY content /content
WORKDIR /src/Executables/Single
# no .git in the context for GitVersion to read: the image tag says the version
RUN dotnet publish -c Release -o /src/bin/core -r linux-musl-x64 --no-self-contained -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:DisableGitVersionTask=true

# auth and game in one process, SQLite and in-memory cache (docs/guide/getting-started/docker.md)
FROM mcr.microsoft.com/dotnet/aspnet:11.0-alpine
RUN apk add --no-cache icu-libs icu-data-full tzdata # korean locale; time zones, that Alpine does not bring
COPY --from=0 /src/bin/core /app
COPY --chmod=755 src/Executables/Single/docker-entrypoint.sh /app/
WORKDIR /app
# /gamedata: the owner's game data, only read. /var/lib/pallasite: what must be kept. data/: made anew at every start from both
RUN sed -i 's/\r$//' docker-entrypoint.sh \
    && mv data/quests/shipped quests-shipped && rm -rf data \
    && mkdir -p data /gamedata /var/lib/pallasite \
    && chown $APP_UID:$APP_UID data /var/lib/pallasite && chmod 700 /var/lib/pallasite
# inside a container only its own network can be listened on; who gets in is set by the published ports
ENV Hosting__IpAddress=0.0.0.0 \
    Hosting__AdvertisedIpAddress=127.0.0.1 \
    LogFiles__Folder=/var/lib/pallasite/logs
USER $APP_UID
# also a plain "docker run" keeps the database out of the container's own layer
VOLUME /var/lib/pallasite
EXPOSE 11002 13001
# looks at the list of listening ports: a connection would count against the limits and fill the log
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --start-interval=2s \
    CMD netstat -ltn | grep -q ':11002 ' && netstat -ltn | grep -q ':13001 '
ENTRYPOINT ["/app/docker-entrypoint.sh"]
