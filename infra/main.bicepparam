using './main.bicep'

// No secrets here or anywhere in infra/: every service authenticates with Entra ID.
param ownerEmail = readEnvironmentVariable('COFFEESHOP_OWNER_EMAIL', 'owner@example.com')
param postgresAdminObjectId = readEnvironmentVariable('COFFEESHOP_PG_ADMIN_OBJECT_ID', '00000000-0000-0000-0000-000000000000')
param postgresAdminPrincipalName = readEnvironmentVariable('COFFEESHOP_PG_ADMIN_NAME', 'owner@example.com')
param postgresAdminPrincipalType = 'User'
// After a point-in-time restore (runbook postgres-pitr-restore): the restored server's name. Empty: the original.
param postgresServerName = readEnvironmentVariable('COFFEESHOP_PG_SERVER_NAME', '')

// First provision: a public placeholder (no /alive, /health). T12 deploys the real image by digest.
param hostImage = readEnvironmentVariable('COFFEESHOP_HOST_IMAGE', 'mcr.microsoft.com/dotnet/samples:aspnetapp')
param enableProbes = bool(readEnvironmentVariable('COFFEESHOP_ENABLE_PROBES', 'false'))
param posImage = readEnvironmentVariable('COFFEESHOP_POS_IMAGE', 'mcr.microsoft.com/dotnet/samples:aspnetapp')
param adminImage = readEnvironmentVariable('COFFEESHOP_ADMIN_IMAGE', 'mcr.microsoft.com/dotnet/samples:aspnetapp')

// Opening hours (T17 will make them per store): up 30 min before opening, down 30 min after closing.
param timeZone = 'America/New_York'
param scaleUpCron = '30 6 * * *'
param scaleDownCron = '30 21 * * *'

param customDomain = readEnvironmentVariable('COFFEESHOP_DOMAIN', '')
param posDomain = readEnvironmentVariable('COFFEESHOP_POS_DOMAIN', '')
param adminDomain = readEnvironmentVariable('COFFEESHOP_ADMIN_DOMAIN', '')
param bindCertificate = bool(readEnvironmentVariable('COFFEESHOP_BIND_CERTIFICATE', 'false'))

param budgetStartDate = '2026-12-01'
param budgetAmount = 100

// Staff sign-in (T14): values printed by infra/entra/setup-entra.sh.
param entraApiClientId = readEnvironmentVariable('COFFEESHOP_ENTRA_API_CLIENT_ID', '')
param entraStoreIdClaim = readEnvironmentVariable('COFFEESHOP_ENTRA_STORE_CLAIM', 'store_id')
param entraPosClientId = readEnvironmentVariable('COFFEESHOP_ENTRA_POS_CLIENT_ID', '')
param entraAdminClientId = readEnvironmentVariable('COFFEESHOP_ENTRA_ADMIN_CLIENT_ID', '')

// Loyalty and customer sign-in (T36): off until the owner switches it on; values printed by infra/entra/setup-customers.sh.
param enableLoyalty = bool(readEnvironmentVariable('COFFEESHOP_ENABLE_LOYALTY', 'false'))
param customerAuthority = readEnvironmentVariable('COFFEESHOP_CUSTOMER_AUTHORITY', '')
param customerApiAudience = readEnvironmentVariable('COFFEESHOP_CUSTOMER_API_AUDIENCE', 'api://coffeeshop-customer-api')

// CORS origins of the PWAs (T15), comma-separated. Empty (the usual case): the two PWA apps' own origins.
param pwaOrigins = empty(readEnvironmentVariable('COFFEESHOP_PWA_ORIGINS', '')) ? [] : split(readEnvironmentVariable('COFFEESHOP_PWA_ORIGINS', ''), ',')

// Alerts (T31): SMS to the on-call phone (US number, digits only) and a Teams channel webhook; empty = off.
param oncallPhone = readEnvironmentVariable('COFFEESHOP_ONCALL_PHONE', '')
param teamsWebhookUrl = readEnvironmentVariable('COFFEESHOP_TEAMS_WEBHOOK_URL', '')
