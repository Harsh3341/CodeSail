using CodeSail.Core;

namespace CodeSail.Api.Services;

public interface IBuildLogs
{
    Task<IReadOnlyList<BuildLog>> ReadAsync(Deployment deployment, CancellationToken cancellationToken);
}

internal sealed class EmptyBuildLogs : IBuildLogs
{
    public Task<IReadOnlyList<BuildLog>> ReadAsync(Deployment deployment, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BuildLog>>([]);
}
