using System.ComponentModel.DataAnnotations;

namespace CodeSail.Api.DTOs;

public sealed record CreateProjectRequest(
    [Required, StringLength(120, MinimumLength = 2)] string Name,
    [Required, StringLength(200)] string GithubUrl);

public sealed record CreateDeploymentRequest([Required, StringLength(80)] string ProjectId);
