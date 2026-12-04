using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Linbik.Core;
using Linbik.Core.Services;
using Linbik.Server.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Linbik.Tests;

public class AgentAuthenticationTests
{
    [Fact]
    public async Task OnlyExplicitAgentEndpointAcceptsMatchingServiceIdentityAndScope()
    {
        var paseto = new PasetoHelperService();
        var keys = paseto.GenerateKeyPair();
        const string audience = "https://crm.example/mcp";
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.Configure<Linbik.Core.Configuration.LinbikOptions>(o => o.PublicKey = keys.PublicKeyBase64);
        builder.Services.AddLinbikAgent(audience);
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/mcp", () => "OK").RequireAuthorization(LinbikDefaults.AgentScheme)
            .RequireAuthorization(p => p.RequireClaim("scope", "crm.read"));
        app.MapGet("/human", () => "OK").RequireAuthorization();
        await app.StartAsync();
        using var client = app.GetTestClient();

        async Task<HttpStatusCode> Call(string path, string type, string scope, string resource, string secret, int lifetime = 5)
        {
            Claim[] claims = [new("token_type", type), new("agent_id", Guid.NewGuid().ToString()),
                new("profile_id", Guid.NewGuid().ToString()), new("sub", Guid.NewGuid().ToString()), new("scope", scope)];
            var token = await paseto.CreateTokenAsync(claims, secret, resource, lifetime);
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var result = await client.SendAsync(request);
            return result.StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await Call("/mcp", "agent", "crm.read", audience, keys.PrivateKeyBase64));
        Assert.Equal(HttpStatusCode.Forbidden, await Call("/mcp", "agent", "crm.write", audience, keys.PrivateKeyBase64));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call("/human", "agent", "crm.read", audience, keys.PrivateKeyBase64));
        foreach (var type in new[] { "self", "delegated", "apps" })
            Assert.Equal(HttpStatusCode.Unauthorized, await Call("/mcp", type, "crm.read", audience, keys.PrivateKeyBase64));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call("/mcp", "agent", "crm.read", "https://other.example/mcp", keys.PrivateKeyBase64));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call("/mcp", "agent", "crm.read", audience, paseto.GenerateKeyPair().PrivateKeyBase64));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call("/mcp", "agent", "crm.read", audience, keys.PrivateKeyBase64, -10));
    }
}
