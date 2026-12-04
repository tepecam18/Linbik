namespace Linbik.Core.Attributes;

/// <summary>Exposes an action as an MCP tool while preserving its HTTP authorization.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = true)]
public sealed class LinbikAgentAttribute : Attribute { }
