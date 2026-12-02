targetScope = 'resourceGroup'

@description('Name of the existing App Service whose managed identity sends account emails.')
param webAppName string

@description('Verified custom domain created with account-email-domain.bicep.')
param senderDomainName string

@description('Data residency geography supported by Azure Communication Services.')
param dataLocation string = 'United States'

var suffix = uniqueString(subscription().subscriptionId, resourceGroup().id)
var senderRoleName = 'Starfleet account mail sender ${suffix}'

resource app 'Microsoft.Web/sites@2025-03-01' existing = {
  name: webAppName
}

resource emailService 'Microsoft.Communication/emailServices@2025-09-01' existing = {
  name: 'starfleet-email-${suffix}'
}

resource senderDomain 'Microsoft.Communication/emailServices/domains@2025-09-01' existing = {
  parent: emailService
  name: senderDomainName
}

resource sender 'Microsoft.Communication/emailServices/domains/senderUsernames@2025-09-01' = {
  parent: senderDomain
  name: 'donotreply'
  properties: { username: 'DoNotReply', displayName: 'Starfleet Library' }
}

resource domain 'Microsoft.Communication/emailServices/domains@2025-09-01' = {
  parent: emailService
  name: 'AzureManagedDomain'
  location: 'global'
  properties: { domainManagement: 'AzureManaged', userEngagementTracking: 'Disabled' }
}

resource mail 'Microsoft.Communication/communicationServices@2025-09-01' = {
  name: 'starfleet-mail-${suffix}'
  location: 'global'
  properties: {
    dataLocation: dataLocation
    disableLocalAuth: true
    linkedDomains: [domain.id, senderDomain.id]
  }
}

// These two control-plane actions are the minimum supported by the ACS Email SDK for Entra authentication.
resource senderRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' = {
  name: guid(resourceGroup().id, 'starfleet-account-mail-role')
  properties: {
    roleName: senderRoleName
    description: 'Send verification and password recovery email using the dedicated Starfleet communication resource.'
    type: 'CustomRole'
    permissions: [{
      actions: [
        'Microsoft.Communication/CommunicationServices/Read'
        'Microsoft.Communication/CommunicationServices/Write'
      ]
      notActions: []
      dataActions: []
      notDataActions: []
    }]
    assignableScopes: [resourceGroup().id]
  }
}

resource senderPermission 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: mail
  name: guid(mail.id, app.id, senderRole.id)
  properties: {
    roleDefinitionId: senderRole.id
    principalId: app.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

output endpoint string = 'https://${mail.properties.hostName}'
output senderAddress string = '${sender.properties.username}@${senderDomain.name}'
