// Infraestructura mínima en Azure Container Apps. Se despliega dos veces:
//   1.ª con deployApp=false: crea el registro donde publicar la imagen.
//   2.ª con deployApp=true: crea la aplicación con esa imagen.
// Pasos completos en el README, sección «Desplegar en Azure».

@description('Prefijo de los recursos: minúsculas y números.')
@minLength(3)
@maxLength(12)
param name string = 'inemcp'

param location string = resourceGroup().location

@description('Crea la aplicación. La imagen debe estar ya en el registro.')
param deployApp bool = false

@description('Etiqueta de la imagen ine-mcp-dotnet en el registro.')
param imageTag string = '1.0.0'

@description('Accesible desde Internet; exige entraClientId. Con false solo la ven otras aplicaciones del mismo entorno.')
param externalIngress bool = false

@description('ID de aplicación de Microsoft Entra ID que protege el endpoint. Vacío: sin autenticación, solo con acceso interno.')
param entraClientId string = ''

@description('Réplicas mínimas. 2 para alta disponibilidad; 0 para que no cueste en reposo.')
@minValue(0)
param minReplicas int = 2

@minValue(1)
param maxReplicas int = 5

var suffix = uniqueString(resourceGroup().id)
var exposed = externalIngress && empty(entraClientId)
  ? fail('externalIngress necesita entraClientId: el endpoint no se publica en Internet sin autenticación.')
  : externalIngress

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${name}-logs'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: '${name}-insights'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logs.id
  }
}

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: '${name}${suffix}'
  location: location
  sku: { name: 'Basic' }
  properties: { adminUserEnabled: false }
}

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${name}-identity'
  location: location
}

// AcrPull: la aplicación descarga su imagen sin credenciales guardadas.
resource pull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, identity.id, 'AcrPull')
  scope: registry
  properties: {
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
  }
}

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: '${name}-env'
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
  }
}

resource app 'Microsoft.App/containerApps@2024-03-01' = if (deployApp) {
  name: name
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identity.id}': {} }
  }
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      ingress: {
        external: exposed
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
      registries: [{ server: registry.properties.loginServer, identity: identity.id }]
    }
    template: {
      containers: [
        {
          name: 'ine-mcp'
          image: '${registry.properties.loginServer}/ine-mcp-dotnet:${imageTag}'
          resources: { cpu: json('0.5'), memory: '1Gi' }
          env: [
            { name: 'ASPNETCORE_HTTP_PORTS', value: '8080' }
            // El límite de peticiones necesita la IP del cliente, no la del balanceador.
            { name: 'ASPNETCORE_FORWARDEDHEADERS_ENABLED', value: 'true' }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: insights.properties.ConnectionString }
          ]
          probes: [
            { type: 'Startup', httpGet: { path: '/health', port: 8080 }, periodSeconds: 3, failureThreshold: 10 }
            { type: 'Liveness', httpGet: { path: '/health', port: 8080 } }
            { type: 'Readiness', httpGet: { path: '/health', port: 8080 } }
          ]
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
        rules: [{ name: 'http', http: { metadata: { concurrentRequests: '50' } } }]
      }
    }
  }
  dependsOn: [pull]
}

resource auth 'Microsoft.App/containerApps/authConfigs@2024-03-01' = if (deployApp && !empty(entraClientId)) {
  parent: app
  name: 'current'
  properties: {
    platform: { enabled: true }
    globalValidation: {
      unauthenticatedClientAction: 'Return401'
      excludedPaths: ['/health']
    }
    identityProviders: {
      azureActiveDirectory: {
        enabled: true
        registration: {
          clientId: entraClientId
          openIdIssuer: '${az.environment().authentication.loginEndpoint}${tenant().tenantId}/v2.0'
        }
        validation: { allowedAudiences: [entraClientId, 'api://${entraClientId}'] }
      }
    }
  }
}

output registryName string = registry.name
output mcpUrl string = deployApp ? 'https://${app!.properties.configuration.ingress.fqdn}/mcp' : ''
