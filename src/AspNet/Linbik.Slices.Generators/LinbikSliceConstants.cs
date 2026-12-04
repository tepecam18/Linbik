using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Linbik.Slices.Generators;

/// <summary>
/// Generator/analyzer için ortak metadata adları ve tanılama tanımları.
/// </summary>
internal static class LinbikSliceConstants
{
    public const string SliceAttribute = "Linbik.Slices.LinbikSliceAttribute";
    public const string FlowAttribute = "Linbik.Slices.LFlowAttribute";
    public const string FlowPublicAttribute = "Linbik.Slices.LFlowPublicAttribute";
    public const string AuthorizeFlowAttribute = "Linbik.Slices.LAuthorizeFlowAttribute";

    public const string RequestInterface = "Linbik.Slices.ILinbikRequest`1";
    public const string HandlerInterface = "Linbik.Slices.ILinbikHandler`2";
    public const string ValidatorInterface = "Linbik.Slices.ILinbikValidator`1";

    public const string GeneratedNamespace = "Linbik.Slices.Generated";

    private const string HelpBase = "https://github.com/tepecam18/linbik/blob/main/src/AspNet/Linbik.Slices/README.md#";

    public static readonly DiagnosticDescriptor MissingFlow = new(
        id: "LINBIK001",
        title: "Slice akış (flow) deklarasyonu eksik",
        messageFormat: "'{0}' [LinbikSlice] taşıyor ama [LFlow], [LFlowPublic] veya [LAuthorizeFlow] yok. Deny-by-default: erişilen akışları açıkça bildirin. Örn. herkese açık için [LFlowPublic], Gateway arkasında [LFlow(LinbikFlow.Self)], doğrudan kimlik doğrulama için [LAuthorizeFlow(LinbikFlow.Self)].",
        category: "Linbik.Slices",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        helpLinkUri: HelpBase + "linbik001",
        description: "Her slice, hangi yetkilendirme akışlarına açık olduğunu açıkça deklare etmelidir. Unutulan attribute kazara public endpoint açmasın diye derleme kırılır.");

    public static readonly DiagnosticDescriptor MissingRequestOrHandler = new(
        id: "LINBIK002",
        title: "Slice Request veya Handler eksik",
        messageFormat: "'{0}' [LinbikSlice] taşıyor ama iç içe bir Request (ILinbikRequest<>) ve/veya Handler (ILinbikHandler<,>) bulunamadı. Slice sınıfının içine 'public sealed record Request : ILinbikRequest<Response>' ve 'public sealed class Handler : ILinbikHandler<Request, Response>' ekleyin.",
        category: "Linbik.Slices",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        helpLinkUri: HelpBase + "linbik002",
        description: "Bir slice; ILinbikRequest<TResponse> uygulayan bir Request ve ILinbikHandler<TRequest,TResponse> uygulayan bir Handler içermelidir.");

    public static readonly DiagnosticDescriptor NoSlicesFound = new(
        id: "LINBIK003",
        title: "Hiç [LinbikSlice] bulunamadı",
        messageFormat: "'{0}' projesinde [LinbikSlice] ile işaretlenmiş hiçbir tip yok; bu yüzden AddLinbikSlices/MapLinbikSlices üretilmedi. Bir slice ekleyin ya da bu metotların çağrılarını kaldırın.",
        category: "Linbik.Slices",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        helpLinkUri: HelpBase + "linbik003",
        description: "Registry, geçerli slice yokken kasıtlı olarak üretilmez (aksi halde slice içermeyen projeler boş bir registry üretip gerçek slice'ları olan tüketici projedeki registry'yi gölgeler). Bu uyarı olmadan hata, 'IServiceCollection AddLinbikSlices içermiyor' gibi kafa karıştırıcı bir CS hatası olarak görünür.");

    public static readonly DiagnosticDescriptor ConflictingFlowDeclaration = new(
        id: "LINBIK004",
        title: "Birden fazla akış deklarasyonu",
        messageFormat: "'{0}' [LFlow], [LFlowPublic] ve [LAuthorizeFlow] attribute'larından birden fazlasını taşıyor. Bunlardan yalnızca birini bırakıp diğerlerini kaldırın.",
        category: "Linbik.Slices",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        helpLinkUri: HelpBase + "linbik004",
        description: "[LFlow] Linbik-Flow header'ına (Gateway) güvenir; [LAuthorizeFlow] gerçek authentication scheme'ini doğrular; [LFlowPublic] hiç kontrol yapmaz. Aynı slice'ta ikisi birden hangi mekanizmanın geçerli olduğunu belirsizleştirir.");

    public static readonly DiagnosticDescriptor UnsupportedMethod = new(
        "LINBIK005", "Unsupported slice HTTP method",
        "Slice '{0}' uses Method = '{1}', which cannot be mapped. Use GET, HEAD, DELETE, POST, PUT or PATCH; for example [LinbikSlice(\"/api/orders\", Method = \"POST\")]. No POST fallback is generated.",
        "Linbik.Slices", DiagnosticSeverity.Error, true, helpLinkUri: HelpBase + "linbik005");

    public static readonly DiagnosticDescriptor IgnoredBodyBinding = new(
        "LINBIK006", "Property binding attribute is ignored on a JSON body",
        "Slice '{0}' uses {1}: Request is bound as one JSON body, so [{2}] on '{3}' does not bind that property from another source. Remove the attribute and read route/header/query values through IHttpContextAccessor.HttpContext.Request (for example Request.RouteValues[\"id\"]), keeping the body contract separate.",
        "Linbik.Slices", DiagnosticSeverity.Warning, true, helpLinkUri: HelpBase + "linbik006");

    public static readonly DiagnosticDescriptor InvalidFlow = new(
        "LINBIK007", "Unknown slice flow",
        "Slice '{0}' declares unknown flow value '{1}'. Use LinbikFlow.Self, LinbikFlow.Delegated, LinbikFlow.Application or LinbikFlow.Agent; for example [LAuthorizeFlow(LinbikFlow.Self)]. Use [LFlowPublic] for anonymous access.",
        "Linbik.Slices", DiagnosticSeverity.Error, true, helpLinkUri: HelpBase + "linbik007");

    public static bool IsSupportedMethod(string? method) =>
        method is not null && (method.ToUpperInvariant() is "GET" or "HEAD" or "DELETE" or "POST" or "PUT" or "PATCH");

    public static ImmutableArray<DiagnosticDescriptor> All =>
        ImmutableArray.Create(MissingFlow, MissingRequestOrHandler, NoSlicesFound, ConflictingFlowDeclaration, UnsupportedMethod, IgnoredBodyBinding, InvalidFlow);
}
