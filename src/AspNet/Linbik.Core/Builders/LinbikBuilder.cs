using Linbik.Core.Builders.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace Linbik.Core.Builders;

/// <summary>Groups Linbik registrations on the application service collection.</summary>
/// <param name="services">Services used by Linbik extensions.</param>
public sealed class LinbikBuilder(IServiceCollection services) : ILinbikBuilder
{
    /// <inheritdoc/>
    public IServiceCollection Services { get; } = services ?? throw new ArgumentNullException(nameof(services));
}