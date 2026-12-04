using Microsoft.AspNetCore.Authorization;

namespace Linbik.Core.Attributes;

/// <summary>Accepts a verified Agent and exposes this operation to Linbik MCP discovery.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
public sealed class LinbikAgentAuthorizeAttribute : AuthorizeAttribute
{
    /// <summary>Requires authentication using the signed Agent token.</summary>
    public LinbikAgentAuthorizeAttribute() : base(LinbikDefaults.AgentScheme) { }
}
