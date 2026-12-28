# Deploying The Village to Azure

One container image (`Dockerfile` at the repo root) holds the API and the built web app. `deploy.sh` creates
everything with `main.bicep` and ships the image.

## What it creates (in one resource group)

| Resource | Size | Rough cost |
|----------|------|------------|
| App Service plan (Linux) + Web App for Containers | B1 | ~US$13/month |
| PostgreSQL Flexible Server, database `village` | Burstable B1ms, 32 GB, 7-day backups | ~US$17/month |
| Container Registry | Basic | ~US$5/month |
| Key Vault (database connection string, demo password) | Standard | cents |
| Storage account, private `images` container (pictures in posts and comments) | Standard LRS, Hot | cents to a few US$/month, by use |

Prices are list prices at the time of writing and vary by region; check the Azure pricing calculator.
Delete everything with `az group delete -n village-rg`.

## Deploy

```bash
brew install azure-cli
az login
ADMIN_EMAIL=you@example.com deploy/azure/deploy.sh
```

Optional: `RESOURCE_GROUP` (village-rg), `LOCATION` (eastus), `APP_NAME` (village), `DEMO` (true).
Run it again to ship a new version: it rebuilds the image, tagged with the git commit.

The first run takes about 15 minutes. It prints the site's address; with the demo on, sign in as
`ADMIN_EMAIL` with `DEMO_PASSWORD` from `deploy/azure/.secrets.env` (git-ignored, readable only by you).

## How it fits together

- **The container** listens on 8080. Azure terminates HTTPS in front of it (`httpsOnly`), and
  `ASPNETCORE_FORWARDEDHEADERS_ENABLED` lets the app see the real scheme and client IP (rate limits).
- **Database:** migrations run at startup (`Database__MigrateOnStartup=true`). Only Azure services can reach
  the server (no public IP ranges are opened). The connection string lives only in Key Vault; the app reads
  it through a Key Vault reference with its managed identity, which also pulls the image (no registry
  passwords).
- **Pictures:** kept in a private blob container (`images`); the app reaches it with its managed identity
  (role "Storage Blob Data Contributor" on the account), and account keys and public access are turned off.
  Pictures are shown through read-only links that last 15 minutes, signed with a user delegation key.
  Soft delete and versioning are off, so a deleted picture is gone at once. The settings are
  `Images__Store=Azure` and `Images__BlobServiceUri`. A new role can take a few minutes to apply after the
  first deploy: until then picture uploads fail with "Pictures can't be saved right now".
- **Sign-ins survive restarts:** the keys that protect cookies and tokens are kept in the database
  (`data_protection_keys`). Parents and Specialists stay signed in for 21 days from sign-in.
- **Demo (`DEMO=true`, the default):** at startup the app adds the demo Admin (`ADMIN_EMAIL`), three
  made-up creators and 20 published fake videos (`Demo__*` settings; once only). Every video plays a public
  test stream (`Video__FakeSampleStreamUrl`). Set `DEMO=false` for a clean site.

## Not set up yet (the app works without them)

- **Real video uploads:** the image uses the fake video provider, so uploads don't reach a video service.
  For Bunny Stream set `Video__Provider=Bunny` and the `Video__Bunny__*` settings (keys as Key Vault
  references), see `.env.example`.
- **Email:** off unless you deploy with `EMAIL=true`, which adds Azure Communication Services Email (an
  Azure-managed sender domain, `DoNotReply@<id>.azurecomm.net`; billed per email) and sets
  `Email__Provider=Azure` with the connection string in Key Vault. Without it nothing is sent, and in
  Production the log says an email was skipped without writing the link. A custom sender domain needs DNS
  records and isn't set up.
- **Custom domain and TLS certificate, alerts (ntfy), monitoring (Application Insights), a staging slot,
  CI/CD from GitHub,** and private networking (VNet) for the database.
- PostgreSQL 17 on Azure (local development uses 18); the migrations use nothing 18-only.
