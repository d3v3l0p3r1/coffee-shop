// Alert rules, the /health availability test and the opening-hours alert processing rule (plan §11, task T31).
// Log alerts read the workspace tables of Application Insights (AppMetrics, AppRequests): the custom metrics of the
// host's meters arrive there as rows (Name, Sum, ItemCount, Properties). Each rule names its runbook in docs/runbooks.
param location string
param tags object
param workspaceId string
param appInsightsId string
param actionGroupId string
param postgresServerId string
param eventHubsNamespaceId string
@description('Host name of the host container app (or its custom domain); the availability test calls https://<host>/health.')
param hostName string
@description('Windows time zone of the shop, for the processing rule.')
param quietTimeZone string = 'Eastern Standard Time'
@description('Start of the night when the host is scaled to zero (the KEDA cron scale-down), hh:mm:ss.')
param quietFrom string = '21:30:00'
@description('End of the night (the KEDA cron scale-up), hh:mm:ss.')
param quietTo string = '06:30:00'
@description('Seconds between availability checks from each location (300, 600 or 900).')
@allowed([ 300, 600, 900 ])
param availabilityFrequency int = 600

var runbooks = 'docs/runbooks'
var actions = { actionGroups: [ actionGroupId ] }

// The value of a gauge in one AppMetrics row (a gauge exports one value per minute; ItemCount guards older rows).
var gaugeValue = 'Sum / todouble(max_of(ItemCount, 1))'

// Log alert rules. frequency/window in ISO 8601; threshold on the query's single row, column `value`.
var logAlerts = [
  {
    name: 'alert-coffeeshop-payment-failures'
    displayName: 'Card payment failures above 5% in 10 minutes'
    description: 'payments.failed / (succeeded + failed) > 5% over 10 min with at least 5 attempts. Runbook: ${runbooks}/psp-down.md'
    severity: 1
    frequency: 'PT5M'
    window: 'PT10M'
    threshold: 5
    query: 'AppMetrics | where Name in ("payments.succeeded", "payments.failed") | summarize Succeeded = sumif(Sum, Name == "payments.succeeded"), Failed = sumif(Sum, Name == "payments.failed") | where Succeeded + Failed >= 5 | project value = 100.0 * Failed / (Succeeded + Failed)'
    quiet: true
  }
  {
    name: 'alert-coffeeshop-consumer-lag'
    displayName: 'A module is more than 1 minute behind on Kafka'
    description: 'messaging.consumer.lag_seconds > 60 for a consumer group. Runbook: ${runbooks}/kafka-consumer-stuck.md'
    severity: 2
    frequency: 'PT5M'
    window: 'PT5M'
    threshold: 60
    query: 'AppMetrics | where Name == "messaging.consumer.lag_seconds" | summarize value = max(${gaugeValue})'
    quiet: true
  }
  {
    name: 'alert-coffeeshop-outbox-stuck'
    displayName: 'An outbox has an event unsent for more than 60 seconds'
    description: 'outbox.oldest_age_seconds > 60 for a module. Runbook: ${runbooks}/kafka-consumer-stuck.md (section Outbox stuck)'
    severity: 2
    frequency: 'PT5M'
    window: 'PT5M'
    threshold: 60
    query: 'AppMetrics | where Name == "outbox.oldest_age_seconds" | summarize value = max(${gaugeValue})'
    quiet: true
  }
  {
    name: 'alert-coffeeshop-host-5xx'
    displayName: 'Host 5xx above 2% in 5 minutes'
    description: 'Server errors / requests > 2% over 5 min with at least 20 requests. Runbooks: ${runbooks}/rollback.md, ${runbooks}/kafka-consumer-stuck.md'
    severity: 2
    frequency: 'PT5M'
    window: 'PT5M'
    threshold: 2
    query: 'AppRequests | summarize Requests = count(), Errors = countif(toint(ResultCode) >= 500) | where Requests >= 20 | project value = 100.0 * Errors / Requests'
    quiet: true
  }
  {
    name: 'alert-coffeeshop-auth-spike'
    displayName: 'Many refused requests (401, 403, 429) in 5 minutes'
    description: 'More than 30 requests refused for sign-in, role or rate limit in 5 min: a broken client or someone probing (T32, instead of a WAF). Runbook: ${runbooks}/security-incident-and-breach-notification.md'
    severity: 3
    frequency: 'PT5M'
    window: 'PT5M'
    threshold: 30
    query: 'AppRequests | where ResultCode in ("401", "403", "429") | summarize value = count()'
    quiet: true
  }
  {
    name: 'alert-coffeeshop-psp-refund-or-reconciliation'
    displayName: 'A card refund failed or a day closed with PSP differences'
    description: 'payments.refunds_failed or payments.reconciliation_mismatches > 0 (T25, T27). Runbook: ${runbooks}/psp-down.md (section Refund failed or totals differ)'
    severity: 3
    frequency: 'PT15M'
    window: 'PT15M'
    threshold: 0
    query: 'AppMetrics | where Name in ("payments.refunds_failed", "payments.reconciliation_mismatches") | summarize value = sum(Sum)'
    quiet: false
  }
]

resource logRules 'Microsoft.Insights/scheduledQueryRules@2023-03-15-preview' = [for rule in logAlerts: {
  name: rule.name
  location: location
  tags: tags
  properties: {
    displayName: rule.displayName
    description: rule.description
    severity: rule.severity
    enabled: true
    scopes: [ workspaceId ]
    evaluationFrequency: rule.frequency
    windowSize: rule.window
    // AppMetrics and AppRequests exist only after the host sent its first telemetry.
    skipQueryValidation: true
    autoMitigate: true
    criteria: {
      allOf: [
        {
          query: rule.query
          timeAggregation: 'Maximum'
          metricMeasureColumn: 'value'
          operator: 'GreaterThan'
          threshold: rule.threshold
          failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 }
        }
      ]
    }
    actions: actions
  }
}]

// Any message produced to the dead-letter topic (event hub platform.dlq.v1).
resource dlqAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alert-coffeeshop-dlq'
  location: 'global'
  tags: tags
  properties: {
    description: 'A message reached platform.dlq.v1. Runbook: ${runbooks}/dlq-replay.md'
    severity: 2
    enabled: true
    scopes: [ eventHubsNamespaceId ]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT5M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          criterionType: 'StaticThresholdCriterion'
          name: 'dlq-incoming'
          metricNamespace: 'Microsoft.EventHub/namespaces'
          metricName: 'IncomingMessages'
          dimensions: [ { name: 'EntityName', operator: 'Include', values: [ 'platform.dlq.v1' ] } ]
          operator: 'GreaterThan'
          threshold: 0
          timeAggregation: 'Total'
        }
      ]
    }
    actions: [ { actionGroupId: actionGroupId } ]
  }
}

// Metric alert windows are 1, 5, 15, 30 min...: 15 min is the shortest that covers the plan's 10 min.
resource postgresCpuAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alert-coffeeshop-postgres-cpu'
  location: 'global'
  tags: tags
  properties: {
    description: 'Postgres CPU above 80% (average over 15 min). Runbook: ${runbooks}/postgres-pitr-restore.md (section Slow or overloaded database)'
    severity: 3
    enabled: true
    scopes: [ postgresServerId ]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          criterionType: 'StaticThresholdCriterion'
          name: 'cpu'
          metricNamespace: 'Microsoft.DBforPostgreSQL/flexibleServers'
          metricName: 'cpu_percent'
          operator: 'GreaterThan'
          threshold: 80
          timeAggregation: 'Average'
        }
      ]
    }
    actions: [ { actionGroupId: actionGroupId } ]
  }
}

// Standard availability test of /health (readiness: database, Kafka, replicas) from two US locations, with retries.
resource healthTest 'Microsoft.Insights/webtests@2022-06-15' = {
  name: 'webtest-coffeeshop-health'
  location: location
  tags: union(tags, { 'hidden-link:${appInsightsId}': 'Resource' })
  kind: 'standard'
  properties: {
    SyntheticMonitorId: 'webtest-coffeeshop-health'
    Name: 'Host /health'
    Description: 'GET https://${hostName}/health expects 200. Runbook: ${runbooks}/rollback.md'
    Enabled: true
    Kind: 'standard'
    Frequency: availabilityFrequency
    Timeout: 30
    RetryEnabled: true
    Locations: [
      { Id: 'us-va-ash-azr' }   // East US
      { Id: 'us-il-ch1-azr' }   // North Central US
    ]
    Request: {
      RequestUrl: 'https://${hostName}/health'
      HttpVerb: 'GET'
      ParseDependentRequests: false
    }
    ValidationRules: {
      ExpectedHttpStatusCode: 200
      SSLCheck: true
      SSLCertRemainingLifetimeCheck: 7
    }
  }
}

resource availabilityAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alert-coffeeshop-availability'
  location: 'global'
  tags: union(tags, { 'hidden-link:${appInsightsId}': 'Resource', 'hidden-link:${healthTest.id}': 'Resource' })
  properties: {
    description: '/health failed from both locations (each test retries twice before it fails). Runbook: ${runbooks}/rollback.md'
    severity: 1
    enabled: true
    scopes: [ healthTest.id, appInsightsId ]
    evaluationFrequency: 'PT1M'
    windowSize: 'PT5M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.WebtestLocationAvailabilityCriteria'
      webTestId: healthTest.id
      componentId: appInsightsId
      failedLocationCount: 2
    }
    actions: [ { actionGroupId: actionGroupId } ]
  }
}

// At night the host is scaled to zero: its availability, lag, outbox, 5xx, refused-request and payment alerts would only be noise.
// DLQ, Postgres, PSP refund/reconciliation, budget and log-cap alerts still notify.
var quietRules = concat([ availabilityAlert.name ], map(filter(logAlerts, r => r.quiet), r => r.name))

resource quietHours 'Microsoft.AlertsManagement/actionRules@2021-08-08' = {
  name: 'apr-coffeeshop-closed-hours'
  location: 'global'
  tags: tags
  properties: {
    description: 'Outside opening hours (host scaled to zero) these alerts fire without notifying anyone.'
    enabled: true
    scopes: [ resourceGroup().id ]
    conditions: [ { field: 'AlertRuleName', operator: 'Equals', values: quietRules } ]
    schedule: {
      timeZone: quietTimeZone
      recurrences: [
        { recurrenceType: 'Daily', startTime: quietFrom, endTime: '23:59:59' }
        { recurrenceType: 'Daily', startTime: '00:00:00', endTime: quietTo }
      ]
    }
    actions: [ { actionType: 'RemoveAllActionGroups' } ]
  }
}

output availabilityTestId string = healthTest.id
output quietAlertRules array = quietRules
