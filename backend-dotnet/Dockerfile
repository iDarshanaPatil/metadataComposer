FROM mcr.microsoft.com/dotnet/sdk:9.0-alpine AS build
WORKDIR /src
COPY MetadataComposer.sln ./
COPY src/MetadataComposer.Api/MetadataComposer.Api.csproj src/MetadataComposer.Api/
COPY tests/MetadataComposer.Tests/MetadataComposer.Tests.csproj tests/MetadataComposer.Tests/
RUN dotnet restore
COPY . .
RUN dotnet publish src/MetadataComposer.Api -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0-alpine
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8000
EXPOSE 8000
USER $APP_UID
# Applies pending migrations at startup, then serves the API.
ENTRYPOINT ["dotnet", "MetadataComposer.Api.dll"]
