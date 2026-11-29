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
}
