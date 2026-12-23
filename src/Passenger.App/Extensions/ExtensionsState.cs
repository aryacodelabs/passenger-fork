using System.Text.Json.Nodes;
using Passenger.App.State;

namespace Passenger.App.Extensions;

/// <summary>A file icon theme of an extension as kept: its id, its name and where its JSON is among the extension's files.</summary>
public sealed record ExtensionIconTheme(string Id, string Label, string Path);

/// <summary>An installed extension as kept: what its manifest said, whether it is on, and the themes and code colour schemes
/// it installed, by their names; its templates are kept here whole.</summary>
public sealed record InstalledExtension(string Name, string Version, string Publisher, string Description, bool Enabled,
    IReadOnlyList<string> Themes, IReadOnlyList<string> CodeColours)
{
    public IReadOnlyList<ExtensionSnippet> Snippets { get; init; } = [];

    public IReadOnlyList<ExtensionFileTemplate> FileTemplates { get; init; } = [];

    public IReadOnlyList<ExtensionIconTheme> IconThemes { get; init; } = [];

    /// <summary>Its code's entry assembly, among the files it was unpacked to; null for one of data alone.</summary>
    public string? Main { get; init; }

    public IReadOnlyList<ExtensionCommand> Commands { get; init; } = [];
}

/// <summary>The extensions the person installed, in the store's extensions.json, by their ids, every window alike.</summary>
public sealed record ExtensionsState : IStateDocument<ExtensionsState>
{
    public IReadOnlyDictionary<string, InstalledExtension> Installed { get; init; } = new Dictionary<string, InstalledExtension>(StringComparer.Ordinal);

    /// <summary>The file icon theme chosen, as <see cref="IconsKey"/> names it; null for the theme's own.</summary>
    public string? FileIcons { get; init; }

    public static string IconsKey(string extension, string iconTheme) => $"{extension}/{iconTheme}";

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
                Snippets = e.Value.Snippets?.Where(s => s is { Abbreviation: not null, Description: not null, Text: not null, Variables: not null }).ToArray() ?? [],
                FileTemplates = e.Value.FileTemplates?.Where(t => t is { Name: not null, Extension: not null, Text: not null }).ToArray() ?? [],
                IconThemes = e.Value.IconThemes?.Where(i => i is { Id: not null, Label: not null, Path: not null }).ToArray() ?? [],
                Commands = e.Value.Commands?.Where(c => c is { Id: not null, Title: not null }).ToArray() ?? [],
            }, StringComparer.Ordinal),
    };
}
