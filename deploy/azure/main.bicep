// The Village on Azure: one container (the API serving the web app) on App Service for Linux, PostgreSQL
// Flexible Server, a container registry and a Key Vault for the secrets. See README.md in this folder.

@description('Short lowercase name used in resource names.')
@minLength(3)
@maxLength(12)
param appName string = 'village'

param location string = resourceGroup().location

@description('The Admin account email (Admin:Emails). With demo on, the demo Admin is created with it.')
param adminEmail string

@description('PostgreSQL admin password. Stored only in Key Vault (inside the connection string).')
@secure()
param dbPassword string

@description('Seed the demo creators and 20 fake videos, and play a public test stream for every video.')
param demo bool = true

@description('Password for the demo accounts (required when demo is on). Stored only in Key Vault.')
@secure()
param demoPassword string = ''

@description('Send real verification and reset emails with Azure Communication Services Email (billed per email). Off: links only go to the log, which in Production holds no links.')
param email bool = false

@description('Where Communication Services keeps email data at rest.')
param emailDataLocation string = 'United States'

@description('Container image tag in the registry (deploy.sh builds it).')
param imageTag string = 'latest'

@description('PostgreSQL major version.')
param postgresVersion string = '17'

param appServiceSku string = 'B1'

var suffix = uniqueString(resourceGroup().id)
var acrName = take('${replace(appName, '-', '')}${suffix}', 50)
var vaultName = take('kv-${appName}-${suffix}', 24)
var storageName = take('st${replace(appName, '-', '')}${suffix}', 24)
var image = '${acr.properties.loginServer}/village:${imageTag}'
var kvRef = 'https://${vaultName}${environment().suffixes.keyvaultDns}/secrets'
// Built-in roles.
var acrPullRole = '7f951dda-4ed3-4680-a7ca-43fe172d538d'
var kvSecretsUserRole = '4633458b-17de-408a-b874-0445c86b69e6'
// Read, write and delete blobs, and get the user delegation key that signs short-lived picture links.
var blobDataContributorRole = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'

resource acr 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: acrName
  location: location
  sku: { name: 'Basic' }
  properties: { adminUserEnabled: false }
}

resource pg 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' = {
  name: 'pg-${appName}-${suffix}'
  location: location
  sku: { name: 'Standard_B1ms', tier: 'Burstable' }
  properties: {
    version: postgresVersion
    administratorLogin: 'village'
    administratorLoginPassword: dbPassword
    storage: { storageSizeGB: 32 }
    backup: { backupRetentionDays: 7, geoRedundantBackup: 'Disabled' }
    highAvailability: { mode: 'Disabled' }
    network: { publicNetworkAccess: 'Enabled' }
  }
}

resource pgDb 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2024-08-01' = {
  parent: pg
  name: 'village'
  properties: { charset: 'UTF8', collation: 'en_US.utf8' }
}

// Only Azure services (the web app) can reach the database; no public IP ranges are opened.
resource pgAzure 'Microsoft.DBforPostgreSQL/flexibleServers/firewallRules@2024-08-01' = {
  parent: pg
  name: 'AllowAzureServices'
  properties: { startIpAddress: '0.0.0.0', endIpAddress: '0.0.0.0' }
}

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: vaultName
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 7
  }
}

resource dbSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = {
  parent: vault
  name: 'db-connection'
  properties: {
    value: 'Host=${pg.properties.fullyQualifiedDomainName};Port=5432;Database=village;Username=village;Password=${dbPassword};Ssl Mode=Require'
  }
}

resource demoSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = if (demo) {
  parent: vault
  name: 'demo-password'
  properties: { value: demoPassword }
}

// Email (Email:Provider=Azure): an Email Communication Service with an Azure-managed domain (sender
// DoNotReply@<id>.azurecomm.net, no DNS to set up) linked to a Communication Services resource. The
// connection string is kept only in Key Vault. Tracking is off: no pixels or rewritten links.
resource emailService 'Microsoft.Communication/emailServices@2023-04-01' = if (email) {
  name: 'ecs-${appName}-${suffix}'
  location: 'global'
  properties: { dataLocation: emailDataLocation }
}

resource emailDomain 'Microsoft.Communication/emailServices/domains@2023-04-01' = if (email) {
  parent: emailService
  name: 'AzureManagedDomain'
  location: 'global'
  properties: {
    domainManagement: 'AzureManaged'
    userEngagementTracking: 'Disabled'
  }
}

resource communication 'Microsoft.Communication/communicationServices@2023-04-01' = if (email) {
  name: 'acs-${appName}-${suffix}'
  location: 'global'
  properties: {
    dataLocation: emailDataLocation
    linkedDomains: [ emailDomain.id ]
  }
}

resource emailSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = if (email) {
  parent: vault
  name: 'email-connection'
  properties: { value: email ? communication.listKeys().primaryConnectionString : '' }
}

// Pictures in posts and comments (SPEC.md "Pictures in posts and comments"): a private container,
// reached only with the app's managed identity (no account keys, no public access). The app hands out
// read-only links signed with a user delegation key that last 15 minutes. Deleted pictures are gone at
// once: no soft delete or versions, so a parent's deleted photo of their child isn't kept.
resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: storageName
  location: location
  kind: 'StorageV2'
  sku: { name: 'Standard_LRS' }
  properties: {
    accessTier: 'Hot'
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    defaultToOAuthAuthentication: true
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    allowCrossTenantReplication: false
  }
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storage
  name: 'default'
  properties: {
    deleteRetentionPolicy: { enabled: false }
    containerDeleteRetentionPolicy: { enabled: false }
    isVersioningEnabled: false
  }
}

resource imagesContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: 'images'
  properties: { publicAccess: 'None' }
}

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: 'plan-${appName}-${suffix}'
  location: location
  kind: 'linux'
  sku: { name: appServiceSku }
  properties: { reserved: true }
}

var baseSettings = [
  { name: 'WEBSITES_PORT', value: '8080' }
  { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
  { name: 'ASPNETCORE_FORWARDEDHEADERS_ENABLED', value: 'true' }
  { name: 'Database__MigrateOnStartup', value: 'true' }
  { name: 'ConnectionStrings__Default', value: '@Microsoft.KeyVault(SecretUri=${kvRef}/db-connection)' }
  { name: 'Admin__Emails__0', value: adminEmail }
  { name: 'App__WebBaseUrl', value: 'https://${appName}-${suffix}.azurewebsites.net' }
  { name: 'Video__Provider', value: 'Fake' }
  { name: 'Images__Store', value: 'Azure' }
  { name: 'Images__BlobServiceUri', value: storage.properties.primaryEndpoints.blob }
  { name: 'Images__Container', value: imagesContainer.name }
]
var demoSettings = demo ? [
  { name: 'Demo__Enabled', value: 'true' }
  { name: 'Demo__SeedOnStartup', value: 'true' }
  { name: 'Demo__AdminEmail', value: adminEmail }
  { name: 'Demo__Password', value: '@Microsoft.KeyVault(SecretUri=${kvRef}/demo-password)' }
  { name: 'Video__FakeSampleStreamUrl', value: 'https://test-streams.mux.dev/x36xhzz/x36xhzz.m3u8' }
] : []

var emailSettings = email ? [
  { name: 'Email__Provider', value: 'Azure' }
  { name: 'Email__FromAddress', value: 'DoNotReply@${emailDomain.properties.mailFromSenderDomain}' }
  { name: 'Email__ConnectionString', value: '@Microsoft.KeyVault(SecretUri=${kvRef}/email-connection)' }
] : []

resource web 'Microsoft.Web/sites@2023-12-01' = {
  name: '${appName}-${suffix}'
  location: location
  kind: 'app,linux,container'
  identity: { type: 'SystemAssigned' }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOCKER|${image}'
      acrUseManagedIdentityCreds: true
      alwaysOn: true
      healthCheckPath: '/health'
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      http20Enabled: true
      appSettings: concat(baseSettings, demoSettings, emailSettings)
    }
  }
}

resource webPullsImages 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: acr
  name: guid(acr.id, web.id, acrPullRole)
  properties: {
    principalId: web.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', acrPullRole)
  }
}

resource webReadsSecrets 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: vault
  name: guid(vault.id, web.id, kvSecretsUserRole)
  properties: {
    principalId: web.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', kvSecretsUserRole)
  }
}

resource webUsesPictures 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: storage
  name: guid(storage.id, web.id, blobDataContributorRole)
  properties: {
    principalId: web.identity.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataContributorRole)
  }
}

output registryName string = acr.name
output storageAccountName string = storage.name
output webAppName string = web.name
output emailSender string = email ? 'DoNotReply@${emailDomain.properties.mailFromSenderDomain}' : ''

output url string = 'https://${web.properties.defaultHostName}'
