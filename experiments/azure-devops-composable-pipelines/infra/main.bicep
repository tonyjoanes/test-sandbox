// =============================================================================
// main.bicep — orchestration only.
//
// This file owns naming, tagging and wiring between modules. It contains no
// resource definitions of its own: each piece of infrastructure lives in an
// encapsulated module under ./modules with sensible defaults, so an
// environment's .bicepparam file only states what is *different* about it.
// =============================================================================
targetScope = 'resourceGroup'

@description('Short workload name used to derive resource names, e.g. "sampleapi".')
@minLength(2)
@maxLength(20)
param workloadName string

@description('Environment this deployment represents. Drives naming and tags.')
@allowed([
  'dev'
  'test'
  'prod'
])
param environmentName string

@description('Azure region. Defaults to the resource group\'s region.')
param location string = resourceGroup().location

@description('App Service plan SKU. The module default (B1) suits non-production.')
param appServiceSkuName string = 'B1'

@description('Number of App Service plan instances.')
@minValue(1)
param appServiceInstanceCount int = 1

@description('Name of an existing, shared API Management instance. Leave empty to skip API registration.')
param apimName string = ''

@description('Resource group holding the shared APIM instance. Defaults to this deployment\'s resource group.')
param apimResourceGroupName string = resourceGroup().name

@description('Whether APIM callers need a subscription key.')
param apiSubscriptionRequired bool = true

@description('Extra tags merged over the standard tag set.')
param tags object = {}

// -----------------------------------------------------------------------------
// Naming and tagging — the one place these conventions live.
// -----------------------------------------------------------------------------
var uniqueSuffix = take(uniqueString(subscription().id, resourceGroup().id, workloadName), 6)
var appServiceName = 'app-${workloadName}-${environmentName}-${uniqueSuffix}'

var standardTags = union(
  {
    workload: workloadName
    environment: environmentName
    managedBy: 'bicep'
  },
  tags
)

// -----------------------------------------------------------------------------
// Modules
// -----------------------------------------------------------------------------
module appService 'modules/app-service.bicep' = {
  name: '${deployment().name}-app'
  params: {
    name: appServiceName
    location: location
    skuName: appServiceSkuName
    instanceCount: appServiceInstanceCount
    appSettings: {
      DEPLOYMENT_ENVIRONMENT: environmentName
    }
    tags: standardTags
  }
}

// APIM is usually a shared, platform-owned instance in its own resource group,
// so this module is scoped there and only registers *this* workload's API.
module apimApi 'modules/apim-api.bicep' = if (!empty(apimName)) {
  name: '${deployment().name}-apim-api'
  scope: resourceGroup(apimResourceGroupName)
  params: {
    apimName: apimName
    apiName: '${workloadName}-${environmentName}'
    displayName: '${workloadName} (${environmentName})'
    path: environmentName == 'prod' ? workloadName : '${workloadName}-${environmentName}'
    serviceUrl: 'https://${appService.outputs.defaultHostName}'
    subscriptionRequired: apiSubscriptionRequired
  }
}

// -----------------------------------------------------------------------------
// Outputs — surfaced as pipeline variables by platform-templates/steps/bicep-deploy.yml
// (as bicep.appServiceName, bicep.appServiceHostName, bicep.apiGatewayUrl).
// -----------------------------------------------------------------------------
output appServiceName string = appService.outputs.name
output appServiceHostName string = appService.outputs.defaultHostName
output apiGatewayUrl string = !empty(apimName) ? apimApi!.outputs.gatewayUrl : ''
