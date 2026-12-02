targetScope = 'resourceGroup'

@description('Registered domain used by the website and shown in the From address.')
param senderDomainName string

@description('Data residency geography supported by Azure Communication Services.')
param dataLocation string = 'United States'

var suffix = uniqueString(subscription().subscriptionId, resourceGroup().id)

resource emailService 'Microsoft.Communication/emailServices@2025-09-01' = {
  name: 'starfleet-email-${suffix}'
  location: 'global'
  properties: { dataLocation: dataLocation }
}

resource senderDomain 'Microsoft.Communication/emailServices/domains@2025-09-01' = {
  parent: emailService
  name: senderDomainName
  location: 'global'
  properties: { domainManagement: 'CustomerManaged', userEngagementTracking: 'Disabled' }
}

output emailServiceName string = emailService.name
output verificationRecords object = senderDomain.properties.verificationRecords!
