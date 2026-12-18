// The public demo on Azure Container Apps: `azd up` from the repository root creates it in your subscription.
// See docs/adr/0009-delivery.md for the design and its costs.
targetScope = 'subscription'

@minLength(1)
@maxLength(40)
@description('Name of the azd environment, used for the resource group: rg-<name>.')
param environmentName string

@minLength(1)
@description('Azure region for every resource, for example centralindia.')
param location string

@description('Image tag to run. CI publishes sha-<commit> and latest for every change to main that passes its checks.')
param imageTag string = 'latest'

@description('Where the images come from: GitHub\'s container registry, public.')
param imagePrefix string = 'ghcr.io/akil1502/'

@secure()
@description('PostgreSQL administrator password. A new random one on each deployment unless given.')
param postgresPassword string = '${newGuid()}-Mp'

@secure()
@description('Key the simulator (the machine gateway) uses to read the machine list. Random unless given.')
param gatewayKey string = newGuid()

var tags = {
  'azd-env-name': environmentName
  app: 'millpulse'
}

resource group 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: 'rg-${environmentName}'
  location: location
  tags: tags
}

module demo 'demo.bicep' = {
  name: 'millpulse-demo'
  scope: group
  params: {
    location: location
    tags: tags
    imageTag: imageTag
    imagePrefix: imagePrefix
    postgresPassword: postgresPassword
    gatewayKey: gatewayKey
  }
}

output AZURE_RESOURCE_GROUP string = group.name
output MILLPULSE_URL string = demo.outputs.url
