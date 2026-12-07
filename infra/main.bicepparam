using './main.bicep'

param prefix = 'cafe'
// Secrets come from the pipeline or the command line, never from this file:
//   az deployment group create ... -p postgresAdminPassword=...
param postgresAdminPassword = readEnvironmentVariable('POSTGRES_ADMIN_PASSWORD', '')
