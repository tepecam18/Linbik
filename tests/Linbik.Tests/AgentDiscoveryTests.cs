using System.Net.Http.Headers;
using System.Security.Claims;
using Linbik.Core;
using Linbik.Core.Attributes;
using Linbik.Core.Identity;
using Linbik.Core.Extensions;
using Microsoft.AspNetCore.Routing;
using Linbik.Core.Services;
using Linbik.Server.Mcp;
using Linbik.Slices.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Linbik.Tests;

public class AgentDiscoveryTests
{
    [Theory]
    [InlineData(false, "https://localhost/mcp")]
    [InlineData(false, "http://localhost:4002/mcp")]
    [InlineData(true, "https://localhost/mcp")]
    public async Task DiscoversOptedInOperationsAndRunsTheirNormalPipeline(bool standalone, string audience)
    {
        var helper = new PasetoHelperService();
        var keys = helper.GenerateKeyPair();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.Configure<Core.Configuration.LinbikOptions>(o => o.PublicKey = keys.PublicKeyBase64);
        builder.Services.AddControllers().AddApplicationPart(typeof(AgentDiscoveryController).Assembly);
        builder.Services.AddLinbikMcp(audience);
        builder.Services.AddAuthentication(o => o.DefaultForbidScheme = LinbikDefaults.AgentScheme)
            .AddCookie(LinbikDefaults.ClientScheme);
        await using var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        if (standalone) app.UseLinbikStandaloneFlows();
        app.UseAuthorization();
        void MapEndpoints(IEndpointRouteBuilder routes)
        {
            routes.MapControllers();
            routes.MapPost("/api/slice", ([FromBody] DiscoveryInput request, HttpContext ctx) =>
                ctx.Features.Get<LActor.AsAgent>() != null ? request.Value : "missing actor")
                .WithName("AgentSlice").WithMetadata(new LFlowAuthorizeAttribute("Self", "Agent"))
                .AddEndpointFilter<LinbikFlowEndpointFilter>();
            routes.MapGet("/api/other", () => "other").WithName("Human").WithMetadata(new LFlowAuthorizeAttribute("Self"));
        }
        if (standalone) app.MapLinbikStandaloneEndpoints(MapEndpoints);
        else MapEndpoints(app);
        string Tool(string name) => standalone ? name + "_Agent" : name;
        app.MapLinbikMcp();
        await app.StartAsync();
        using var http = app.GetTestClient();
        Assert.Equal("anonymous", await http.GetStringAsync("/api/test/manga"));
        using var unauthorized = await http.PostAsync("/mcp", null);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        var actor = new LActor.AsAgent(Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        Claim[] claims = [new("token_type", "agent"), new("agent_id", actor.AgentId),
            new("profile_id", actor.ProfileId), new("sub", actor.UserId), new("scope", "manga.search")];
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            await helper.CreateTokenAsync(claims, keys.PrivateKeyBase64, audience, 5));
        await using var client = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new(audience),
            TransportMode = HttpTransportMode.StreamableHttp }, http));
        var tools = await client.ListToolsAsync();
        Assert.Single(tools, t => t.Name == "public_manga");
        Assert.DoesNotContain(tools, t => t.Name.StartsWith("unlisted_manga"));
        var manga = await client.CallToolAsync("public_manga");
        Assert.Equal($"{actor.UserId}/{actor.ProfileId}/{actor.AgentId}", Assert.IsType<TextContentBlock>(Assert.Single(manga.Content)).Text);
        Assert.Contains(tools, t => t.Name == Tool("lookup"));
        Assert.Contains(tools, t => t.Name == Tool("AgentSlice"));
        Assert.DoesNotContain(tools, t => t.Name.StartsWith("Human"));
        var read = await client.CallToolAsync(Tool("lookup"), new Dictionary<string, object?> { ["id"] = 42, ["suffix"] = "ok" });
        Assert.Equal("42-ok", Assert.IsType<TextContentBlock>(Assert.Single(read.Content)).Text);
        var slice = await client.CallToolAsync(Tool("AgentSlice"), new Dictionary<string, object?> { ["request"] = new { value = "bound" } });
        Assert.Equal("bound", Assert.IsType<TextContentBlock>(Assert.Single(slice.Content)).Text);
        var denied = await client.CallToolAsync(Tool("restricted"));
        Assert.True(denied.IsError);
        Assert.Contains("403", Assert.IsType<TextContentBlock>(Assert.Single(denied.Content)).Text);

        using var limitedHttp = app.GetTestClient();
        var otherScope = claims.Where(c => c.Type != "scope").Append(new Claim("scope", "manga.other")).ToArray();
        limitedHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            await helper.CreateTokenAsync(otherScope, keys.PrivateKeyBase64, audience, 5));
        await using var limitedClient = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new(audience),
            TransportMode = HttpTransportMode.StreamableHttp }, limitedHttp));
        var forbidden = await limitedClient.CallToolAsync("public_manga");
        Assert.True(forbidden.IsError);
        Assert.Contains("403", Assert.IsType<TextContentBlock>(Assert.Single(forbidden.Content)).Text);
    }
}

public sealed record DiscoveryInput(string Value);

[ApiController, LinbikAuthorize]
public class AgentCatalogController : ControllerBase
{
    [HttpGet("/api/test/manga", Name = "public_manga"), AllowAnonymous, LinbikAgent]
    public IActionResult PublicManga()
    {
        if (HttpContext.Features.Get<LActor.AsAgent>() is not { } agent) return Content("anonymous");
        if (!User.HasClaim("scope", "manga.search")) return StatusCode(403);
        return Content($"{agent.UserId}/{agent.ProfileId}/{agent.AgentId}");
    }
}

[ApiController]
public class AgentDiscoveryController : ControllerBase
{
    [HttpGet("/api/test/unlisted", Name = "unlisted_manga"), AllowAnonymous]
    public string UnlistedManga() => "unlisted";

    [HttpGet("/api/test/lookup/{id:int}", Name = "lookup"), LinbikAgentAuthorize]
    public string Lookup(int id, [FromQuery] string suffix) =>
        HttpContext.Features.Get<LActor.AsAgent>() != null ? $"{id}-{suffix}" : "missing actor";

    [HttpGet("/api/test/restricted", Name = "restricted"), LFlowAuthorize("Agent"), Authorize(Roles = "Administrator")]
    public string Restricted() => "unexpected";
}
