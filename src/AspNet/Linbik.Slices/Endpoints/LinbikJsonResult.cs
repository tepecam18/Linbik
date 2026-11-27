using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Linbik.Core.Responses;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Linbik.Slices.Endpoints;

internal sealed class LinbikJsonResult<T>(LBaseResponse<T> value, int statusCode)
    : IResult, IStatusCodeHttpResult, IValueHttpResult, IValueHttpResult<LBaseResponse<T>> where T : class
{
    public int? StatusCode => statusCode;
    public LBaseResponse<T> Value => value;
    object IValueHttpResult.Value => Value;

    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        httpContext.Response.StatusCode = statusCode;
        return LinbikJson.WriteAsync(httpContext, value);
    }
}

internal static class LinbikJson
{
    private static readonly JsonOptions DefaultOptions = new();

    internal static Task WriteAsync<T>(HttpContext context, LBaseResponse<T> value, CancellationToken cancellationToken = default)
        where T : class
    {
        var options = context.RequestServices?.GetService<IOptions<JsonOptions>>()?.Value ?? DefaultOptions;
        var typeInfo = (JsonTypeInfo<LBaseResponse<T>>)options.SerializerOptions.GetTypeInfo(typeof(LBaseResponse<T>));
        return context.Response.WriteAsJsonAsync(value, typeInfo, cancellationToken: cancellationToken);
    }

    internal static void AddErrorMetadata(JsonOptions options)
    {
        var chain = options.SerializerOptions.TypeInfoResolverChain;
        if (!chain.Contains(LinbikErrorJsonContext.Default))
            chain.Add(LinbikErrorJsonContext.Default);
    }
}

[JsonSerializable(typeof(LBaseResponse<object>))]
internal sealed partial class LinbikErrorJsonContext : JsonSerializerContext;
