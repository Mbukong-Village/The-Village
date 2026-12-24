# One image for Azure (or anywhere): the API serving the built web app from wwwroot (DECISIONS.md 8).
# Build from the repo root:  docker build -t village .
# Run: see deploy/azure/README.md (needs ConnectionStrings__Default and the settings listed there).

# ---- web app (npm workspaces: the shared client and web)
FROM node:24-alpine AS web
WORKDIR /src
COPY package.json package-lock.json ./
COPY packages/client/package.json packages/client/
COPY web/package.json web/
RUN npm ci --ignore-scripts -w web -w @village/client
COPY packages/client packages/client
COPY web web
# Empty: the app calls /api on its own site.
ENV VITE_API_BASE_URL=""
RUN npm run build

# ---- API
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS api
WORKDIR /src
COPY api/Api/Api.csproj api/Api/
COPY api/Ops.Alerts/Ops.Alerts.csproj api/Ops.Alerts/
RUN dotnet restore api/Api/Api.csproj
COPY api/Api api/Api
COPY api/Ops.Alerts api/Ops.Alerts
RUN dotnet publish api/Api/Api.csproj -c Release -o /app -p:SkipWebApp=true --no-restore
COPY --from=web /src/web/dist /app/wwwroot

# ---- runtime: non-root, plain HTTP on 8080 (Azure terminates TLS in front of it)
FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=api /app .
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true \
    Database__MigrateOnStartup=true
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Api.dll"]
