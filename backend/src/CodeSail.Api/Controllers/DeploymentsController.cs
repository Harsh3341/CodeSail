using CodeSail.Api.DTOs;
using CodeSail.Api.Services;
using CodeSail.Core;
using CodeSail.Core.Repositories;
using CodeSail.Core.Services;
using Microsoft.AspNetCore.Mvc;

namespace CodeSail.Api.Controllers;

[ApiController]
public sealed class DeploymentsController(DeploymentService service, IDeploymentStore store, IBuildLogs buildLogs) : ControllerBase
{
    [HttpPost("/project")]
    public async Task<IActionResult> CreateProject(CreateProjectRequest request, CancellationToken cancellationToken)
    {
        if (request.Name.Trim().Length < 2)
        {
            ModelState.AddModelError("name", "Enter a project name of at least two characters.");
        }

        if (!GithubRepository.IsValid(request.GithubUrl))
        {
            ModelState.AddModelError("githubUrl", "Enter an HTTPS GitHub repository URL.");
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        Project project = await service.CreateProjectAsync(request.Name, request.GithubUrl, cancellationToken);
        return Ok(new { status = "success", data = new { project } });
    }

    [HttpPost("/deploy")]
    public async Task<IActionResult> Deploy(CreateDeploymentRequest request, CancellationToken cancellationToken)
    {
        Deployment? deployment = await service.QueueDeploymentAsync(request.ProjectId, cancellationToken);
        return deployment is null
            ? NotFound(new { error = "Project not found" })
            : Ok(new { status = "queued", data = new { deploymentId = deployment.Id } });
    }

    [HttpGet("/deploy/{id}")]
    public async Task<IActionResult> GetDeployment(string id, CancellationToken cancellationToken)
    {
        Deployment? deployment = await store.FindDeploymentAsync(id, cancellationToken);
        return deployment is null ? NotFound() : Ok(new { data = new { deployment } });
    }

    [HttpGet("/logs/{id}")]
    public async Task<IActionResult> GetLogs(string id, CancellationToken cancellationToken)
    {
        Deployment? deployment = await store.FindDeploymentAsync(id, cancellationToken);
        return deployment is null ? NotFound() : Ok(new { logs = await buildLogs.ReadAsync(deployment, cancellationToken) });
    }
}
