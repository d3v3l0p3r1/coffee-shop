// Log Analytics (30 days, 0.15 GB/day cap) + workspace-based Application Insights (plan §9.1) and the on-call
// action group (T31): e-mail, plus SMS and a Teams channel when their parameters are set.
param location string
param tags object
param alertEmail string
@description('On-call mobile number for SMS (US, digits only, e.g. 2125550123). Empty: no SMS.')
param oncallPhone string = ''
@secure()
@description('Teams channel webhook (a Teams Workflows "When a Teams webhook request is received" URL). Empty: no Teams.')
param teamsWebhookUrl string = ''

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-coffeeshop'
  location: location
  tags: tags
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    workspaceCapping: { dailyQuotaGb: json('0.15') }
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-coffeeshop'
  location: location
  tags: tags
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logs.id
    IngestionMode: 'LogAnalytics'
  }
}

resource ownerGroup 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: 'ag-coffeeshop-owner'
  location: 'global'
  tags: tags
  properties: {
    groupShortName: 'cs-owner'
    enabled: true
    emailReceivers: [ { name: 'owner', emailAddress: alertEmail, useCommonAlertSchema: true } ]
    smsReceivers: empty(oncallPhone) ? [] : [ { name: 'oncall-sms', countryCode: '1', phoneNumber: oncallPhone } ]
    webhookReceivers: empty(teamsWebhookUrl) ? [] : [ { name: 'teams', serviceUri: teamsWebhookUrl, useCommonAlertSchema: true } ]
  }
}

// 80% of the daily cap (0.12 GB) ingested in the last 24 h.
resource capAlert 'Microsoft.Insights/scheduledQueryRules@2023-03-15-preview' = {
  name: 'alert-coffeeshop-log-cap-80'
  location: location
  tags: tags
  properties: {
    displayName: 'Log Analytics ingestion above 80% of the daily cap'
    severity: 2
    enabled: true
    scopes: [ logs.id ]
    evaluationFrequency: 'PT1H'
    windowSize: 'P1D'
    criteria: {
      allOf: [
        {
          query: 'Usage | where IsBillable == true | summarize GB = sum(Quantity) / 1000'
          timeAggregation: 'Maximum'
          metricMeasureColumn: 'GB'
          operator: 'GreaterThan'
          threshold: json('0.12')
          failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 }
        }
      ]
    }
    actions: { actionGroups: [ ownerGroup.id ] }
  }
}

output workspaceId string = logs.id
output appInsightsId string = appInsights.id
output workspaceCustomerId string = logs.properties.customerId
output appInsightsConnectionString string = appInsights.properties.ConnectionString
output actionGroupId string = ownerGroup.id
