// The "Coffee shop operations" Azure Workbook (plan §11, task T31): orders, payments, barista SLA, Kafka lag and DLQ,
// outbox, errors per module, availability and Postgres. The layout is workbook.json (export of the workbook's
// Advanced Editor); its __*_ID__ placeholders are filled with this environment's resource ids.
param location string
param tags object
param workspaceId string
param postgresServerId string
param eventHubsNamespaceId string

var layout = replace(replace(replace(loadTextContent('workbook.json'),
  '__WORKSPACE_ID__', workspaceId),
  '__POSTGRES_ID__', postgresServerId),
  '__EVENTHUBS_ID__', eventHubsNamespaceId)

resource workbook 'Microsoft.Insights/workbooks@2023-06-01' = {
  name: guid(resourceGroup().id, 'coffeeshop-operations-workbook')
  location: location
  tags: tags
  kind: 'shared'
  properties: {
    displayName: 'Coffee shop operations'
    category: 'workbook'
    sourceId: workspaceId
    serializedData: layout
  }
}

output id string = workbook.id
