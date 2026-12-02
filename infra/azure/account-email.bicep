targetScope = 'resourceGroup'

@description('Name of the existing App Service whose managed identity sends account emails.')
param webAppName string

@description('Data residency geography supported by Azure Communication Services.')
param dataLocation string = 'United States'

var suffix = uniqueString(subscription().subscriptionId, resourceGroup().id)
var senderRoleName = 'Starfleet account mail sender ${suffix}'

resource app 'Microsoft.Web/sites@2025-03-01' existing = {
  name: webAppName
}

resource emailService 'Microsoft.Communication/emailServices@2025-09-01' = {
  name: 'starfleet-email-${suffix}'
  location: 'global'
  properties: { dataLocation: dataLocation }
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
    linkedDomains: [domain.id]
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
output senderAddress string = 'DoNotReply@${domain.properties.fromSenderDomain}'
