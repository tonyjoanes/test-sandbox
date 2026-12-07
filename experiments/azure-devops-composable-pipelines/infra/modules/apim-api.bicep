// =============================================================================
// modules/apim-api.bicep
//
// Registers one API (with its operations and policy) on an EXISTING, shared
// API Management instance. Deploy it scoped to the APIM instance's resource
// group. The default policy applies a per-caller rate limit; pass policyXml to
// replace it wholesale.
// =============================================================================

@description('Name of the existing API Management instance.')
param apimName string

@description('API identifier within APIM.')
param apiName string

@description('Display name shown in the developer portal.')
param displayName string

@description('Public URL suffix on the APIM gateway, e.g. "sampleapi".')
param path string

@description('Backend URL APIM forwards to, e.g. the App Service\'s https address.')
param serviceUrl string

@description('Whether callers need a subscription key.')
param subscriptionRequired bool = true

@description('Calls allowed per caller IP per minute in the default policy.')
@minValue(1)
param rateLimitCallsPerMinute int = 120

@description('Operations to expose. Each item: { name, displayName, method, urlTemplate }.')
param operations array = [
  {
    name: 'get-forecasts'
    displayName: 'Get forecasts'
    method: 'GET'
    urlTemplate: '/forecasts'
  }
  {
    name: 'get-health'
    displayName: 'Health check'
    method: 'GET'
    urlTemplate: '/health'
  }
]

@description('Full API policy XML. Leave empty to use the default rate-limiting policy.')
param policyXml string = ''

var defaultPolicyXml = '''
<policies>
  <inbound>
    <base />
    <rate-limit-by-key calls="{0}" renewal-period="60" counter-key="@(context.Request.IpAddress)" />
  </inbound>
  <backend>
    <base />
  </backend>
  <outbound>
    <base />
  </outbound>
  <on-error>
    <base />
  </on-error>
</policies>
'''

resource apim 'Microsoft.ApiManagement/service@2022-08-01' existing = {
  name: apimName
}

resource api 'Microsoft.ApiManagement/service/apis@2022-08-01' = {
  parent: apim
  name: apiName
  properties: {
    displayName: displayName
    path: path
    serviceUrl: serviceUrl
    protocols: [
      'https'
    ]
    subscriptionRequired: subscriptionRequired
  }
}

resource apiOperations 'Microsoft.ApiManagement/service/apis/operations@2022-08-01' = [
  for operation in operations: {
    parent: api
    name: operation.name
    properties: {
      displayName: operation.displayName
      method: operation.method
      urlTemplate: operation.urlTemplate
    }
  }
]

resource apiPolicy 'Microsoft.ApiManagement/service/apis/policies@2022-08-01' = {
  parent: api
  name: 'policy'
  properties: {
    format: 'rawxml'
    value: empty(policyXml) ? format(defaultPolicyXml, rateLimitCallsPerMinute) : policyXml
  }
}

output apiId string = api.id
output gatewayUrl string = '${apim.properties.gatewayUrl}/${path}'
