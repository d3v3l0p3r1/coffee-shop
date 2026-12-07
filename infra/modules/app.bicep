// One container app per deployable: today only CoffeeShop.Host (it also serves the PWAs). Reusable for an
// extracted module (T44) through the parameters. Scale: 1 replica during opening hours (KEDA cron), 0 at night,
// HTTP requests still wake it; max 1 replica (SignalR without backplane, T40).
param location string
param tags object
param name string
param environmentId string
param identityId string
param identityClientId string
param registryServer string
param image string
param env array
param cpu string = '0.5'
param memory string = '1Gi'
param targetPort int = 8080
param enableProbes bool = true
@description('IANA time zone of the opening hours.')
param timeZone string
@description('Cron (minute hour * * days) when the app must be up: 30 min before opening.')
param scaleUpCron string
@description('Cron when it may scale to zero: 30 min after closing.')
param scaleDownCron string
@description('Custom domain, e.g. app.example.com. Empty: none.')
param customDomain string = ''
@description('Second run, after the DNS records exist and the managed certificate was issued: bind it (SNI).')
param bindCertificate bool = false

var certificateName = 'cert-${replace(customDomain, '.', '-')}'
var probes = enableProbes ? [
  { type: 'Liveness', httpGet: { path: '/alive', port: targetPort }, initialDelaySeconds: 5, periodSeconds: 30 }
  { type: 'Readiness', httpGet: { path: '/health', port: targetPort }, initialDelaySeconds: 5, periodSeconds: 15, failureThreshold: 6 }
  { type: 'Startup', httpGet: { path: '/alive', port: targetPort }, periodSeconds: 5, failureThreshold: 24 }
] : []

resource app 'Microsoft.App/containerApps@2024-03-01' = {
  name: name
  location: location
  tags: tags
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${identityId}': {} } }
  properties: {
    environmentId: environmentId
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Multiple' // T12 deploys a new revision with 0% traffic first
      ingress: {
        external: true
        targetPort: targetPort
        transport: 'auto'
        allowInsecure: false
        traffic: [ { latestRevision: true, weight: 100 } ]
        customDomains: empty(customDomain) ? [] : [
          bindCertificate
            ? { name: customDomain, bindingType: 'SniEnabled', certificateId: resourceId('Microsoft.App/managedEnvironments/managedCertificates', last(split(environmentId, '/')), certificateName) }
            : { name: customDomain, bindingType: 'Disabled' }
        ]
      }
      registries: [ { server: registryServer, identity: identityId } ]
    }
    template: {
      containers: [
        {
          name: 'app'
          image: image
          resources: { cpu: json(cpu), memory: memory }
          env: concat([ { name: 'AZURE_CLIENT_ID', value: identityClientId } ], env)
          probes: probes
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 1
        rules: [
          {
            name: 'opening-hours'
            custom: {
              type: 'cron'
              metadata: { timezone: timeZone, start: scaleUpCron, end: scaleDownCron, desiredReplicas: '1' }
            }
          }
          { name: 'http', http: { metadata: { concurrentRequests: '50' } } }
        ]
      }
    }
  }
}

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' existing = {
  name: last(split(environmentId, '/'))
}

// Issued once the CNAME and asuid TXT records point at the app (see infra/README.md).
resource certificate 'Microsoft.App/managedEnvironments/managedCertificates@2024-03-01' = if (!empty(customDomain)) {
  parent: environment
  name: certificateName
  location: location
  tags: tags
  properties: { subjectName: customDomain, domainControlValidation: 'CNAME' }
  dependsOn: [ app ]
}

output fqdn string = app.properties.configuration.ingress.fqdn
output customDomainVerificationId string = app.properties.customDomainVerificationId
