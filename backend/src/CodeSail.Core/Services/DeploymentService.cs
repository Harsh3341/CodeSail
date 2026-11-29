using CodeSail.Core.Repositories;

namespace CodeSail.Core.Services;

public sealed class DeploymentService(IDeploymentStore store, TimeProvider clock)
{
    public async Task<Project> CreateProjectAsync(string name, string githubUrl, CancellationToken cancellationToken)
    {
        DateTimeOffset now = clock.GetUtcNow();
        Guid id = Guid.NewGuid();
        Project project = new(id.ToString(), name.Trim(), githubUrl.TrimEnd('/'), $"p-{id:N}", null, now, now);
        await store.AddProjectAsync(project, cancellationToken);
        return project;
    }

    public async Task<Deployment?> QueueDeploymentAsync(string projectId, CancellationToken cancellationToken)
    {
        if (await store.FindProjectAsync(projectId, cancellationToken) is null)
        {
            return null;
        }

        DateTimeOffset now = clock.GetUtcNow();
        Deployment deployment = new(Guid.NewGuid().ToString(), projectId, DeploymentStatus.QUEUED, now, now);
        await store.AddDeploymentAsync(deployment, cancellationToken);
        return deployment;
    }
}
