#!/usr/bin/env bash
# Staging on the laptop (SPEC.md Sprint 12, "Launch checks"): the API in Release with
# ASPNETCORE_ENVIRONMENT=Staging on http://localhost:5290, its own database village_staging,
# seeded with the load test's accounts and posts. Needs the local database: `docker compose up -d --wait`.
#
#   scripts/staging.sh          migrate, build, seed (once), serve
#   scripts/staging.sh reset    drop village_staging first, then the same
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
out="$root/api/.staging"
db="village_staging"
conn="Host=localhost;Port=5432;Database=$db;Username=village;Password=village_dev"
export PATH="/usr/local/share/dotnet:$PATH"
export ASPNETCORE_ENVIRONMENT=Staging

if [[ "${1:-}" == "reset" ]]; then
  echo "Dropping $db"
  docker exec village-db dropdb -U village --if-exists --force "$db"
fi

cd "$root/api"
dotnet tool restore >/dev/null
echo "Migrating $db (created if missing)"
dotnet ef database update --project Api --connection "$conn"

echo "Building the API in Release"
dotnet publish Api -c Release -p:SkipWebApp=true -o "$out" --nologo -v quiet

mkdir -p "$out/wwwroot"   # the web app is left out of this build (-p:SkipWebApp=true)
cd "$out"
echo "Seeding the load test data (skipped if already there)"
dotnet Api.dll seed-load-data

echo "Serving staging on http://localhost:5290 (Ctrl+C stops it)"
exec dotnet Api.dll --urls http://localhost:5290
