using Microsoft.Extensions.DependencyInjection;

namespace Linbik.Core.Builders.Interfaces;

/// <summary>Provides the service collection for Linbik module registration.</summary>
public interface ILinbikBuilder
{
    /// <summary>The application service collection.</summary>
    IServiceCollection Services { get; }
}
