// Azure Communication Services with an Azure-managed email domain, for receipt emails (T26).
param tags object
param dataLocation string = 'United States'
param hostPrincipalId string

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

// The host sends receipt emails with its managed identity (no connection string).
var emailSender = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '09976791-48a7-449e-bb21-39d1a415f350') // Communication and Email Service Owner

resource sender 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: acs
  name: guid(acs.id, hostPrincipalId, emailSender)
  properties: { roleDefinitionId: emailSender, principalId: hostPrincipalId, principalType: 'ServicePrincipal' }
}

output endpoint string = 'https://${acs.properties.hostName}'
output senderDomain string = domain.properties.mailFromSenderDomain
output senderAddress string = 'DoNotReply@${domain.properties.mailFromSenderDomain}'
