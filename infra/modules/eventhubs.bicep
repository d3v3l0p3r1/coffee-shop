// Event Hubs Standard (Kafka endpoint): 1 TU, no auto-inflate, Entra auth only. One event hub per topic of
// topics.json with its partitions, retention and consumer groups (plan §7.2, T07).
param location string
param tags object
param name string
param senderReceiverPrincipalIds array

var catalog = loadJsonContent('../topics.json')

resource namespace 'Microsoft.EventHub/namespaces@2024-01-01' = {
  name: name
  location: location
  tags: tags
  sku: { name: 'Standard', tier: 'Standard', capacity: 1 }
  properties: {
    isAutoInflateEnabled: false
    kafkaEnabled: true
    disableLocalAuth: true
    minimumTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
  }
}

resource hubs 'Microsoft.EventHub/namespaces/eventhubs@2024-01-01' = [for topic in catalog.topics: {
  parent: namespace
  name: topic.name
  properties: {
    partitionCount: topic.partitions
    retentionDescription: topic.compacted
      ? { cleanupPolicy: 'Compact', tombstoneRetentionTimeInHours: 24 }
      : { cleanupPolicy: 'Delete', retentionTimeInHours: catalog.retentionDays * 24 }
  }
}]

var groups = flatten(map(catalog.topics, t => map(t.consumerGroups, g => { topic: t.name, group: g })))

resource consumerGroups 'Microsoft.EventHub/namespaces/eventhubs/consumergroups@2024-01-01' = [for cg in groups: {
  name: '${name}/${cg.topic}/${cg.group}'
  properties: {}
  dependsOn: [ hubs ]
}]

var sender = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '2b629674-e913-4c01-ae53-ef4638d8f975')
var receiver = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'a638d3c7-ab3a-418d-83e6-5f17a39d4fde')

resource sendRoles 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for principalId in senderReceiverPrincipalIds: {
  scope: namespace
  name: guid(namespace.id, principalId, sender)
  properties: { roleDefinitionId: sender, principalId: principalId, principalType: 'ServicePrincipal' }
}]

resource receiveRoles 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for principalId in senderReceiverPrincipalIds: {
  scope: namespace
  name: guid(namespace.id, principalId, receiver)
  properties: { roleDefinitionId: receiver, principalId: principalId, principalType: 'ServicePrincipal' }
}]

output bootstrapServers string = '${name}.servicebus.windows.net:9093'
output id string = namespace.id
