// Manual Container Apps job running the host image with a command: `migrate` (T12 starts it before shifting
// traffic) and `bootstrap-db` (once per environment, as the Postgres Entra admin identity).
param location string
param tags object
param name string
param environmentId string
param identityId string
param identityClientId string
@description('Identity that pulls the image (AcrPull).')
param registryIdentityId string
param registryServer string
param image string
param args array
param env array

resource job 'Microsoft.App/jobs@2024-03-01' = {
  name: name
  location: location
  tags: tags
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: union({ '${identityId}': {} }, { '${registryIdentityId}': {} })
  }
  properties: {
    environmentId: environmentId
    workloadProfileName: 'Consumption'
    configuration: {
      triggerType: 'Manual'
      replicaTimeout: 900
      replicaRetryLimit: 0
      manualTriggerConfig: { parallelism: 1, replicaCompletionCount: 1 }
      registries: [ { server: registryServer, identity: registryIdentityId } ]
    }
    template: {
      containers: [
        {
          name: 'main'
          image: image
          args: args
          resources: { cpu: json('0.5'), memory: '1Gi' }
          env: concat([ { name: 'AZURE_CLIENT_ID', value: identityClientId } ], env)
        }
      ]
    }
  }
}

output name string = job.name
