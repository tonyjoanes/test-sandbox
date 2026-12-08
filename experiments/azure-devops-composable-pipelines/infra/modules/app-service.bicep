// =============================================================================
// modules/app-service.bicep
//
// A Linux App Service plan and web app for a .NET API, with the platform's
// secure-by-default settings baked in (HTTPS only, TLS 1.2+, FTP and basic
// publishing credentials off, managed identity on, health check wired up).
// Callers override sizing and app settings; they can't switch the guardrails off.
// =============================================================================

@description('Web app name. The plan name is derived from it.')
param name string

@description('Azure region.')
param location string = resourceGroup().location

@description('App Service plan SKU.')
@allowed([
  'F1'
  'B1'
  'B2'
  'S1'
  'P0v3'
  'P1v3'
  'P2v3'
])
param skuName string = 'B1'

@description('Number of plan instances.')
@minValue(1)
param instanceCount int = 1

@description('Runtime stack.')
param linuxFxVersion string = 'DOTNETCORE|10.0'

@description('Path App Service probes for instance health. Must match the API\'s health endpoint.')
param healthCheckPath string = '/health'

@description('App settings merged over the module defaults.')
param appSettings object = {}

@description('Resource tags.')
param tags object = {}

var defaultAppSettings = {
  ASPNETCORE_ENVIRONMENT: 'Production'
  WEBSITE_RUN_FROM_PACKAGE: '1'
}

// Free/shared tiers can't keep the worker warm.
var alwaysOnSupported = !contains(['F1'], skuName)

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: 'asp-${name}'
  location: location
  tags: tags
  kind: 'linux'
  sku: {
    name: skuName
    capacity: instanceCount
  }
  properties: {
    reserved: true // required for Linux plans
  }
}

resource site 'Microsoft.Web/sites@2023-12-01' = {
  name: name
  location: location
  tags: tags
  kind: 'app,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: linuxFxVersion
      alwaysOn: alwaysOnSupported
      healthCheckPath: healthCheckPath
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      http20Enabled: true
      appSettings: [
        for setting in items(union(defaultAppSettings, appSettings)): {
          name: setting.key
          value: string(setting.value)
        }
      ]
    }
  }
}

// Deployments go through the pipeline's service connection (Entra ID), so
// publishing-profile credentials are never needed.
resource scmBasicAuth 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2023-12-01' = {
  parent: site
  name: 'scm'
  properties: {
    allow: false
  }
}

resource ftpBasicAuth 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2023-12-01' = {
  parent: site
  name: 'ftp'
  properties: {
    allow: false
  }
}

output name string = site.name
output defaultHostName string = site.properties.defaultHostName
output principalId string = site.identity.principalId
