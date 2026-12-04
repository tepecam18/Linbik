using Linbik.Core.Identity;
using Linbik.Core.Models;
using Linbik.Slices.Endpoints;
using Linbik.Slices.Pipeline;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Linbik.Slices;

/// <summary>
/// Slice altyapısının çekirdek DI kayıtları. Source generator'ın ürettiği
/// <c>AddLinbikSlices</c>, önce bu metodu çağırır, sonra slice handler/validator
/// kayıtlarını ekler.
/// </summary>
public static class LinbikSlicesServiceCollectionExtensions
{
    /// <summary>
    /// <see cref="ILinbikSender"/>'ı (scoped) kaydeder. Slice handler ve validator
    /// kayıtları source generator tarafından ayrıca eklenir.
    /// </summary>
    public static IServiceCollection AddLinbikSender(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddScoped<ILinbikSender, LinbikSender>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, LinbikSliceStartupValidator>());
        services.AddOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>().PostConfigure(LinbikJson.AddErrorMetadata);

        // İstek başına bir kez çözülen çağıran kimliği (Linbik-* header'larından). Servis kendi
        // AddHttpContextAccessor()'ını çağırmayı unutsa bile TryAdd sayesinde burada garanti edilir.
        services.TryAddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        services.TryAddScoped(sp =>
        {
            var httpContext = sp.GetRequiredService<IHttpContextAccessor>().HttpContext;
            if (httpContext?.Features.Get<LActor.AsAgent>() is { } agent) return (LActor)agent;
            var gatewayCtx = httpContext is not null ? LGatewayAuthContext.FromRequest(httpContext.Request) : new LGatewayAuthContext();
            return LActor.FromGatewayContext(gatewayCtx);
        });

        // Dar arayüzler: yalnızca ilgili flow'un garanti ettiği slice'larda (ör. [LFlow(Application)])
        // enjekte edilmeli. Yanlış flow'da enjekte edilirse (ör. [LFlowPublic]'te IAppBearingActor)
        // ilk istekte açık bir InvalidOperationException fırlatır — sessiz null yerine erken/net hata.
        services.TryAddScoped(sp => sp.GetRequiredService<LActor>() as IUserBearingActor
            ?? throw new InvalidOperationException(
                "IUserBearingActor yalnızca Self/Delegated/Agent akışlarında kullanılabilir; bu slice'ın [LFlow] deklarasyonunu kontrol edin."));
        services.TryAddScoped(sp => sp.GetRequiredService<LActor>() as IAppBearingActor
            ?? throw new InvalidOperationException(
                "IAppBearingActor yalnızca Delegated/Application akışlarında kullanılabilir; bu slice'ın [LFlow] deklarasyonunu kontrol edin."));

        return services;
    }

    /// <summary>
    /// Registers a closed request/response dispatcher without reflection. Register the
    /// handler and optional validator separately and call <see cref="AddLinbikSender"/>.
    /// Generated <c>AddLinbikSlices</c> registrations call this automatically.
    /// </summary>
    public static IServiceCollection AddLinbikDispatch<TRequest, TResponse>(this IServiceCollection services)
        where TRequest : ILinbikRequest<TResponse>
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddKeyedSingleton<LinbikSender.RequestWrapper<TResponse>>(
            typeof(TRequest), static (_, _) => new LinbikSender.RequestWrapperImpl<TRequest, TResponse>());
        return services;
    }

    /// <summary>
    /// JSON gövde bağlama hatalarını (<see cref="LinbikJsonExceptionHandler"/>) standart
    /// <c>LBaseResponse</c> sözleşmesine çeviren global exception handler'ı kaydeder.
    /// <c>app.UseExceptionHandler()</c> ile birlikte kullanılmalı (Program.cs'de erken).
    /// </summary>
    public static IServiceCollection AddLinbikSliceExceptionHandling(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddExceptionHandler<LinbikJsonExceptionHandler>();
        services.AddOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>().PostConfigure(LinbikJson.AddErrorMetadata);
        services.AddProblemDetails();
        return services;
    }

    /// <summary>
    /// <see cref="AddLinbikSliceExceptionHandling"/> ile kaydedilen handler'ı pipeline'a
    /// bağlar. Routing'ten ÖNCE, olabildiğince erken çağrılmalı.
    /// </summary>
    public static IApplicationBuilder UseLinbikSliceExceptionHandling(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseExceptionHandler();
        return app;
    }
}

