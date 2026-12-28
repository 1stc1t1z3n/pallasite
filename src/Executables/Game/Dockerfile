FROM mcr.microsoft.com/dotnet/sdk:11.0-alpine AS build
# the context is the root of the repository: the quests that ship with the server are in content/
COPY src /src
COPY content /content
WORKDIR /src/Executables/Game
RUN dotnet publish -c Release -o /src/bin/core -r linux-musl-x64 --no-self-contained -p:PublishSingleFile=true -p:PublishReadyToRun=true

# aspnet and not runtime: the server also has the management API, and without the framework it does not start
FROM mcr.microsoft.com/dotnet/aspnet:11.0-alpine
RUN apk add --no-cache icu-libs icu-data-full tzdata # korean locale; time zones, that Alpine does not bring
COPY --from=0 /src/bin/core /app
WORKDIR /app
ENTRYPOINT ["/app/Pallasite.Game"]
