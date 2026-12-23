using System.Text.Json.Nodes;
using Passenger.App.State;

namespace Passenger.App.Extensions;

/// <summary>An installed extension as kept: what its manifest said, whether it is on, and the themes and code colour schemes
/// it installed, by their names.</summary>
public sealed record InstalledExtension(string Name, string Version, string Publisher, string Description, bool Enabled,
    IReadOnlyList<string> Themes, IReadOnlyList<string> CodeColours);

/// <summary>The extensions the person installed, in the store's extensions.json, by their ids, every window alike.</summary>
public sealed record ExtensionsState : IStateDocument<ExtensionsState>
{
    public IReadOnlyDictionary<string, InstalledExtension> Installed { get; init; } = new Dictionary<string, InstalledExtension>(StringComparer.Ordinal);

    public static IReadOnlyList<Action<JsonObject>> Upgrades { get; } = [StateStore.Unversioned];

    public ExtensionsState Clamped() => this with
    {
        Installed = (Installed ?? new Dictionary<string, InstalledExtension>())
            .Where(e => ExtensionIds.Is(e.Key) && e.Value is { Name: not null, Version: not null, Publisher: not null })
            .ToDictionary(e => e.Key, e => e.Value with
            {
                Description = e.Value.Description ?? string.Empty,
                Themes = e.Value.Themes ?? [],
                CodeColours = e.Value.CodeColours ?? [],
            }, StringComparer.Ordinal),
    };
}
