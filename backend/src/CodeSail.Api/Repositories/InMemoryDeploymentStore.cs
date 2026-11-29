using System.Collections.Concurrent;
using CodeSail.Core;
using CodeSail.Core.Repositories;

namespace CodeSail.Api.Repositories;

public sealed class InMemoryDeploymentStore : IDeploymentStore
{
    private readonly ConcurrentDictionary<string, Project> projects = new();
    private readonly ConcurrentDictionary<string, Deployment> deployments = new();

    public Task AddProjectAsync(Project project, CancellationToken cancellationToken)
    {
        if (!projects.TryAdd(project.Id, project))
        {
            throw new InvalidOperationException("Project already exists.");
        }

        return Task.CompletedTask;
    }

    public Task<Project?> FindProjectAsync(string id, CancellationToken cancellationToken) =>
        Task.FromResult(projects.GetValueOrDefault(id));

    public Task AddDeploymentAsync(Deployment deployment, CancellationToken cancellationToken)
    {
        if (!deployments.TryAdd(deployment.Id, deployment))
        {
            throw new InvalidOperationException("Deployment already exists.");
        }

        return Task.CompletedTask;
    }

    public Task<Deployment?> FindDeploymentAsync(string id, CancellationToken cancellationToken) =>
        Task.FromResult(deployments.GetValueOrDefault(id));

    public Task<IReadOnlyList<Deployment>> ListActiveAsync(int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Deployment>>(deployments.Values
            .Where(deployment => deployment.Status is DeploymentStatus.QUEUED or DeploymentStatus.IN_PROGRESS)
            .OrderBy(deployment => deployment.Status == DeploymentStatus.QUEUED)
            .ThenBy(deployment => deployment.UpdatedAt).Take(limit).ToArray());

    public Task<bool> TryUpdateAsync(Deployment previous, Deployment next, CancellationToken cancellationToken) =>
        Task.FromResult(deployments.TryUpdate(previous.Id, next, previous));

    public Task<Deployment?> FindPublishedAsync(string subDomain, CancellationToken cancellationToken) =>
        Task.FromResult(deployments.Values
            .Where(deployment => deployment.Status == DeploymentStatus.COMPLETED && deployment.ExecutionName is not null &&
                projects.TryGetValue(deployment.ProjectId, out Project? project) &&
                (project.SubDomain == subDomain || project.Id == subDomain))
            .OrderByDescending(deployment => deployment.CreatedAt).ThenByDescending(deployment => deployment.Id)
            .FirstOrDefault());
}
