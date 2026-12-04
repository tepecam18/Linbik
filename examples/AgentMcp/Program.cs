using Linbik.Core.Attributes;
using Linbik.Core.Identity;
using Linbik.Server.Mcp;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);
var url = builder.Configuration["Agent:McpUrl"] ?? throw new InvalidOperationException("Set Agent:McpUrl.");
builder.Services.Configure<Linbik.Core.Configuration.LinbikOptions>(builder.Configuration.GetSection("Linbik"));
builder.Services.AddControllers();
builder.Services.AddLinbikMcp(url);
var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapLinbikMcp();
app.Run();

[ApiController]
public sealed class ProfileController : ControllerBase
{
    [HttpGet("/agent/profile", Name = "current_profile")]
    [EndpointDescription("Returns the ID of the profile connected to this assistant. Read only.")]
    [LinbikAgentAuthorize]
    public IActionResult CurrentProfile()
    {
        var actor = HttpContext.Features.Get<LActor.AsAgent>();
        if (actor == null || (!User.HasClaim("agent_access", "service") && !User.HasClaim("scope", "profile.read")))
            return Forbid(Linbik.Core.LinbikDefaults.AgentScheme);
        return Ok(actor.ProfileId);
    }
}
