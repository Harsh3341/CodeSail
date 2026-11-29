FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY src/CodeSail.Core src/CodeSail.Core
COPY src/CodeSail.Api src/CodeSail.Api
COPY src/CodeSail.Cloud src/CodeSail.Cloud
RUN dotnet publish src/CodeSail.Cloud -c Release -o /out --no-self-contained

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "CodeSail.Cloud.dll"]
