// Prod: premium plan with headroom, published through the shared platform APIM.
using '../main.bicep'

param workloadName = 'sampleapi'
param environmentName = 'prod'

param appServiceSkuName = 'P1v3'
param appServiceInstanceCount = 2

param apimName = 'apim-platform-prod'
param apimResourceGroupName = 'rg-platform-apim-prod'
param apiSubscriptionRequired = true

param tags = {
  costCentre: 'cc-1234'
  dataClassification: 'internal'
}
