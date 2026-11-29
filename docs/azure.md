# Deploy CodeSail to Azure

The API and preview server run as separate Azure Container Apps. Both read private PostgreSQL; only the API writes deployment state. Builds run as manual Container Apps Jobs in a separate environment without access to the database network or a managed identity. The worker receives a short-lived, write-only Blob SAS for its deployment. The preview app uses its own managed identity to read published artifacts. Job stdout and stderr go to Log Analytics.

## 1. Create the registry and build the images

Use a dedicated Azure resource group. You need Azure CLI with Bicep and the Container Apps extension, and permission to create role definitions and role assignments. Use a region that supports Container Apps and the PostgreSQL Flexible Server SKU in `infra/main.bicep`.

From the repository root, set `RESOURCE_GROUP`, `LOCATION`, `ACR` (globally unique), and `IMAGE_TAG` (an immutable release tag), then run:

```sh
az group create --name "$RESOURCE_GROUP" --location "$LOCATION"
az acr create --resource-group "$RESOURCE_GROUP" --name "$ACR" --sku Basic
az acr build --registry "$ACR" --image "codesail-cloud:$IMAGE_TAG" --file containers/Cloud.Dockerfile backend
az acr build --registry "$ACR" --image "codesail-worker:$IMAGE_TAG" --file containers/Worker.Dockerfile backend
az acr scope-map create --registry "$ACR" --name codesail-worker-pull \
  --repository codesail-worker content/read metadata/read
az acr token create --registry "$ACR" --name codesail-worker \
  --scope-map codesail-worker-pull --no-passwords
```

Generate a token password with `az acr token credential generate` for the `codesail-worker` token. Store the password in a secret manager. The registry should use **RBAC Registry Permissions** for the managed identity `AcrPull` assignments. The worker registry secret is used to pull the image and is not injected into the build container.

## 2. Provision infrastructure and initialize PostgreSQL

Store an ARM deployment parameter file outside the checkout. Set `registryName` to the ACR name, both image tags to the release tag, `previewBaseDomain` to a dedicated preview DNS zone such as `sites.example.net`, and `builderPullTokenName` to `codesail-worker`. Supply the token password, a random API key of at least 32 characters, and distinct passwords for the database administrator, writer, and reader using the secure parameters in `infra/main.bicep`. Do not put the API key in a `NEXT_PUBLIC_` variable.

```sh
az bicep build --file infra/main.bicep --outfile /tmp/codesail-template.json
az deployment group create --resource-group "$RESOURCE_GROUP" --name codesail-infra \
  --template-file infra/main.bicep --parameters "@$AZURE_PARAMETER_FILE" deployApplications=false
```

Run PostgreSQL operations from a host that can reach the private DNS and VNet, such as a migration VM on the `ops` subnet. Use the `postgresHost` deployment output, database `codesail`, and user `codesail_admin`. Connect with `sslmode=verify-full` and an appropriate root CA. Use a protected password file or password prompt.

- **Empty database:** apply `backend/migrations/001_initial.sql` and then `002_azure_executions.sql`.
- **Existing Prisma database:** stop the old API, back up and restore project and deployment data into `codesail`, then apply only `002_azure_executions.sql`. Legacy records keep their IDs, timestamps, and statuses. Legacy build logs and S3 artifacts are not copied; redeploy a project to publish it on Azure. Azure does not replay legacy queued builds.

Apply each file with `psql -v ON_ERROR_STOP=1 --single-transaction -f <file>` using the connection described above. Create application roles and set their passwords to the values used for the corresponding deployment parameters:

```sql
CREATE ROLE codesail_writer LOGIN;
CREATE ROLE codesail_reader LOGIN;
\password codesail_writer
\password codesail_reader
GRANT USAGE ON SCHEMA public TO codesail_writer, codesail_reader;
GRANT SELECT, INSERT ON "Project", "Deployment" TO codesail_writer;
GRANT UPDATE ON "Deployment" TO codesail_writer;
GRANT SELECT ON "Project", "Deployment" TO codesail_reader;
```

## 3. Deploy the API and preview apps

```sh
az deployment group create --resource-group "$RESOURCE_GROUP" --name codesail-apps \
  --template-file infra/main.bicep --parameters "@$AZURE_PARAMETER_FILE" deployApplications=true
```

Check `/health/ready` on the `apiUrl` output. If readiness fails, check the private PostgreSQL connection, schema migration, and application role grants. Allow time for Azure role assignments to propagate before starting a build.

Configure wildcard HTTPS ingress for `*.<previewBaseDomain>` so requests reach the preview app with the original `Host` header. Use the `previewIngress`, `previewAppName`, and `previewVerificationId` outputs to set DNS verification and bind a wildcard certificate to the preview app. For a Container Apps custom-domain binding, configure the wildcard CNAME to `previewIngress` and use a bring-your-own wildcard certificate. Use a domain separate from the operator application; preview pages run code from their source repository. The default Container Apps host is not a project preview URL.

## 4. Smoke test the flow

Set `API_URL` to the `apiUrl` deployment output and `CODESAIL_API_KEY` from the secret manager. Use a public GitHub repository whose `npm run build` produces `dist/index.html` (for example, a Vite project). `POST /project` responds with `data.project.id` and `data.project.subDomain`:

```sh
curl --fail-with-body "$API_URL/project" \
  -H "Authorization: Bearer $CODESAIL_API_KEY" -H 'Content-Type: application/json' \
  -d '{"name":"Example","githubUrl":"https://github.com/OWNER/REPOSITORY"}'

curl --fail-with-body "$API_URL/deploy" \
  -H "Authorization: Bearer $CODESAIL_API_KEY" -H 'Content-Type: application/json' \
  -d "{\"projectId\":\"$PROJECT_ID\"}"
```

Set `DEPLOYMENT_ID` to `data.deploymentId`. Poll `GET /deploy/$DEPLOYMENT_ID` with the same authorization header until `data.deployment.status` is `COMPLETED`. `GET /logs/$DEPLOYMENT_ID` returns recent job output; ingestion can lag behind job status. Visit `https://<subDomain>.<previewBaseDomain>/`. A failed redeployment does not replace the last successful one.

To use the operator dashboard against Azure, set `CODESAIL_API_URL` and `CODESAIL_API_KEY` in the local Next.js process, then run `npm run dev -- --hostname 127.0.0.1`. The proxy forwards the key only from loopback in Development. The dashboard is not a public multi-tenant administration surface.

## Operations

- Builds allow public HTTPS GitHub repositories that use npm and publish `dist`. The worker has a 12-minute build and upload deadline.
- If the control app stops after Azure accepts a job, it looks for the deployment ID in Azure execution history on restart. It never automatically replays an interrupted launch. If no matching execution is found, check the Azure job history before submitting a new deployment.
- Log queries return up to 1,000 lines from the last seven days. Keep the storage account private, rotate operator and registry credentials, and monitor artifact, build, and log-storage costs.
