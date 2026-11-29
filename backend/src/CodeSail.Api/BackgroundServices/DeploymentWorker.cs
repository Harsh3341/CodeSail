using CodeSail.Api.Services;
using CodeSail.Core;
using CodeSail.Core.Repositories;
using CodeSail.Core.Services;

namespace CodeSail.Api.BackgroundServices;

public sealed class DeploymentWorker(IDeploymentStore store, ContainerAppsBuilds builds, BlobArtifacts artifacts,
    TimeProvider clock, ILogger<DeploymentWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(5), clock);
        do
        {
            try
            {
                IReadOnlyList<Deployment> pending = await store.ListActiveAsync(100, stoppingToken);
                foreach (Deployment deployment in pending)
                {
                    try
                    {
                        await ProcessAsync(deployment, stoppingToken);
                    }
                    catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                    {
                        logger.LogWarning("Could not reconcile deployment {DeploymentId} ({ErrorType}).",
                            deployment.Id, exception.GetType().Name);
                    }
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("Could not read the deployment queue ({ErrorType}).", exception.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task ProcessAsync(Deployment deployment, CancellationToken cancellationToken)
    {
        if (deployment.Status == DeploymentStatus.QUEUED)
        {
            await StartAsync(deployment, cancellationToken);
            return;
        }

        TimeSpan age = clock.GetUtcNow() - deployment.UpdatedAt;
        if (deployment.ExecutionName is null)
        {
            await RecoverLaunchAsync(deployment, age, cancellationToken);
            return;
        }

        using CancellationTokenSource check = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        check.CancelAfter(TimeSpan.FromSeconds(15));
        DeploymentStatus status = await builds.GetStatusAsync(deployment.ExecutionName, check.Token);
        if (status == DeploymentStatus.COMPLETED && !await artifacts.HasIndexAsync(deployment.Id, check.Token))
        {
            status = DeploymentStatus.FAILED;
        }

        if (status == DeploymentStatus.IN_PROGRESS && age > TimeSpan.FromMinutes(25))
        {
            status = DeploymentStatus.FAILED;
        }

        if (status is DeploymentStatus.COMPLETED or DeploymentStatus.FAILED)
        {
            await FinishAsync(deployment, status, cancellationToken);
        }
    }

    private async Task RecoverLaunchAsync(Deployment deployment, TimeSpan age, CancellationToken cancellationToken)
    {
        // Give the original launch time to finish before looking for its execution in Azure.
        if (age < TimeSpan.FromMinutes(3))
        {
            return;
        }

        using CancellationTokenSource lookup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lookup.CancelAfter(TimeSpan.FromSeconds(20));
        string? execution = await builds.FindExecutionAsync(deployment.Id, deployment.UpdatedAt, lookup.Token);
        if (execution is not null)
        {
            await SaveExecutionAsync(deployment, execution, cancellationToken);
        }
        else if (age > TimeSpan.FromMinutes(5))
        {
            await FinishAsync(deployment, DeploymentStatus.FAILED, cancellationToken);
        }
    }

    private async Task StartAsync(Deployment deployment, CancellationToken stoppingToken)
    {
        // Claim the row before calling Azure so overlapping app revisions cannot launch the same build.
        Deployment claimed = deployment with { Status = DeploymentStatus.IN_PROGRESS, UpdatedAt = clock.GetUtcNow() };
        if (!await store.TryUpdateAsync(deployment, claimed, stoppingToken))
        {
            return;
        }

        Project? project = await store.FindProjectAsync(claimed.ProjectId, stoppingToken);
        if (project is null || !GithubRepository.IsValid(project.GithubUrl))
        {
            await FinishAsync(claimed, DeploymentStatus.FAILED, stoppingToken);
            return;
        }

        Uri uploadUri;
        using CancellationTokenSource launch = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        launch.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            uploadUri = await artifacts.PrepareUploadAsync(claimed.Id, launch.Token);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("Could not stage artifacts for {DeploymentId} ({ErrorType}).", claimed.Id, exception.GetType().Name);
            await FinishAsync(claimed, DeploymentStatus.FAILED, stoppingToken);
            return;
        }

        string execution;
        try
        {
            execution = await builds.StartAsync(claimed.Id, project.GithubUrl, uploadUri, launch.Token);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("Could not confirm build launch for {DeploymentId} ({ErrorType}).", claimed.Id, exception.GetType().Name);
            return;
        }

        await SaveExecutionAsync(claimed, execution, stoppingToken);
    }

    private Task<bool> SaveExecutionAsync(Deployment deployment, string execution, CancellationToken cancellationToken) =>
        store.TryUpdateAsync(deployment, deployment with { ExecutionName = execution, UpdatedAt = clock.GetUtcNow() }, cancellationToken);

    private Task<bool> FinishAsync(Deployment deployment, DeploymentStatus status, CancellationToken cancellationToken) =>
        store.TryUpdateAsync(deployment, deployment with { Status = status, UpdatedAt = clock.GetUtcNow() }, cancellationToken);
}
