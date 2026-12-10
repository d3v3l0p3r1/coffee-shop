// One container app per deployable: CoffeeShop.Host (the API) and the static hosts of the two PWAs (POS/KDS and
// back office, T32); reusable for an extracted module (T44). Scale: the API keeps 1 replica during opening hours
// (KEDA cron) and 0 at night; the PWA hosts scale on HTTP only (tablets run the cached PWA). HTTP requests always
// wake an app; max 1 replica (SignalR without backplane, T40).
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
@description('Keep one replica warm in opening hours (cron rule). Off: scale on HTTP only.')
param warmDuringOpeningHours bool = true
@description('IANA time zone of the opening hours.')
param timeZone string = 'America/New_York'
@description('Cron (minute hour * * days) when the app must be up: 30 min before opening.')
param scaleUpCron string = '30 6 * * *'
@description('Cron when it may scale to zero: 30 min after closing.')
param scaleDownCron string = '30 21 * * *'
@description('Multiple: the deploy workflow starts a candidate revision with 0% traffic (the API). Single: a new image replaces the old one.')
@allowed([ 'Multiple', 'Single' ])
param revisionsMode string = 'Multiple'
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
      activeRevisionsMode: revisionsMode // the API: T12 deploys a new revision with 0% traffic first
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
        rules: concat(warmDuringOpeningHours ? [
          {
            name: 'opening-hours'
            custom: {
              type: 'cron'
              metadata: { timezone: timeZone, start: scaleUpCron, end: scaleDownCron, desiredReplicas: '1' }
            }
          }
        ] : [], [
          { name: 'http', http: { metadata: { concurrentRequests: '50' } } }
        ])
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
