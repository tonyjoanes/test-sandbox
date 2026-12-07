// Dev: smallest viable footprint, no APIM registration (call the App Service directly).
using '../main.bicep'

param workloadName = 'sampleapi'
param environmentName = 'dev'

// Everything else falls through to main.bicep / module defaults:
//   appServiceSkuName = 'B1', appServiceInstanceCount = 1, apimName = '' (skip APIM)
