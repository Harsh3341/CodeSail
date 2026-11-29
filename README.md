# CodeSail

CodeSail turns public GitHub repositories into static site deployments. The Next.js dashboard registers projects and queues builds. A .NET 10 backend runs those builds on Azure, tracks their status, and serves the latest successful deployment on each project's subdomain.

## Azure Architecture

```mermaid
flowchart TB
    Dashboard["Next.js operator dashboard"]
    Visitor["Site visitor"]
    GitHub["Public GitHub repository"]

    subgraph Azure["Azure"]
        subgraph Apps["Application environment"]
            API["ASP.NET Core management API"]
            Preview["ASP.NET Core preview app"]
        end

        subgraph Builds["Isolated build environment"]
            Job["Container Apps Job: .NET build runner"]
        end

        DB[("Private PostgreSQL")]
        Blob[("Private Blob Storage")]
        Logs["Azure Monitor Log Analytics"]
    end

    Dashboard -->|Project and deploy requests| API
    Visitor -->|HTTPS on project subdomain| Preview
    API -->|Read and write deployment records| DB
    API -->|Start jobs and poll status| Job
    API -->|Prepare upload and verify output| Blob
    Job -->|Clone source| GitHub
    Job -->|Upload with deployment-scoped SAS| Blob
    Job -->|Standard output and errors| Logs
    API -->|Read build logs| Logs
    Preview -->|Find latest successful deployment| DB
    Preview -->|Read static files| Blob
```

The API and preview server run as separate Azure Container Apps. The build environment has no access to the private database network. A job's short-lived Azure Storage SAS (shared access signature) lets it upload to its own deployment container without giving it a managed identity or shared storage credentials.

## Deployment Flow

```mermaid
sequenceDiagram
    actor Operator
    participant API as Management API
    participant DB as PostgreSQL
    participant Job as Container Apps Job
    participant Blob as Blob Storage

    Operator->>API: POST /project with name and GitHub URL
    API->>DB: Save validated project and assign a subdomain
    API-->>Operator: Return project ID and subdomain
    Operator->>API: POST /deploy with project ID
    API->>DB: Create deployment as QUEUED
    API-->>Operator: Return deployment ID

    Note over API,DB: The background worker processes the queue
    API->>DB: Claim deployment as IN_PROGRESS
    API->>Blob: Create private deployment container
    API->>Job: Start build with repository and scoped upload URL
    Note over Job: Clone GitHub, install npm dependencies, run the build
    Job->>Blob: Upload dist files if the build succeeds
    loop Until the execution finishes
        API->>Job: Poll execution status
        Job-->>API: Return execution status
    end
    opt Job reports success
        API->>Blob: Check for index.html
        Blob-->>API: Return artifact availability
    end
    alt Job succeeds and index.html exists
        API->>DB: Mark COMPLETED
    else Build, upload, or verification fails
        API->>DB: Mark FAILED
    end
```

- **Track the build:** `GET /deploy/{id}` reads the current status, and `GET /logs/{id}` reads the job's output from Log Analytics. Logs can arrive after the status changes.
- **Open the preview:** Visit `https://<subDomain>.<previewBaseDomain>/`. The preview app resolves the request hostname, looks up the latest completed deployment, and serves its files from Blob Storage. A failed redeploy leaves the previous successful site in place.
- **Prepare a repository:** Use a public HTTPS GitHub URL. `npm run build` must produce `dist/index.html` and the static assets. Server-side application hosting is not supported.

## Run Locally

Install the **.NET 10 SDK** and **Node.js 24**, then run these commands in separate terminals from the repository root.

```sh
cd backend
dotnet run --project src/CodeSail.Api
```

```sh
cd frontend
npm ci
npm run dev -- --hostname 127.0.0.1
```

Open `http://127.0.0.1:3000` to register a project, then use its project ID on the Deploy page. The API listens at `http://localhost:9000`. Local mode stores records in memory and queues deployments without running Azure jobs. Records reset when the API restarts. Keep the Development API on loopback.

Run the backend test suite from the repository root:

```sh
cd backend
dotnet test CodeSail.slnx
```

## Management API

Azure management requests require `Authorization: Bearer <key>`. The local dashboard proxies project and deployment requests to the backend. When connecting the local dashboard to Azure, set `CODESAIL_API_URL` and `CODESAIL_API_KEY` in the Next.js server process, not in browser-exposed variables.

| Endpoint | Request or purpose | Response |
| --- | --- | --- |
| `POST /project` | `name`, `githubUrl` | `data.project`, including `id` and `subDomain` |
| `POST /deploy` | `projectId` | `data.deploymentId` |
| `GET /deploy/{id}` | Deployment ID | `data.deployment`, including `status` |
| `GET /logs/{id}` | Deployment ID | `logs` array |
| `GET /health` | Check that the process is running | Liveness status |
| `GET /health/ready` | Check that the app is ready to serve requests | Readiness status, including database connectivity on Azure |

## Repository Layout

| Path | Responsibility |
| --- | --- |
| [`backend/src/CodeSail.Core`](backend/src/CodeSail.Core) | Project and deployment models, validation, and application services |
| [`backend/src/CodeSail.Api`](backend/src/CodeSail.Api) | Management endpoints, background orchestration, and preview routing |
| [`backend/src/CodeSail.Cloud`](backend/src/CodeSail.Cloud) | Production entry point for the API and preview apps |
| [`backend/src/CodeSail.Worker`](backend/src/CodeSail.Worker) | Containerized Git, npm, and artifact upload runner |
| [`backend/migrations`](backend/migrations) | PostgreSQL schema and Azure migration |
| [`frontend`](frontend) | Next.js operator dashboard |
| [`infra/main.bicep`](infra/main.bicep) | Azure infrastructure template |

## Deploy to Azure

Follow the [Azure runbook](docs/azure.md) to build the container images, provision Azure resources, initialize or migrate PostgreSQL, configure wildcard HTTPS previews, and smoke test the deployment flow.
