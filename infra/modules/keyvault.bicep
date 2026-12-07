// Key Vault, Standard, RBAC mode, purge protection. The host reads secrets and uses keys (PSP keys, token signing).
param location string
param tags object
param name string
param hostPrincipalId string

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: name
  location: location
  tags: tags
  properties: {
    tenantId: tenant().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enablePurgeProtection: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 90
    publicNetworkAccess: 'Enabled'
  }
}

var secretsUser = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
var cryptoUser = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '12338af0-0e69-4776-bea7-57ae8d297424')

resource secrets 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: vault
  name: guid(vault.id, hostPrincipalId, secretsUser)
  properties: { roleDefinitionId: secretsUser, principalId: hostPrincipalId, principalType: 'ServicePrincipal' }
}

resource crypto 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: vault
  name: guid(vault.id, hostPrincipalId, cryptoUser)
  properties: { roleDefinitionId: cryptoUser, principalId: hostPrincipalId, principalType: 'ServicePrincipal' }
}

output uri string = vault.properties.vaultUri
