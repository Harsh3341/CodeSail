using System.Data;
using System.Data.Common;
using CodeSail.Core;
using CodeSail.Core.Repositories;

namespace CodeSail.Api.Repositories;

public sealed class PostgresDeploymentStore(DbDataSource source) : IDeploymentStore
{
    public async Task AddProjectAsync(Project project, CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO "Project" (id, name, github_url, sub_domain, custom_domain, "createdAt", "updatedAt")
            VALUES (@id, @name, @url, @subdomain, @custom, @created, @updated)
            """;
        await using DbCommand command = source.CreateCommand(sql);
        Add(command, "id", project.Id, DbType.String);
        Add(command, "name", project.Name, DbType.String);
        Add(command, "url", project.GithubUrl, DbType.String);
        Add(command, "subdomain", project.SubDomain, DbType.String);
        Add(command, "custom", project.CustomDomain, DbType.String);
        Add(command, "created", ToTimestamp(project.CreatedAt));
        Add(command, "updated", ToTimestamp(project.UpdatedAt));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<Project?> FindProjectAsync(string id, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT id, name, github_url, sub_domain, custom_domain, "createdAt", "updatedAt"
            FROM "Project" WHERE id = @id
            """;
        await using DbCommand command = source.CreateCommand(sql);
        Add(command, "id", id, DbType.String);
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new Project(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4), ReadTimestamp(reader, 5), ReadTimestamp(reader, 6))
            : null;
    }

    public async Task AddDeploymentAsync(Deployment deployment, CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO "Deployment" (id, project_id, status, "createdAt", "updatedAt", azure_managed)
            VALUES (@id, @project, CAST(@status AS "DeployementStatus"), @created, @updated, TRUE)
            """;
        await using DbCommand command = source.CreateCommand(sql);
        Add(command, "id", deployment.Id, DbType.String);
        Add(command, "project", deployment.ProjectId, DbType.String);
        Add(command, "status", deployment.Status.ToString(), DbType.String);
        Add(command, "created", ToTimestamp(deployment.CreatedAt));
        Add(command, "updated", ToTimestamp(deployment.UpdatedAt));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<Deployment?> FindDeploymentAsync(string id, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT id, project_id, status::text, "createdAt", "updatedAt", execution_name
            FROM "Deployment" WHERE id = @id
            """;
        await using DbCommand command = source.CreateCommand(sql);
        Add(command, "id", id, DbType.String);
        return await ReadOneAsync(command, cancellationToken);
    }

    public async Task<IReadOnlyList<Deployment>> ListActiveAsync(int limit, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT id, project_id, status::text, "createdAt", "updatedAt", execution_name
            FROM "Deployment" WHERE azure_managed AND status IN ('QUEUED', 'IN_PROGRESS')
            ORDER BY (status = 'QUEUED'), "updatedAt", id LIMIT @limit
            """;
        await using DbCommand command = source.CreateCommand(sql);
        Add(command, "limit", limit, DbType.Int32);
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        List<Deployment> deployments = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            deployments.Add(ReadDeployment(reader));
        }

        return deployments;
    }

    public async Task<bool> TryUpdateAsync(Deployment previous, Deployment next, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE "Deployment"
            SET status = CAST(@status AS "DeployementStatus"), execution_name = @execution, "updatedAt" = @updated
            WHERE id = @id AND azure_managed AND status = CAST(@previousStatus AS "DeployementStatus")
                AND execution_name IS NOT DISTINCT FROM @previousExecution
            """;
        await using DbCommand command = source.CreateCommand(sql);
        Add(command, "id", previous.Id, DbType.String);
        Add(command, "status", next.Status.ToString(), DbType.String);
        Add(command, "execution", next.ExecutionName, DbType.String);
        Add(command, "updated", ToTimestamp(next.UpdatedAt));
        Add(command, "previousStatus", previous.Status.ToString(), DbType.String);
        Add(command, "previousExecution", previous.ExecutionName, DbType.String);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<Deployment?> FindPublishedAsync(string subDomain, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT deployment.id, deployment.project_id, deployment.status::text, deployment."createdAt",
                deployment."updatedAt", deployment.execution_name
            FROM "Deployment" AS deployment JOIN "Project" AS project ON project.id = deployment.project_id
            WHERE (project.sub_domain = @subdomain OR project.id = @subdomain)
                AND deployment.status = 'COMPLETED' AND deployment.execution_name IS NOT NULL
            ORDER BY deployment."createdAt" DESC, deployment.id DESC LIMIT 1
            """;
        await using DbCommand command = source.CreateCommand(sql);
        Add(command, "subdomain", subDomain, DbType.String);
        return await ReadOneAsync(command, cancellationToken);
    }

    private static async Task<Deployment?> ReadOneAsync(DbCommand command, CancellationToken cancellationToken)
    {
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadDeployment(reader) : null;
    }

    private static Deployment ReadDeployment(DbDataReader reader) => new(reader.GetString(0), reader.GetString(1),
        Enum.Parse<DeploymentStatus>(reader.GetString(2)), ReadTimestamp(reader, 3), ReadTimestamp(reader, 4),
        reader.IsDBNull(5) ? null : reader.GetString(5));

    // The legacy schema stores UTC values in columns without a time zone.
    private static DateTimeOffset ReadTimestamp(DbDataReader reader, int ordinal) =>
        new(DateTime.SpecifyKind(reader.GetDateTime(ordinal), DateTimeKind.Utc));

    private static DateTime ToTimestamp(DateTimeOffset utc) => DateTime.SpecifyKind(utc.UtcDateTime, DateTimeKind.Unspecified);

    private static void Add(DbCommand command, string name, object? value, DbType? type = null)
    {
        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        if (type is DbType dbType)
        {
            parameter.DbType = dbType;
        }

        command.Parameters.Add(parameter);
    }
}
