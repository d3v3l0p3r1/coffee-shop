using './main.bicep'

param prefix = 'cafe'
// Secrets come from the pipeline or the command line, never from this file:
//   az deployment group create ... -p sqlAdminPassword=... postgresAdminPassword=...
param sqlAdminPassword = readEnvironmentVariable('SQL_ADMIN_PASSWORD', '')
param postgresAdminPassword = readEnvironmentVariable('POSTGRES_ADMIN_PASSWORD', '')
