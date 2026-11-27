using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Linbik.Core.Identity;
using Linbik.Slices.Results;
using Microsoft.Extensions.DependencyInjection;

namespace Linbik.Slices.Pipeline;

/// <summary>
/// <see cref="ILinbikSender"/>'ın varsayılan uygulaması. İstek tipine göre
/// (validator → handler) pipeline'ını çözer ve çalıştırır. Üretilen slice kayıtları
/// tipleri derleme sırasında bağlar. Eski, elle yapılan kayıtlar JIT altında desteklenir.
/// </summary>
public sealed class LinbikSender(IServiceProvider serviceProvider) : ILinbikSender
{
    private readonly IServiceProvider _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));

    /// <inheritdoc />
    public ValueTask<Result<TResponse>> Send<TResponse>(
        ILinbikRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var requestType = request.GetType();
        if (_serviceProvider is IKeyedServiceProvider keyedServices &&
            keyedServices.GetKeyedService(typeof(RequestWrapper<TResponse>), requestType) is RequestWrapper<TResponse> wrapper)
        {
            return wrapper.Handle(request, _serviceProvider, cancellationToken);
        }

        if (!RuntimeFeature.IsDynamicCodeSupported)
            throw new InvalidOperationException($"No dispatcher is registered for {requestType.FullName} → {typeof(TResponse).FullName}. Call AddLinbikSlices() or AddLinbikDispatch<TRequest, TResponse>() before building the service provider.");

        return GetLegacyWrapper<TResponse>(requestType).Handle(request, _serviceProvider, cancellationToken);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "Legacy JIT dispatch; trimmed applications must register closed dispatchers.")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "The legacy wrapper owns its parameterless constructor, rooted below.")]
    [RequiresDynamicCode("Legacy JIT dispatch constructs the wrapper for the request type at runtime.")]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor, typeof(RequestWrapperImpl<,>))]
    private static RequestWrapper<TResponse> GetLegacyWrapper<TResponse>(Type requestType) =>
        RequestWrapper<TResponse>.Cache.GetOrAdd(
            requestType,
            static requestType =>
            {
                var wrapperType = typeof(RequestWrapperImpl<,>).MakeGenericType(requestType, typeof(TResponse));
                return (RequestWrapper<TResponse>)Activator.CreateInstance(wrapperType)!;
            });

    internal abstract class RequestWrapper<TResponse>
    {
        internal static readonly ConcurrentDictionary<Type, RequestWrapper<TResponse>> Cache = new();

        public abstract ValueTask<Result<TResponse>> Handle(
            object request, IServiceProvider serviceProvider, CancellationToken cancellationToken);
    }

    internal sealed class RequestWrapperImpl<TRequest, TResponse> : RequestWrapper<TResponse>
        where TRequest : ILinbikRequest<TResponse>
    {
        public override async ValueTask<Result<TResponse>> Handle(
            object request, IServiceProvider serviceProvider, CancellationToken cancellationToken)
        {
            var typedRequest = (TRequest)request;

            var validator = serviceProvider.GetService<ILinbikValidator<TRequest>>();
            if (validator is not null)
            {
                var actor = serviceProvider.GetRequiredService<LActor>();
                var validation = await validator.ValidateAsync(typedRequest, actor, cancellationToken);
                if (!validation.IsValid)
                {
                    var message = string.Join(" ", validation.Errors.Select(e => e.Message));
                    return Result<TResponse>.Fail(LError.Validation(message, validation.Errors));
                }
            }

            var handler = serviceProvider.GetService<ILinbikHandler<TRequest, TResponse>>()
                ?? throw new InvalidOperationException($"No ILinbikHandler<{typeof(TRequest).FullName}, {typeof(TResponse).FullName}> is registered for this request. Call builder.Services.AddLinbikSlices() before builder.Build(), or register the exact request/response handler with services.AddScoped<ILinbikHandler<TRequest, TResponse>, YourHandler>().");
            return await handler.HandleAsync(typedRequest, cancellationToken);
        }
    }
}
