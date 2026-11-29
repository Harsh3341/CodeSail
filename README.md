# CodeSail

CodeSail builds static sites from public GitHub repositories and serves successful deployments on project subdomains.

| Component | Responsibility |
| --- | --- |
| `backend/src/CodeSail.Api` | ASP.NET Core management API, repositories, and preview routing |
| `backend/src/CodeSail.Core` | Deployment model, validation, and application services |
| `backend/src/CodeSail.Cloud` | Azure production entry point with PostgreSQL |
| `backend/src/CodeSail.Worker` | Isolated Git and npm build runner for Azure Container Apps Jobs |
| `frontend` | Next.js operator dashboard |

## Local development

Use .NET 10 and Node.js 24. Run in separate terminals:

```sh
cd backend
dotnet run --project src/CodeSail.Api
```

```sh
cd frontend
npm ci
npm run dev -- --hostname 127.0.0.1
```

Open `http://127.0.0.1:3000`. The local API uses in-memory storage on `http://localhost:9000`. It can create projects and queue deployment records but does not execute builds without Azure. Do not expose the Development API on a public interface.

Run backend checks with `dotnet test CodeSail.slnx` from `backend`. The [Azure runbook](docs/azure.md) covers infrastructure, data migration, and a complete cloud smoke test.
