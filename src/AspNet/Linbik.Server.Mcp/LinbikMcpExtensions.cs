using Linbik.Core;
using Linbik.Server.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace Linbik.Server.Mcp;

public static class LinbikMcpExtensions
{
    public static IServiceCollection AddLinbikMcp(this IServiceCollection services, string mcpUrl)
    {
        services.AddLinbikAgent(mcpUrl);
        services.AddEndpointsApiExplorer();
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(o =>
            o.Filters.Add<AgentDispatchIdentityFilter>(int.MinValue));
        services.AddHttpContextAccessor();
        services.AddSingleton<AgentRequestPipeline>();
        services.AddSingleton<IStartupFilter>(sp => sp.GetRequiredService<AgentRequestPipeline>());
        services.AddSingleton<MatcherPolicy, AgentEndpointPolicy>();
        services.AddSingleton<IEndpointAddressScheme<RouteEndpoint>, AgentEndpointAddress>();
        services.AddSingleton<AgentToolCatalog>();
        services.AddMcpServer().WithHttpTransport(o => o.Stateless = true)
            .WithListToolsHandler((request, _) => ValueTask.FromResult(new ListToolsResult
            {
                Tools = request.Services!.GetRequiredService<AgentToolCatalog>().Operations()
                    .Select(operation => operation.Tool).ToList()
            }))
            .WithCallToolHandler(async (request, ct) =>
            {
                var services = request.Services!;
                var operation = services.GetRequiredService<AgentToolCatalog>().Operations()
                    .SingleOrDefault(op => op.Tool.Name == request.Params?.Name)
                    ?? throw new ModelContextProtocol.McpException("Unknown Agent tool.");
                return await services.GetRequiredService<AgentRequestPipeline>()
                    .CallAsync(operation, request.Params!.Arguments, ct);
            });
        return services;
    }

    public static IEndpointConventionBuilder MapLinbikMcp(this IEndpointRouteBuilder endpoints)
    {
        var options = endpoints.ServiceProvider.GetRequiredService<IOptionsMonitor<AgentAuthenticationOptions>>();
        var path = new Uri(options.Get(LinbikDefaults.AgentScheme).McpUrl).AbsolutePath;
        return endpoints.MapMcp(path).RequireAuthorization(LinbikDefaults.AgentScheme);
    }
}
