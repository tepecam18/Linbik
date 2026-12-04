using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Linbik.Core.Attributes;

public static partial class LFlowGate
{
    /// <summary>Authenticates an explicitly allowed Agent flow or evaluates the gateway flow header.</summary>
    public static async ValueTask<Decision> EvaluateAsync(HttpContext context, string[] allowedFlows)
    {
        var header = context.Request.Headers[LinbikDefaults.HeaderFlow];
        if (allowedFlows.Contains(LinbikDefaults.Flows.Agent) &&
            (header.Count == 0 || string.Equals(header.ToString(), LinbikDefaults.Flows.Agent, StringComparison.OrdinalIgnoreCase)))
        {
            var provider = context.RequestServices.GetService<IAuthenticationSchemeProvider>();
            if (provider != null && await provider.GetSchemeAsync(LinbikDefaults.AgentScheme) != null)
            {
                var result = await context.AuthenticateAsync(LinbikDefaults.AgentScheme);
                if (result.Succeeded)
                {
                    context.User = result.Principal!;
                    return Decision.Allow;
                }
            }
        }
        return Evaluate(header, allowedFlows);
    }
}
