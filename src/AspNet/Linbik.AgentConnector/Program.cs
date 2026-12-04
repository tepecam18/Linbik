using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

var issuer = Environment.GetEnvironmentVariable("LINBIK_AGENT_TOKEN_URL");
var key = Environment.GetEnvironmentVariable("LINBIK_AGENT_KEY");
if (!Uri.TryCreate(issuer, UriKind.Absolute, out var tokenUrl) || tokenUrl.UserInfo.Length != 0 ||
    (tokenUrl.Scheme != "https" && !(tokenUrl.Scheme == "http" && tokenUrl.IsLoopback)) || string.IsNullOrWhiteSpace(key))
    throw new InvalidOperationException("Set LINBIK_AGENT_KEY and an HTTPS LINBIK_AGENT_TOKEN_URL (HTTP is supported on loopback).");
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = !tokenUrl.IsLoopback });
var catalog = new AgentCatalog(http, tokenUrl, key);
var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders(); // stdout carries MCP messages.
builder.Services.AddMcpServer().WithStdioServerTransport()
    .WithListToolsHandler(async (_, ct) => await catalog.List(ct))
    .WithCallToolHandler(async (request, ct) => await catalog.Call(request.Params!, ct));
await builder.Build().RunAsync();

internal sealed class AgentCatalog(HttpClient http, Uri tokenUrl, string key)
{
    private sealed record Service(Guid ServiceId, Uri McpUrl, string Description, string AccessToken, DateTimeOffset ExpiresAt);
    private sealed record Catalog(Service[] Services);
    private sealed record Response(Catalog Data);
    private readonly SemaphoreSlim gate = new(1);
    private Service[] services = [];
    private DateTimeOffset refreshAt;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (Guid Service, string Tool)> names = new();

    private async Task<Service[]> GetServices(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (DateTimeOffset.UtcNow < refreshAt) return services;
            using var request = new HttpRequestMessage(HttpMethod.Post, tokenUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            var payload = await response.Content.ReadFromJsonAsync<Response>(ct);
            services = payload?.Data.Services ?? throw new McpException("Invalid Linbik catalog.");
            refreshAt = services.Length == 0 ? DateTimeOffset.UtcNow.AddSeconds(15) : services.Min(s => s.ExpiresAt).AddSeconds(-15);
            return services;
        }
        finally { gate.Release(); }
    }

    private async Task<McpClient> Connect(Service service, CancellationToken ct)
    {
        if (service.McpUrl.Scheme is not ("https" or "http") || service.McpUrl.UserInfo.Length != 0)
            throw new McpException("Invalid service MCP URL.");
        var serviceClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        var transport = new HttpClientTransport(new HttpClientTransportOptions {
            Endpoint = service.McpUrl, AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + service.AccessToken }
        }, serviceClient, ownsHttpClient: true);
        try { return await McpClient.CreateAsync(transport, cancellationToken: ct); }
        catch { serviceClient.Dispose(); throw; }
    }

    public async Task<ListToolsResult> List(CancellationToken ct)
    {
        var tools = new List<Tool>();
        foreach (var service in await GetServices(ct))
        {
            await using var client = await Connect(service, ct);
            foreach (var remote in await client.ListToolsAsync(cancellationToken: ct))
            {
                var tool = remote.ProtocolTool;
                var original = tool.Name;
                var digest = SHA256.HashData(Encoding.UTF8.GetBytes(service.ServiceId + "/" + original));
                var alias = original[..Math.Min(original.Length, 40)] + "_" + Convert.ToHexString(digest.AsSpan(0, 10)).ToLowerInvariant();
                names[alias] = (service.ServiceId, original);
                tool.Name = alias;
                tool.Description = service.Description + "\n" + tool.Description;
                tools.Add(tool);
            }
        }
        return new ListToolsResult { Tools = tools };
    }

    public async Task<CallToolResult> Call(CallToolRequestParams request, CancellationToken ct)
    {
        if (!names.TryGetValue(request.Name, out var target))
            throw new McpException("List tools before calling a tool.");
        var service = (await GetServices(ct)).SingleOrDefault(s => s.ServiceId == target.Service)
            ?? throw new McpException("Service access has expired.");
        await using var client = await Connect(service, ct);
        return await client.CallToolAsync(new CallToolRequestParams { Name = target.Tool, Arguments = request.Arguments }, ct);
    }
}
