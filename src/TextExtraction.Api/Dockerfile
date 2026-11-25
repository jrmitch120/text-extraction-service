# Build from the repository root:
#   docker build -f src/TextExtraction.Api/Dockerfile -t text-extraction-service .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source

# Restore first, so the package layer is reused until a project file changes.
COPY Directory.Build.props Directory.Packages.props ./
COPY src/TextExtraction.Core/TextExtraction.Core.csproj src/TextExtraction.Core/
COPY src/TextExtraction.Extractors/TextExtraction.Extractors.csproj src/TextExtraction.Extractors/
COPY src/TextExtraction.Api/TextExtraction.Api.csproj src/TextExtraction.Api/
RUN dotnet restore src/TextExtraction.Api/TextExtraction.Api.csproj

COPY src/ src/
RUN dotnet publish src/TextExtraction.Api/TextExtraction.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./

# The image's built-in non-root user. Uploads are buffered under /tmp, which it can write to.
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "TextExtraction.Api.dll"]
