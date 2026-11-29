targetScope = 'resourceGroup'

@minLength(3)
@maxLength(16)
param prefix string = 'codesail'
param location string = resourceGroup().location
param registryName string
param cloudImageTag string
param workerImageTag string
param previewBaseDomain string
param deployApplications bool = false
param builderPullTokenName string
@secure()
param builderPullTokenPassword string
@secure()
@minLength(32)
param managementApiKey string
@secure()
param databaseAdminPassword string
@secure()
param databaseWriterPassword string
@secure()
param databaseReaderPassword string

var suffix = uniqueString(resourceGroup().id)
var cloudImage = '${registry.properties.loginServer}/codesail-cloud:${cloudImageTag}'
var workerImage = '${registry.properties.loginServer}/codesail-worker:${workerImageTag}'
var roles = [
  { name: 'api', hostRole: 'Control', databaseUser: 'codesail_writer' }
  { name: 'preview', hostRole: 'Preview', databaseUser: 'codesail_reader' }
]
var blobDataRoleIds = [
  'ba92f5b4-2d11-453d-a403-e96b0029c9fe'
  '2a2b9908-6ea1-4ae2-8e65-a410df84e7d1'
]

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' existing = {
  name: registryName
}

resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${prefix}-logs'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: 'cs${suffix}'
  location: location
  sku: { name: 'Standard_LRS' }
  kind: 'StorageV2'
  properties: {
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
  }
}

resource network 'Microsoft.Network/virtualNetworks@2024-05-01' = {
  name: '${prefix}-network'
  location: location
  properties: {
    addressSpace: { addressPrefixes: ['10.91.0.0/16'] }
    subnets: [
      {
        name: 'apps'
        properties: {
          addressPrefix: '10.91.0.0/23'
          delegations: [{ name: 'apps', properties: { serviceName: 'Microsoft.App/environments' } }]
        }
      }
      {
        name: 'database'
        properties: {
          addressPrefix: '10.91.2.0/27'
          delegations: [{ name: 'database', properties: { serviceName: 'Microsoft.DBforPostgreSQL/flexibleServers' } }]
        }
      }
      { name: 'ops', properties: { addressPrefix: '10.91.3.0/24' } }
    ]
  }
}

resource databaseDns 'Microsoft.Network/privateDnsZones@2020-06-01' = {
  name: '${prefix}-${suffix}.private.postgres.database.azure.com'
  location: 'global'
}

resource databaseDnsLink 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2020-06-01' = {
  parent: databaseDns
  name: 'codesail'
  location: 'global'
  properties: {
    registrationEnabled: false
    virtualNetwork: { id: network.id }
  }
}

resource postgres 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' = {
  name: '${prefix}-${suffix}'
  location: location
  sku: { name: 'Standard_B1ms', tier: 'Burstable' }
  properties: {
    version: '16'
    administratorLogin: 'codesail_admin'
    administratorLoginPassword: databaseAdminPassword
    storage: { storageSizeGB: 32, autoGrow: 'Enabled' }
    backup: { backupRetentionDays: 7, geoRedundantBackup: 'Disabled' }
    network: {
      delegatedSubnetResourceId: resourceId('Microsoft.Network/virtualNetworks/subnets', network.name, 'database')
      privateDnsZoneArmResourceId: databaseDns.id
      publicNetworkAccess: 'Disabled'
    }
  }
  dependsOn: [databaseDnsLink]
}

resource database 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2024-08-01' = {
  parent: postgres
  name: 'codesail'
  properties: { charset: 'UTF8', collation: 'en_US.utf8' }
}

var logConfiguration = {
  destination: 'log-analytics'
  logAnalyticsConfiguration: {
    customerId: workspace.properties.customerId
    sharedKey: workspace.listKeys().primarySharedKey
  }
}

resource appEnvironment 'Microsoft.App/managedEnvironments@2025-01-01' = {
  name: '${prefix}-apps'
  location: location
  properties: {
    workloadProfiles: [{ name: 'Consumption', workloadProfileType: 'Consumption' }]
    appLogsConfiguration: logConfiguration
    vnetConfiguration: {
      infrastructureSubnetId: resourceId('Microsoft.Network/virtualNetworks/subnets', network.name, 'apps')
      internal: false
    }
  }
  dependsOn: [network]
}

resource buildEnvironment 'Microsoft.App/managedEnvironments@2025-01-01' = {
  name: '${prefix}-builds'
  location: location
  properties: {
    workloadProfiles: [{ name: 'Consumption', workloadProfileType: 'Consumption' }]
    appLogsConfiguration: logConfiguration
  }
}

resource builder 'Microsoft.App/jobs@2025-01-01' = {
  name: '${prefix}-builder'
  location: location
  properties: {
    environmentId: buildEnvironment.id
    workloadProfileName: 'Consumption'
    configuration: {
      triggerType: 'Manual'
      replicaTimeout: 900
      replicaRetryLimit: 0
      manualTriggerConfig: { parallelism: 1, replicaCompletionCount: 1 }
      secrets: [{ name: 'registry-pull', value: builderPullTokenPassword }]
      registries: [{
        server: registry.properties.loginServer
        username: builderPullTokenName
        passwordSecretRef: 'registry-pull'
      }]
    }
    template: {
      containers: [{ name: 'builder', image: workerImage, resources: { cpu: 1, memory: '2Gi' } }]
    }
  }
}

resource identities 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = [for role in roles: {
  name: '${prefix}-${role.name}'
  location: location
}]

resource registryPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for (role, index) in roles: {
  name: guid(registry.id, identities[index].id, 'acr-pull')
  scope: registry
  properties: {
    principalId: identities[index].properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
  }
}]

resource blobAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for (role, index) in roles: {
  name: guid(storage.id, identities[index].id, blobDataRoleIds[index])
  scope: storage
  properties: {
    principalId: identities[index].properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobDataRoleIds[index])
  }
}]

resource logsReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(workspace.id, identities[0].id, 'logs-reader')
  scope: workspace
  properties: {
    principalId: identities[0].properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '73c42c96-874c-492b-b04d-ab87d138a893')
  }
}

resource jobRole 'Microsoft.Authorization/roleDefinitions@2022-04-01' = {
  name: guid(resourceGroup().id, 'codesail-jobs')
  properties: {
    roleName: '${prefix}-jobs-${suffix}'
    description: 'Start CodeSail builds and read their execution state.'
    type: 'CustomRole'
    assignableScopes: [resourceGroup().id]
    permissions: [{
      actions: [
        'Microsoft.App/jobs/read'
        'Microsoft.App/jobs/start/action'
        'Microsoft.App/jobs/executions/read'
        'Microsoft.App/locations/*/read'
      ]
    }]
  }
}

resource jobOperator 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(resourceGroup().id, identities[0].id, jobRole.id)
  properties: {
    principalId: identities[0].properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: jobRole.id
  }
}

resource apps 'Microsoft.App/containerApps@2025-01-01' = [for (role, index) in roles: if (deployApplications) {
  name: '${prefix}-${role.name}'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identities[index].id}': {} }
  }
  properties: {
    environmentId: appEnvironment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: { external: true, targetPort: 8080, allowInsecure: false }
      registries: [{ server: registry.properties.loginServer, identity: identities[index].id }]
      secrets: concat([
        {
          name: 'postgres'
          value: 'Host=${postgres.properties.fullyQualifiedDomainName};Database=codesail;Username=${role.databaseUser};Password="${replace(index == 0 ? databaseWriterPassword : databaseReaderPassword, '"', '""')}";SSL Mode=VerifyFull;Timeout=5;Command Timeout=10'
        }
      ], index == 0 ? [{ name: 'management-key', value: managementApiKey }] : [])
    }
    template: {
      scale: { minReplicas: 1, maxReplicas: 1 }
      containers: [{
        name: 'codesail'
        image: cloudImage
        resources: { cpu: json('0.5'), memory: '1Gi' }
        probes: [
          { type: 'Liveness', httpGet: { path: '/health', port: 8080 }, periodSeconds: 15 }
          { type: 'Readiness', httpGet: { path: '/health/ready', port: 8080 }, periodSeconds: 10 }
        ]
        env: concat([
          { name: 'Hosting__Role', value: role.hostRole }
          { name: 'Preview__BaseDomain', value: previewBaseDomain }
          { name: 'Azure__StorageEndpoint', value: storage.properties.primaryEndpoints.blob }
          { name: 'Azure__ManagedIdentityClientId', value: identities[index].properties.clientId }
          { name: 'ConnectionStrings__CodeSail', secretRef: 'postgres' }
        ], index == 0 ? [
          { name: 'Management__ApiKey', secretRef: 'management-key' }
          { name: 'Azure__JobResourceId', value: builder.id }
          { name: 'Azure__WorkerImage', value: workerImage }
          { name: 'Azure__WorkspaceId', value: workspace.properties.customerId }
        ] : [])
      }]
    }
  }
  dependsOn: [registryPull[index], blobAccess[index], jobOperator, logsReader, database]
}]

output apiUrl string = deployApplications ? 'https://${apps[0]!.properties.configuration.ingress.fqdn}' : ''
output previewIngress string = deployApplications ? apps[1]!.properties.configuration.ingress.fqdn : ''
output previewAppName string = deployApplications ? '${prefix}-preview' : ''
output previewVerificationId string = deployApplications ? apps[1]!.properties.customDomainVerificationId : ''
output postgresHost string = postgres.properties.fullyQualifiedDomainName
output networkId string = network.id
output postgresDnsZone string = databaseDns.name
