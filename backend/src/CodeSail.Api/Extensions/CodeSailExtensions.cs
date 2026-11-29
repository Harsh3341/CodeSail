using CodeSail.Api.Authentication;
using CodeSail.Api.Endpoints;
using CodeSail.Api.Repositories;
using CodeSail.Api.Services;
using CodeSail.Core.Repositories;
using CodeSail.Core.Services;
using Microsoft.AspNetCore.Authentication;

namespace CodeSail.Api.Extensions;

public static class CodeSailExtensions
{
    public static void AddCodeSail(this WebApplicationBuilder builder)
    {
        bool preview = IsPreview(builder.Configuration);
        bool azure = !string.IsNullOrWhiteSpace(builder.Configuration["Azure:StorageEndpoint"]);
        if (preview && (!azure || Uri.CheckHostName(builder.Configuration["Preview:BaseDomain"]) != UriHostNameType.Dns))
        {
            throw new InvalidOperationException("Preview hosting requires Azure storage and Preview:BaseDomain.");
        }

        if (!preview && !builder.Environment.IsDevelopment() && (builder.Configuration["Management:ApiKey"]?.Length ?? 0) < 32)
        {
            throw new InvalidOperationException("Management:ApiKey must be at least 32 characters outside Development.");
        }

        builder.Services.AddAuthentication(ManagementKeyHandler.AuthenticationScheme)
            .AddScheme<AuthenticationSchemeOptions, ManagementKeyHandler>(ManagementKeyHandler.AuthenticationScheme, null);
        builder.Services.AddAuthorization();
        builder.Services.AddControllers();
        builder.Services.AddProblemDetails();
        builder.Services.AddHealthChecks();
        builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
            .WithOrigins("http://localhost:3000")
            .AllowAnyHeader()
            .AllowAnyMethod()));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IDeploymentStore, InMemoryDeploymentStore>();
        builder.Services.AddScoped<DeploymentService>();
        if (azure)
        {
            builder.Services.AddAzureServices(builder.Configuration, preview);
        }
        else
        {
            builder.Services.AddSingleton<IBuildLogs, EmptyBuildLogs>();
        }
    }

    public static void UseCodeSail(this WebApplication app)
    {
        app.UseExceptionHandler();
        app.UseCors();
        app.MapHealthChecks("/health");
        if (IsPreview(app.Configuration))
        {
            app.MapPreviews();
        }
        else
        {
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers().RequireAuthorization();
        }
    }

    private static bool IsPreview(IConfiguration configuration) =>
        string.Equals(configuration["Hosting:Role"], "Preview", StringComparison.OrdinalIgnoreCase);
}
