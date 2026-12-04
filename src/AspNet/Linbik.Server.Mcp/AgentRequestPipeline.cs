using System.Text;
using System.Text.Json;
using System.Security.Claims;
using Linbik.Core.Identity;
using Linbik.Core.Attributes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Matching;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Linbik.Server.Mcp;

// Constrain internal routing to the exact endpoint selected during discovery, even for overlapping routes.
internal sealed record AgentDispatchTarget(RouteEndpoint Endpoint, ClaimsPrincipal Principal);

// Explicit controller authentication schemes can replace User even on an anonymous action.
// Restore the authenticated MCP caller before MVC filters inspect its scopes.
internal sealed class AgentDispatchIdentityFilter : IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        var metadata = http.GetEndpoint()?.Metadata;
        if (metadata?.GetMetadata<IAllowAnonymous>() != null &&
            metadata.GetMetadata<LinbikAgentAttribute>() != null &&
            http.Features.Get<AgentDispatchTarget>() is { } dispatch &&
            http.Features.Get<LActor.AsAgent>() != null)
            http.User = dispatch.Principal;
    }
}
internal sealed class AgentEndpointPolicy : MatcherPolicy, IEndpointSelectorPolicy
{
    // Minimal API data sources may materialize distinct RouteEndpoint instances for the same named route.
    private static bool Matches(Endpoint candidate, RouteEndpoint target) =>
        ReferenceEquals(candidate, target) ||
        (candidate is RouteEndpoint route && AgentToolCatalog.IsExposed(route) &&
         route.RoutePattern.RawText == target.RoutePattern.RawText &&
         (target.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName is { } name
             ? route.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == name
             : target.Metadata.GetMetadata<ControllerActionDescriptor>() is { } action &&
               route.Metadata.GetMetadata<ControllerActionDescriptor>()?.Id == action.Id));

    public override int Order => -10000;
    public bool AppliesToEndpoints(IReadOnlyList<Endpoint> endpoints) => true;
    public Task ApplyAsync(HttpContext context, CandidateSet candidates)
    {
        if (context.Features.Get<AgentDispatchTarget>() is { } target)
            for (int i = 0; i < candidates.Count; i++)
                if (!Matches(candidates[i].Endpoint, target.Endpoint))
                    candidates.SetValidity(i, false);
        return Task.CompletedTask;
    }
}

internal sealed class AgentEndpointAddress : IEndpointAddressScheme<RouteEndpoint>
{
    public IEnumerable<Endpoint> FindEndpoints(RouteEndpoint address) => [address];
}

internal sealed class AgentRequestPipeline(IHttpContextAccessor accessor, IServiceScopeFactory scopes, LinkGenerator links) : IStartupFilter
{
    private RequestDelegate? pipeline;

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(inner => { pipeline = inner; return inner; });
        next(app);
    };

    public async Task<CallToolResult> CallAsync(AgentOperation op, IDictionary<string, JsonElement>? args, CancellationToken ct)
    {
        var outer = accessor.HttpContext ?? throw new McpException("Missing MCP request context.");
        var route = new RouteValueDictionary(op.Endpoint.RoutePattern.RequiredValues);
        var query = new QueryBuilder();
        var parameters = op.Api.ParameterDescriptions;
        if (args?.Keys.Any(k => !parameters.Any(p => p.Name == k)) == true)
            throw new McpException("Unknown tool argument.");
        await using var scope = scopes.CreateAsyncScope();
        var child = new DefaultHttpContext { RequestServices = scope.ServiceProvider, RequestAborted = ct };
        child.Features.Set(new AgentDispatchTarget(op.Endpoint, outer.User));
        var request = child.Request;
        request.Method = op.Api.HttpMethod!;
        request.Scheme = outer.Request.Scheme;
        request.Host = outer.Request.Host;
        request.PathBase = outer.Request.PathBase;
        request.Headers.Authorization = outer.Request.Headers.Authorization;
        child.Connection.RemoteIpAddress = outer.Connection.RemoteIpAddress;
        foreach (var p in parameters)
        {
            if (args == null || !args.TryGetValue(p.Name, out var value))
            {
                if (p.IsRequired) throw new McpException("Missing argument: " + p.Name);
                continue;
            }
            if (p.Source == BindingSource.Body)
            {
                var data = Encoding.UTF8.GetBytes(value.GetRawText());
                request.Body = new MemoryStream(data);
                request.ContentType = "application/json";
                request.ContentLength = data.Length;
                child.Features.Set<IHttpRequestBodyDetectionFeature>(new JsonBodyFeature());
            }
            else if (p.Source == BindingSource.Path) route[p.Name] = value.ToString();
            else if (value.ValueKind == JsonValueKind.Array)
                foreach (var item in value.EnumerateArray()) query.Add(p.Name, item.ToString());
            else if (value.ValueKind != JsonValueKind.Null) query.Add(p.Name, value.ToString());
        }
        var path = links.GetPathByAddress(op.Endpoint, route)
            ?? throw new McpException("Arguments do not match the endpoint route.");
        request.Path = PathString.FromUriComponent(path);
        request.QueryString = query.ToQueryString();
        using var response = new MemoryStream();
        child.Response.Body = response;
        // Policies on mixed-flow endpoints can read the already authenticated MCP principal.
        child.User = outer.User;
        child.Features.Set(outer.Features.Get<LActor.AsAgent>());
        try
        {
            accessor.HttpContext = child;
            await pipeline!(child);
        }
        finally { accessor.HttpContext = outer; }
        if (child.Response.StatusCode is < 200 or >= 300)
            return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = $"HTTP {child.Response.StatusCode}" }] };
        response.Position = 0;
        using var reader = new StreamReader(response);
        return new CallToolResult { Content = [new TextContentBlock { Text = await reader.ReadToEndAsync(ct) }] };
    }

    private sealed class JsonBodyFeature : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }
}
