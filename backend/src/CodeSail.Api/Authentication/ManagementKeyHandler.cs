using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace CodeSail.Api.Authentication;

public sealed class ManagementKeyHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    IConfiguration configuration, IWebHostEnvironment environment) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string AuthenticationScheme = "ManagementKey";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? key = configuration["Management:ApiKey"];
        string supplied = Request.Headers.Authorization.ToString();
        bool allowed = string.IsNullOrEmpty(key)
            ? environment.IsDevelopment()
            : supplied.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) &&
                CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(supplied[7..]), Encoding.UTF8.GetBytes(key));

        if (!allowed)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        ClaimsPrincipal principal = new(new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "CodeSail operator")], AuthenticationScheme));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, AuthenticationScheme)));
    }
}
