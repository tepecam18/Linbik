using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.RegularExpressions;
using Linbik.Core;
using Linbik.Core.Attributes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace Linbik.Server.Mcp;

internal sealed record AgentOperation(RouteEndpoint Endpoint, ApiDescription Api, Tool Tool);

internal sealed class AgentToolCatalog(EndpointDataSource source, IApiDescriptionGroupCollectionProvider descriptions,
    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> httpJson, IOptions<Microsoft.AspNetCore.Mvc.JsonOptions> mvcJson)
{
    private readonly object gate = new();
    private ApiDescriptionGroupCollection? cachedGroups;
    private List<AgentOperation> operations = [];

    internal static bool IsExposed(RouteEndpoint endpoint)
    {
        var metadata = endpoint.Metadata;
        if (metadata.GetMetadata<Linbik.Core.Extensions.LinbikStandaloneRoute>() is { Flow: not LinbikDefaults.Flows.Agent })
            return false;
        if (metadata.GetMetadata<LinbikAgentAttribute>() != null) return true;
        return metadata.GetMetadata<IAllowAnonymous>() == null &&
            (metadata.GetMetadata<LinbikAgentAuthorizeAttribute>() != null ||
             metadata.GetMetadata<LFlowAuthorizeAttribute>()?.AllowedFlows.Contains(LinbikDefaults.Flows.Agent) == true);
    }

    public IReadOnlyList<AgentOperation> Operations()
    {
        lock (gate)
        {
            var groups = descriptions.ApiDescriptionGroups;
            if (ReferenceEquals(groups, cachedGroups)) return operations;
            var apis = groups.Items.SelectMany(g => g.Items).ToArray();
            var found = new List<AgentOperation>();
            foreach (var endpoint in source.Endpoints.OfType<RouteEndpoint>())
            {
                var meta = endpoint.Metadata;
                if (!IsExposed(endpoint)) continue;

                var controller = meta.GetMetadata<ControllerActionDescriptor>();
                var method = meta.GetMetadata<MethodInfo>();
                foreach (var api in apis.Where(a => controller != null
                    ? a.ActionDescriptor.Id == controller.Id
                    : method != null && a.ActionDescriptor.EndpointMetadata.Contains(method) &&
                      meta.GetMetadata<IHttpMethodMetadata>() is { } verbs && a.ActionDescriptor.EndpointMetadata.Contains(verbs) &&
                      a.ActionDescriptor.EndpointMetadata.OfType<Linbik.Core.Extensions.LinbikStandaloneRoute>().LastOrDefault()
                          == meta.GetMetadata<Linbik.Core.Extensions.LinbikStandaloneRoute>()))
                {
                    if (api.HttpMethod == null || api.ParameterDescriptions.Any(p =>
                        p.Source != BindingSource.Path && p.Source != BindingSource.Query && p.Source != BindingSource.Body))
                        continue;
                    var name = meta.GetMetadata<IEndpointNameMetadata>()?.EndpointName ??
                        (controller != null ? controller.ControllerName + "_" + controller.ActionName : endpoint.DisplayName!);
                    name = Regex.Replace(name, "[^a-zA-Z0-9_.-]", "_");
                    var tool = new Tool
                    {
                        Name = name,
                        Description = meta.GetMetadata<IEndpointDescriptionMetadata>()?.Description ??
                            meta.GetMetadata<IEndpointSummaryMetadata>()?.Summary ?? name,
                        InputSchema = Schema(api, controller == null ? httpJson.Value.SerializerOptions : mvcJson.Value.JsonSerializerOptions)
                    };
                    found.Add(new(endpoint, api, tool));
                }
            }
            if (found.GroupBy(o => o.Tool.Name).FirstOrDefault(g => g.Count() > 1) is { } conflict)
                throw new InvalidOperationException($"Duplicate Agent tool '{conflict.Key}'. Assign unique endpoint names.");
            operations = found;
            cachedGroups = groups;
            return found;
        }
    }

    private static JsonElement Schema(ApiDescription api, JsonSerializerOptions options)
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (var p in api.ParameterDescriptions)
        {
            var property = p.Name.Replace("~", "~0").Replace("/", "~1");
            var schema = options.GetJsonSchemaAsNode(p.Type, new JsonSchemaExporterOptions
            {
                TransformSchemaNode = (_, node) =>
                {
                    if (node is JsonObject obj && obj["$ref"]?.GetValue<string>() is { } reference && reference.StartsWith('#'))
                        obj["$ref"] = "#/properties/" + property + reference[1..];
                    return node;
                }
            });
            properties.Add(p.Name, schema);
            if (p.IsRequired) required.Add(p.Name);
        }
        return JsonSerializer.SerializeToElement(new JsonObject { ["type"] = "object", ["properties"] = properties,
            ["required"] = required, ["additionalProperties"] = false });
    }
}
