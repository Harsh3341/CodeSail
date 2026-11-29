using System.Text.Json.Serialization;

namespace CodeSail.Core;

public sealed record Project(
    string Id, string Name, string GithubUrl, string SubDomain, string? CustomDomain,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record Deployment(
    string Id, string ProjectId, DeploymentStatus Status, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, string? ExecutionName = null);

[JsonConverter(typeof(JsonStringEnumConverter<DeploymentStatus>))]
public enum DeploymentStatus
{
    NOT_STARTED,
    QUEUED,
    IN_PROGRESS,
    COMPLETED,
    FAILED
}

public sealed record BuildLog(
    [property: JsonPropertyName("event_id")] string EventId,
    [property: JsonPropertyName("deployment_id")] string DeploymentId,
    string Log,
    DateTimeOffset Timestamp);
