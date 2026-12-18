// One container app holds the whole floor: the API (which serves the web app), the MQTT broker and the simulator,
// as three containers that share localhost. It scales to zero five minutes after the last visitor and starts again
// on the next request, so the containers cost nothing while nobody is looking. PostgreSQL keeps the history.

param location string
param tags object
param imageTag string
param imagePrefix string

@secure()
param postgresPassword string

@secure()
param gatewayKey string

var token = uniqueString(subscription().id, resourceGroup().id, location)
var postgresUser = 'millpulse'

// Logs, capped at 0.1 GB a day so a noisy day stays inside the monthly free allowance.
resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-millpulse-${token}'
  location: location
  tags: tags
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    workspaceCapping: { dailyQuotaGb: json('0.1') }
  }
}

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: 'cae-millpulse-${token}'
  location: location
  tags: tags
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
    workloadProfiles: [
      { name: 'Consumption', workloadProfileType: 'Consumption' }
    ]
  }
}

// The smallest managed PostgreSQL (1 burstable vCore, 2 GiB). Reachable from Azure services only, with a password
// and TLS; a private network would close it further, at the cost of a bigger environment.
resource postgres 'Microsoft.DBforPostgreSQL/flexibleServers@2025-08-01' = {
  name: 'psql-millpulse-${token}'
  location: location
  tags: tags
  sku: {
    name: 'Standard_B1ms'
    tier: 'Burstable'
  }
  properties: {
    version: '18'
    administratorLogin: postgresUser
    administratorLoginPassword: postgresPassword
    storage: {
      storageSizeGB: 32
      autoGrow: 'Disabled'
    }
    backup: {
      backupRetentionDays: 7
      geoRedundantBackup: 'Disabled'
    }
    highAvailability: { mode: 'Disabled' }
    network: { publicNetworkAccess: 'Enabled' }
    authConfig: {
      activeDirectoryAuth: 'Disabled'
      passwordAuth: 'Enabled'
    }
  }
}

resource azureServicesOnly 'Microsoft.DBforPostgreSQL/flexibleServers/firewallRules@2025-08-01' = {
  parent: postgres
  name: 'AllowAzureServices'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

resource database 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2025-08-01' = {
  parent: postgres
  name: 'millpulse'
  properties: {
    charset: 'UTF8'
    collation: 'en_US.utf8'
  }
}

var connectionString = 'Host=${postgres.properties.fullyQualifiedDomainName};Database=${database.name};Username=${postgresUser};Password=${postgresPassword};SSL Mode=Require'

resource app 'Microsoft.App/containerApps@2024-03-01' = {
  name: 'millpulse'
  location: location
  tags: tags
  dependsOn: [azureServicesOnly]
  properties: {
    environmentId: environment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
      secrets: [
        { name: 'database', value: connectionString }
        { name: 'gateway-key', value: gatewayKey }
      ]
    }
    template: {
      containers: [
        {
          name: 'api'
          image: '${imagePrefix}millpulse-api:${imageTag}'
          resources: { cpu: json('0.5'), memory: '1Gi' }
          env: [
            { name: 'ConnectionStrings__millpulse', secretRef: 'database' }
            { name: 'Gateway__Key', secretRef: 'gateway-key' }
            { name: 'Mqtt__Host', value: 'localhost' }
            // Anyone can try it with the demo accounts, which then may not change accounts or write free text.
            { name: 'Auth__Demo', value: 'true' }
            { name: 'Auth__PublicDemo', value: 'true' }
            // The ingress ends TLS: trust its forwarded headers for the cookie's Secure flag and visitors' addresses.
            { name: 'Proxy__TrustForwardedHeaders', value: 'true' }
          ]
          probes: [
            {
              // Up once the database is migrated; the first start on an empty database takes longest.
              type: 'Startup'
              httpGet: { path: '/alive', port: 8080 }
              initialDelaySeconds: 3
              periodSeconds: 5
              failureThreshold: 10
            }
            {
              type: 'Readiness'
              httpGet: { path: '/health', port: 8080 }
              periodSeconds: 10
              failureThreshold: 3
            }
            {
              type: 'Liveness'
              httpGet: { path: '/alive', port: 8080 }
              periodSeconds: 30
              failureThreshold: 3
            }
          ]
        }
        {
          name: 'broker'
          image: '${imagePrefix}millpulse-broker:${imageTag}'
          resources: { cpu: json('0.25'), memory: '0.5Gi' }
        }
        {
          name: 'simulator'
          image: '${imagePrefix}millpulse-simulator:${imageTag}'
          resources: { cpu: json('0.25'), memory: '0.5Gi' }
          env: [
            { name: 'Simulator__ApiBaseAddress', value: 'http://localhost:8080' }
            { name: 'Simulator__GatewayKey', secretRef: 'gateway-key' }
            { name: 'Mqtt__Host', value: 'localhost' }
          ]
        }
      ]
      // Asleep with no visitors; one replica when there are, which also keeps one leader (ADR 0007).
      scale: {
        minReplicas: 0
        maxReplicas: 1
        rules: [
          {
            name: 'visitors'
            http: { metadata: { concurrentRequests: '100' } }
          }
        ]
      }
    }
  }
}

output url string = 'https://${app.properties.configuration.ingress.fqdn}'
