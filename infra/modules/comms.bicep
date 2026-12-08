// Azure Communication Services with an Azure-managed email domain, for receipt emails (T26).
param tags object
param dataLocation string = 'United States'

resource email 'Microsoft.Communication/emailServices@2023-04-01' = {
  name: 'ecs-coffeeshop'
  location: 'global'
  tags: tags
  properties: { dataLocation: dataLocation }
}

resource domain 'Microsoft.Communication/emailServices/domains@2023-04-01' = {
  parent: email
  name: 'AzureManagedDomain'
  location: 'global'
  tags: tags
  properties: { domainManagement: 'AzureManaged', userEngagementTracking: 'Disabled' }
}

resource acs 'Microsoft.Communication/communicationServices@2023-04-01' = {
  name: 'acs-coffeeshop'
  location: 'global'
  tags: tags
  properties: {
    dataLocation: dataLocation
    linkedDomains: [ domain.id ]
  }
}

output endpoint string = 'https://${acs.properties.hostName}'
output senderDomain string = domain.properties.mailFromSenderDomain
