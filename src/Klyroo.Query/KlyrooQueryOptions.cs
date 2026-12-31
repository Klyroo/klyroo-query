namespace Klyroo.Query;

/// <summary>
/// Configuration options for <see cref="QueryState"/>, configured with
/// <see cref="KlyrooQueryServiceCollectionExtensions.AddKlyrooQuery(Microsoft.Extensions.DependencyInjection.IServiceCollection, Action{KlyrooQueryOptions})"/>.
/// </summary>
public sealed class KlyrooQueryOptions
{
    /// <summary>
    /// When <see langword="true"/>, <see cref="QueryState"/> assumes the host renderer is always interactive (never prerendering or static SSR),
    /// allowing <see cref="QueryState.Set"/> and <see cref="QueryState.SetMany"/> without calling <see cref="QueryState.UseRenderer"/> first.
    /// Enable this for hosts such as Windows .NET MAUI Blazor Hybrid where <see cref="OperatingSystem.IsBrowser"/> and mobile platform checks return <see langword="false"/>.
    /// </summary>
    public bool AlwaysInteractive { get; set; }
}
