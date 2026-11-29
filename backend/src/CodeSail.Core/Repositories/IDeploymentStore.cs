namespace CodeSail.Core.Repositories;

public interface IDeploymentStore
{
    Task AddProjectAsync(Project project, CancellationToken cancellationToken);
    Task<Project?> FindProjectAsync(string id, CancellationToken cancellationToken);
    Task AddDeploymentAsync(Deployment deployment, CancellationToken cancellationToken);
    Task<Deployment?> FindDeploymentAsync(string id, CancellationToken cancellationToken);
    Task<IReadOnlyList<Deployment>> ListActiveAsync(int limit, CancellationToken cancellationToken);
    Task<bool> TryUpdateAsync(Deployment previous, Deployment next, CancellationToken cancellationToken);
    Task<Deployment?> FindPublishedAsync(string subDomain, CancellationToken cancellationToken);
}
