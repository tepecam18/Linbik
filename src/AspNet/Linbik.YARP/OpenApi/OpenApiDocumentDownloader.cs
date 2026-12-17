using System.Net.Http.Headers;
using Linbik.YARP.Interfaces;
using Microsoft.Extensions.Logging;

namespace Linbik.YARP.OpenApi;

internal static class OpenApiDocumentDownloader
{
    internal static async Task<HttpResponseMessage> DownloadAsync(
        HttpClient client, string url, string package, IApplicationTokenProvider? tokens,
        ILogger logger, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (tokens is not null)
        {
            string? token = null;
            try
            {
                var integration = await tokens.GetApplicationIntegrationAsync(package, cancellationToken);
                token = integration?.Token;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Could not obtain an Application token for {Package} while fetching {DocumentUrl}", package, url);
            }

            if (!string.IsNullOrWhiteSpace(token))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            else
                logger.LogInformation("Fetching OpenAPI document {DocumentUrl} for {Package} without an Application token", url, package);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await client.SendAsync(request, cancellationToken);
    }
}
