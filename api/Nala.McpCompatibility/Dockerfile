# Build with api/ as the Docker build context.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props .
COPY Nala.McpCompatibility/ Nala.McpCompatibility/
RUN dotnet publish Nala.McpCompatibility/Nala.McpCompatibility.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_HTTP_PORTS=8080 Trial__Database=/tmp/nala-mcp-trial.db
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Nala.McpCompatibility.dll"]
