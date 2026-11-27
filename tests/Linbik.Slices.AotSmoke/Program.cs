using System.Text.Json.Serialization;
using Linbik.Core.Attributes;
using Linbik.Core.Responses;
using Linbik.Slices;
using Linbik.Slices.Endpoints;
using Linbik.Slices.Generated;
using Linbik.Slices.Results;
using Microsoft.AspNetCore.Routing;

var builder = WebApplication.CreateSlimBuilder(args);
builder.Services.AddLinbikSlices();
builder.Services.AddLinbikSliceExceptionHandling();
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, SmokeJsonContext.Default));

var app = builder.Build();
app.UseLinbikSliceExceptionHandling();
app.MapPost("/echo", static (Echo.Request request, ILinbikSender sender, CancellationToken ct) =>
        LinbikEndpoint.Handle<Echo.Request, Echo.Response>(request, sender, ct))
    .WithMetadata(new LFlowAuthorizeAttribute(Linbik.Core.LinbikDefaults.Flows.Self))
    .AddEndpointFilter<LinbikFlowEndpointFilter>();
app.Run();

[LinbikSlice("/echo", Method = "POST")]
[LFlow(LinbikFlow.Self)]
public static class Echo
{
    public sealed record Request(string Text) : ILinbikRequest<Response>;
    public sealed record Response(string Text);

    public sealed class Validator : ILinbikValidator<Request>
    {
        public ValueTask<LValidationResult> ValidateAsync(Request request, CancellationToken cancellationToken) =>
            LValidation.For(request).Ensure(static request => !string.IsNullOrWhiteSpace(request.Text),
                "text", "Text is required.").BuildAsync();
    }

    public sealed class Handler : ILinbikHandler<Request, Response>
    {
        public ValueTask<Result<Response>> HandleAsync(Request request, CancellationToken cancellationToken) =>
            Result.Ok(new Response(request.Text)).AsValueTask();
    }
}

[JsonSerializable(typeof(Echo.Request))]
[JsonSerializable(typeof(LBaseResponse<Echo.Response>))]
internal sealed partial class SmokeJsonContext : JsonSerializerContext;
