#!/usr/bin/env bash
# Deploys The Village to Azure: infrastructure (main.bicep), then the container image, built in Azure
# Container Registry from this repo (no local Docker needed). Safe to run again to ship a new version.
#
#   az login
#   ADMIN_EMAIL=you@example.com deploy/azure/deploy.sh
#
# Settings (environment variables): ADMIN_EMAIL (required), RESOURCE_GROUP (village-rg), LOCATION (eastus),
# APP_NAME (village), DEMO (true: demo creators and fake videos), EMAIL (false; true sends real verification
# and reset emails through Azure Communication Services, billed per email). Generated passwords are kept in
# deploy/azure/.secrets.env (git-ignored) so later runs reuse them; they are also in the Key Vault.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd)"
: "${ADMIN_EMAIL:?Set ADMIN_EMAIL to the Admin account email}"
RESOURCE_GROUP="${RESOURCE_GROUP:-village-rg}"
LOCATION="${LOCATION:-eastus}"
APP_NAME="${APP_NAME:-village}"
DEMO="${DEMO:-true}"
EMAIL="${EMAIL:-false}"

command -v az >/dev/null || { echo "Install the Azure CLI first: brew install azure-cli" >&2; exit 1; }
az account show --query "{subscription:name}" -o tsv >/dev/null || { echo "Run: az login" >&2; exit 1; }

secrets="$here/.secrets.env"
[ -f "$secrets" ] && . "$secrets"
# Passwords that satisfy both PostgreSQL and the app's rules (upper, lower, digit, symbol).
DB_PASSWORD="${DB_PASSWORD:-Db-$(openssl rand -hex 16)!Aa1}"
DEMO_PASSWORD="${DEMO_PASSWORD:-Demo-$(openssl rand -hex 8)!Aa1}"
umask 077
printf 'DB_PASSWORD=%q\nDEMO_PASSWORD=%q\n' "$DB_PASSWORD" "$DEMO_PASSWORD" > "$secrets"

tag="$(git -C "$root" rev-parse --short HEAD 2>/dev/null || date +%Y%m%d%H%M%S)"
if [ -n "$(git -C "$root" status --porcelain 2>/dev/null)" ]; then tag="$tag-dirty-$(date +%H%M%S)"; fi

echo "==> Resource group $RESOURCE_GROUP ($LOCATION)"
az group create -n "$RESOURCE_GROUP" -l "$LOCATION" -o none

# Secure values go in a parameters file only the current user can read, not on the command line.
params="$(mktemp)"; trap 'rm -f "$params"' EXIT
cat > "$params" <<JSON
{ "\$schema": "https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#", "contentVersion": "1.0.0.0",
  "parameters": { "dbPassword": { "value": "$DB_PASSWORD" }, "demoPassword": { "value": "$DEMO_PASSWORD" } } }
JSON

echo "==> Infrastructure (about 10 minutes the first time)"
out="$(az deployment group create -g "$RESOURCE_GROUP" -n village -f "$here/main.bicep" \
  -p @"$params" -p appName="$APP_NAME" adminEmail="$ADMIN_EMAIL" demo="$DEMO" email="$EMAIL" imageTag="$tag" \
  --query properties.outputs -o json)"
registry="$(echo "$out" | python3 -c 'import json,sys; print(json.load(sys.stdin)["registryName"]["value"])')"
webapp="$(echo "$out" | python3 -c 'import json,sys; print(json.load(sys.stdin)["webAppName"]["value"])')"
url="$(echo "$out" | python3 -c 'import json,sys; print(json.load(sys.stdin)["url"]["value"])')"

echo "==> Image village:$tag (built in $registry)"
az acr build -r "$registry" -t "village:$tag" -t village:latest -f "$root/Dockerfile" "$root" -o none

echo "==> Restart"
az webapp restart -g "$RESOURCE_GROUP" -n "$webapp" -o none

echo "==> Waiting for $url/health"
for _ in $(seq 1 60); do
  if [ "$(curl -s -o /dev/null -w '%{http_code}' "$url/health")" = 200 ]; then break; fi
  sleep 10
done
curl -fsS -o /dev/null "$url/health" && echo "Healthy." || echo "Not healthy yet: az webapp log tail -g $RESOURCE_GROUP -n $webapp"

echo
echo "The Village: $url"
if [ "$DEMO" = true ]; then
  echo "Sign in as $ADMIN_EMAIL with the demo password in $secrets (DEMO_PASSWORD)."
fi
