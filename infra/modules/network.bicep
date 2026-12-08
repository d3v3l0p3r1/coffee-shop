// VNet with a subnet for the Container Apps environment and one for PostgreSQL (private access), plus the
// private DNS zone Postgres needs (plan §9.2).
param location string
param tags object

resource vnet 'Microsoft.Network/virtualNetworks@2024-05-01' = {
  name: 'vnet-coffeeshop'
  location: location
  tags: tags
  properties: {
    addressSpace: { addressPrefixes: [ '10.10.0.0/16' ] }
    subnets: [
      {
        name: 'aca'
        properties: {
          addressPrefix: '10.10.0.0/23'
          delegations: [ { name: 'aca', properties: { serviceName: 'Microsoft.App/environments' } } ]
        }
      }
      {
        name: 'pg'
        properties: {
          addressPrefix: '10.10.2.0/27'
          delegations: [ { name: 'pg', properties: { serviceName: 'Microsoft.DBforPostgreSQL/flexibleServers' } } ]
        }
      }
    ]
  }
}

resource pgDns 'Microsoft.Network/privateDnsZones@2024-06-01' = {
  name: 'coffeeshop.private.postgres.database.azure.com'
  location: 'global'
  tags: tags
}

resource pgDnsLink 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2024-06-01' = {
  parent: pgDns
  name: 'vnet-coffeeshop'
  location: 'global'
  tags: tags
  properties: {
    virtualNetwork: { id: vnet.id }
    registrationEnabled: false
  }
}

output acaSubnetId string = vnet.properties.subnets[0].id
output acaSubnetPrefix string = vnet.properties.subnets[0].properties.addressPrefix
output pgSubnetId string = vnet.properties.subnets[1].id
output pgDnsZoneId string = pgDns.id
