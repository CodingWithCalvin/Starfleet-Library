targetScope = 'resourceGroup'

param location string = resourceGroup().location
param sqlAdministratorObjectId string
param sqlAdministratorDisplayName string
param dnsZoneName string = ''
@allowed(['B1', 'B2'])
param appServiceSku string = 'B1'
var suffix = uniqueString(subscription().subscriptionId, resourceGroup().id)
var appName = 'starfleet-library-${suffix}'

resource dns 'Microsoft.Network/dnsZones@2018-05-01' = if (!empty(dnsZoneName)) {
  name: dnsZoneName
  location: 'global'
}

resource plan 'Microsoft.Web/serverfarms@2025-03-01' = {
  name: 'starfleet-library-plan'
  location: location
  kind: 'linux'
  sku: { name: appServiceSku, capacity: 1 }
  properties: { reserved: true }
}
resource storage 'Microsoft.Storage/storageAccounts@2025-01-01' = {
  name: 'starlib${suffix}'
  location: location
  sku: { name: 'Standard_LRS' }
  kind: 'StorageV2'
  properties: { allowBlobPublicAccess: false, allowSharedKeyAccess: false, minimumTlsVersion: 'TLS1_2', supportsHttpsTrafficOnly: true }
}
resource blobs 'Microsoft.Storage/storageAccounts/blobServices@2025-01-01' = {
  parent: storage
  name: 'default'
  properties: { deleteRetentionPolicy: { enabled: true, days: 14 } }
}
resource containers 'Microsoft.Storage/storageAccounts/blobServices/containers@2025-01-01' = [for name in ['covers', 'protection', 'imports']: {
  parent: blobs
  name: name
  properties: { publicAccess: 'None' }
}]
resource vault 'Microsoft.KeyVault/vaults@2024-11-01' = {
  name: 'starlib-${suffix}'
  location: location
  properties: {
    tenantId: tenant().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 14
    enablePurgeProtection: true
  }
}
resource cookieKey 'Microsoft.KeyVault/vaults/keys@2024-11-01' = {
  parent: vault
  name: 'session-protection'
  properties: { kty: 'RSA', keySize: 2048, keyOps: ['wrapKey', 'unwrapKey'] }
}
resource sql 'Microsoft.Sql/servers@2025-01-01' = {
  name: appName
  location: location
  properties: {
    version: '12.0'
    minimalTlsVersion: '1.2'
    administrators: {
      administratorType: 'ActiveDirectory'
      principalType: 'User'
      login: sqlAdministratorDisplayName
      sid: sqlAdministratorObjectId
      tenantId: tenant().tenantId
      azureADOnlyAuthentication: true
    }
  }
}
resource database 'Microsoft.Sql/servers/databases@2025-01-01' = {
  parent: sql
  name: 'StarfleetLibrary'
  location: location
  sku: { name: 'Basic', tier: 'Basic', capacity: 5 }
  properties: { maxSizeBytes: 2147483648, requestedBackupStorageRedundancy: 'Local' }
}
resource azureSqlAccess 'Microsoft.Sql/servers/firewallRules@2025-01-01' = {
  parent: sql
  name: 'AzureServices'
  properties: { startIpAddress: '0.0.0.0', endIpAddress: '0.0.0.0' }
}
resource app 'Microsoft.Web/sites@2025-03-01' = {
  name: appName
  location: location
  kind: 'app,linux'
  identity: { type: 'SystemAssigned' }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      alwaysOn: true
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      healthCheckPath: '/health'
      appSettings: [
        { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
        { name: 'ASPNETCORE_FORWARDEDHEADERS_ENABLED', value: 'true' }
        { name: 'SCM_DO_BUILD_DURING_DEPLOYMENT', value: 'false' }
        { name: 'WEBSITE_RUN_FROM_PACKAGE', value: '1' }
        { name: 'ConnectionStrings__Library', value: 'Server=tcp:${sql.properties.fullyQualifiedDomainName},1433;Database=${database.name};Authentication=Active Directory Managed Identity;Encrypt=True;TrustServerCertificate=False;' }
        { name: 'DataProtection__BlobUri', value: '${storage.properties.primaryEndpoints.blob}protection/keys.xml' }
        { name: 'DataProtection__KeyUri', value: '${vault.properties.vaultUri}keys/${cookieKey.name}' }
        { name: 'Covers__ServiceUri', value: storage.properties.primaryEndpoints.blob }
      ]
    }
  }
}
resource blobPermission 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: storage
  name: guid(storage.id, app.id, 'blob-contributor')
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'ba92f5b4-2d11-453d-a403-e96b0029c9fe')
    principalId: app.identity.principalId
    principalType: 'ServicePrincipal'
  }
}
resource cryptoPermission 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: vault
  name: guid(vault.id, app.id, 'crypto-user')
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '12338af0-0e69-4776-bea7-57ae8d297424')
    principalId: app.identity.principalId
    principalType: 'ServicePrincipal'
  }
}
resource secretPermission 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: vault
  name: guid(vault.id, app.id, 'secrets-user')
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
    principalId: app.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

output appName string = app.name
output serviceUrl string = 'https://${app.properties.defaultHostName}'
output managedIdentityObjectId string = app.identity.principalId
output sqlServer string = sql.properties.fullyQualifiedDomainName
output sqlDatabase string = database.name
output keyVaultName string = vault.name
output storageAccountName string = storage.name
output nameServers array = !empty(dnsZoneName) ? dns!.properties.nameServers : []
