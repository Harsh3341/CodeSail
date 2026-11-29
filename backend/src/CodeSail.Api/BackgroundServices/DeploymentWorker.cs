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
            if (age > TimeSpan.FromMinutes(3))
            {
                await FinishAsync(deployment, DeploymentStatus.FAILED, cancellationToken);
            }
            return;
        }

        if (age > TimeSpan.FromMinutes(25))
        {
            await FinishAsync(deployment, DeploymentStatus.FAILED, cancellationToken);
            return;
        }

        using CancellationTokenSource check = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        check.CancelAfter(TimeSpan.FromSeconds(15));
        DeploymentStatus status = await builds.GetStatusAsync(deployment.ExecutionName, check.Token);
        if (status == DeploymentStatus.COMPLETED && !await artifacts.HasIndexAsync(deployment.Id, check.Token))
        {
            status = DeploymentStatus.FAILED;
        }

        if (status is DeploymentStatus.COMPLETED or DeploymentStatus.FAILED)
        {
            await FinishAsync(deployment, status, cancellationToken);
        }
    }

    private async Task StartAsync(Deployment deployment, CancellationToken stoppingToken)
    {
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

        string execution;
        using CancellationTokenSource launch = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        launch.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            Uri uploadUri = await artifacts.PrepareUploadAsync(claimed.Id, launch.Token);
            execution = await builds.StartAsync(project.GithubUrl, uploadUri, launch.Token);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("Could not start build {DeploymentId} ({ErrorType}).", claimed.Id, exception.GetType().Name);
            await FinishAsync(claimed, DeploymentStatus.FAILED, stoppingToken);
            return;
        }

        await store.TryUpdateAsync(claimed, claimed with { ExecutionName = execution, UpdatedAt = clock.GetUtcNow() }, stoppingToken);
    }

    private Task<bool> FinishAsync(Deployment deployment, DeploymentStatus status, CancellationToken cancellationToken) =>
        store.TryUpdateAsync(deployment, deployment with { Status = status, UpdatedAt = clock.GetUtcNow() }, cancellationToken);
}
