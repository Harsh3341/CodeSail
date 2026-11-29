FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY src/CodeSail.Core src/CodeSail.Core
COPY src/CodeSail.Worker src/CodeSail.Worker
RUN dotnet publish src/CodeSail.Worker -c Release -o /out --no-self-contained

FROM node:24-bookworm-slim AS node

FROM mcr.microsoft.com/dotnet/runtime:10.0-bookworm-slim
RUN apt-get update && apt-get install -y --no-install-recommends git ca-certificates libatomic1 && rm -rf /var/lib/apt/lists/*
COPY --from=node /usr/local/ /usr/local/
WORKDIR /app
COPY --from=build /out .
USER $APP_UID
ENTRYPOINT ["dotnet", "CodeSail.Worker.dll"]
