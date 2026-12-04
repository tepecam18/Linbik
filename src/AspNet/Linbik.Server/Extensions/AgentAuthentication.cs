using System.Security.Claims;
using System.Text.Encodings.Web;
using Linbik.Core;
using Linbik.Core.Identity;
using Linbik.Core.Configuration;
using Linbik.Core.Services;
using Linbik.Core.Services.Interfaces;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Linbik.Core.Attributes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Linbik.Server.Extensions;

public sealed class AgentAuthenticationOptions : AuthenticationSchemeOptions
{
    public string McpUrl { get; set; } = "";
}

public static class AgentAuthentication
{
    public static IServiceCollection AddLinbikAgent(this IServiceCollection services, string mcpUrl)
    {
        var uri = new Uri(mcpUrl, UriKind.Absolute);
        if (uri.Scheme is not ("https" or "http") || string.IsNullOrEmpty(uri.Host) || (uri.Query + uri.UserInfo + uri.Fragment).Length != 0)
            throw new ArgumentException("Expected a canonical HTTP or HTTPS MCP endpoint.", nameof(mcpUrl));
        services.TryAddSingleton<IPasetoHelper, PasetoHelperService>();
        services.AddAuthentication().AddScheme<AgentAuthenticationOptions, AgentAuthenticationHandler>(
            LinbikDefaults.AgentScheme, o => o.McpUrl = uri.AbsoluteUri);
        services.AddAuthorizationBuilder().AddPolicy(LinbikDefaults.AgentScheme, p =>
            p.AddAuthenticationSchemes(LinbikDefaults.AgentScheme).RequireAuthenticatedUser()
                .RequireClaim("token_type", "agent"));
        return services;
    }
}

public sealed class AgentAuthenticationHandler(IOptionsMonitor<AgentAuthenticationOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, IPasetoHelper paseto, IOptions<LinbikOptions> serviceOptions)
    : AuthenticationHandler<AgentAuthenticationOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var metadata = Context.GetEndpoint()?.Metadata;
        var explicitPolicy = metadata?.GetOrderedMetadata<IAuthorizeData>().Any(p =>
            p.Policy == LinbikDefaults.AgentScheme || p.AuthenticationSchemes?.Split(',').Any(s => s.Trim() == Scheme.Name) == true);
        if (explicitPolicy != true && metadata?.GetMetadata<LFlowAuthorizeAttribute>()?.AllowedFlows.Contains(LinbikDefaults.Flows.Agent) != true)
            return AuthenticateResult.NoResult();
        var authorization = Request.Headers.Authorization.ToString();
        if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return AuthenticateResult.NoResult();
        var token = authorization[7..].Trim();
        var key = serviceOptions.Value.PublicKey;
        if (!token.StartsWith("v4.public.", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(key) ||
            !await paseto.ValidateTokenAsync(token, key, Options.McpUrl, serviceOptions.Value.JwtIssuer))
            return AuthenticateResult.Fail("Invalid agent token.");
        var claims = paseto.GetTokenClaims(token);
        if (claims.GetValueOrDefault("token_type") != "agent" ||
            !Guid.TryParse(claims.GetValueOrDefault("sub"), out var user) ||
            !Guid.TryParse(claims.GetValueOrDefault("profile_id"), out var profile) ||
            !Guid.TryParse(claims.GetValueOrDefault("agent_id"), out var agent) ||
            (claims.GetValueOrDefault("agent_access") != "service" && string.IsNullOrWhiteSpace(claims.GetValueOrDefault("scope"))))
            return AuthenticateResult.Fail("Incomplete agent identity.");
        var identity = new ClaimsIdentity(Scheme.Name);
        foreach (var pair in claims.Where(p => p.Key != "scope")) identity.AddClaim(new Claim(pair.Key, pair.Value));
        foreach (var scope in (claims.GetValueOrDefault("scope") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
            identity.AddClaim(new Claim("scope", scope));
        Context.Features.Set(new LActor.AsAgent(user.ToString(), profile.ToString(), agent.ToString()));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}
