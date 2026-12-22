FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY Directory.Build.props ./
COPY src/IneMcpServer/IneMcpServer.csproj src/IneMcpServer/packages.lock.json src/IneMcpServer/
RUN dotnet restore src/IneMcpServer --locked-mode
COPY src/IneMcpServer src/IneMcpServer
RUN dotnet publish src/IneMcpServer --no-restore -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# La imagen base escucha en 8080; se cambia con ASPNETCORE_HTTP_PORTS.
ENV MCP_TRANSPORT=http
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "IneMcpServer.dll"]
