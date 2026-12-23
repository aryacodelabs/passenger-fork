using Passenger.App.CSharp;
using Passenger.App.Templates;
using Passenger.App.Theme;
using Passenger.Core;
using Passenger.Languages.CSharp;

namespace Passenger.App.Extensions;

/// <summary>A live template of an extension as kept.</summary>
public sealed record ExtensionSnippet(string Abbreviation, string Description, [property: VerbatimWords("the code a template writes")] string Text,
    TemplateScope Scope, bool Surrounds, IReadOnlyList<TemplateVariable> Variables);

/// <summary>A file template of an extension as kept: the name New Item lists it by, the file's extension, its text, where
/// <c>$name$</c> and <c>$namespace$</c> are filled in, and whether it declares a C# type of the name given.</summary>
public sealed record ExtensionFileTemplate(string Name, string Extension, [property: VerbatimWords("the code a template writes")] string Text,
    bool DeclaresType);

/// <summary>A command of an extension that is on, with the assembly its host loads.</summary>
public sealed record LoadedCommand(string Extension, string Id, string Title, string Assembly);

/// <summary>The templates and commands of the extensions that are on, in force for every window of the process: read where completion
/// and New Item ask, so a window follows a change with nothing to tell it.</summary>
public static class ExtensionContent
{
    private static volatile Content inForce = new([], []);

    public static IReadOnlyList<LoadedCommand> Commands { get; private set; } = [];

    /// <summary>The commands came to differ. Raised on the UI thread; a window lets go as it closes.</summary>
    public static event Action? Changed;

    /// <summary>The file icon theme chosen of an extension's, with what reads each SVG it draws; null for none. UI thread.</summary>
    public static (VsCodeIconTheme Theme, Func<string, byte[]?> Svg)? Icons { get; private set; }

    /// <summary>Which one <see cref="Icons"/> is, its version included, so a change lays the icons again.</summary>
    private static string? iconsLaid;

    /// <summary>The live and surround templates, each keyed by its extension, after Passenger's own and the person's.</summary>
    public static IReadOnlyList<LiveTemplate> Templates => inForce.Live;

    /// <summary>The item templates New Item and Add's New list beside Passenger's own.</summary>
    public static IReadOnlyList<ProjectTemplate> Items => inForce.Items;

    public static void Use(ExtensionsState state)
    {
        IReadOnlyDictionary<string, InstalledExtension> installed = state.Installed;
        UseIcons(state);
        List<LiveTemplate> live = [];
        List<ProjectTemplate> items = [];
        foreach ((string id, InstalledExtension extension) in installed.Where(e => e.Value.Enabled).OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            live.AddRange(extension.Snippets.Select(s => Live(id, s)));
            items.AddRange(extension.FileTemplates.Select(t => Item(id, extension.Publisher, t)));
        }
        inForce = new Content(live, items);
        LoadedCommand[] commands = [.. installed.Where(e => e.Value is { Enabled: true, Main: not null }).OrderBy(e => e.Key, StringComparer.Ordinal)
            .SelectMany(e => e.Value.Commands.Select(c => new LoadedCommand(e.Key, c.Id, c.Title, ExtensionLibrary.FileOf(e.Key, e.Value.Main!))))];
        if (!commands.SequenceEqual(Commands))
        {
            Commands = commands;
            Changed?.Invoke();
        }
    }

    private static void UseIcons(ExtensionsState state)
    {
        (string Extension, InstalledExtension Installed, ExtensionIconTheme Theme)? chosen = state.Installed
            .Where(e => e.Value.Enabled)
            .SelectMany(e => e.Value.IconThemes.Select(t => (e.Key, e.Value, t)))
            .Where(c => ExtensionsState.IconsKey(c.Key, c.t.Id) == state.FileIcons)
            .Select(c => ((string, InstalledExtension, ExtensionIconTheme)?)(c.Key, c.Value, c.t))
            .FirstOrDefault();
        string? laid = chosen is { } it ? $"{state.FileIcons}@{it.Installed.Version}" : null;
        if (laid == iconsLaid)
        {
            return;
        }
        iconsLaid = laid;
        Icons = null;
        if (chosen is { } wanted)
        {
            ThemeSource source = ThemeSource.OfExtension(wanted.Extension);
            if (KeptThemes.KeptFile(source, wanted.Theme.Path) is { } json
                && VsCodeIconThemes.ReadTheme(wanted.Theme.Path, wanted.Theme.Label, json).Read is { } theme)
            {
                Icons = (theme, svg => KeptThemes.KeptFile(source, svg));
            }
        }
        Themes.Reload();
    }

    private static LiveTemplate Live(string id, ExtensionSnippet snippet) =>
        new(snippet.Abbreviation, snippet.Description, snippet.Scope, snippet.Text, snippet.Variables)
        {
            Key = $"{id}/{snippet.Abbreviation}",
            Surround = snippet.Surrounds ? SurroundScope.Statements : SurroundScope.None,
        };

    private static ProjectTemplate Item(string id, string publisher, ExtensionFileTemplate template)
    {
        string shortName = $"{id}/{template.Name}";
        string? language = template.Extension.Equals(".cs", StringComparison.OrdinalIgnoreCase) ? "C#" : null;
        TemplateVariant variant = new(shortName, language, 0, Words.Verbatim(publisher), null, [], null, []);
        return new ProjectTemplate(template.Name, [shortName], publisher, ["Common", "Extension"], template.DeclaresType ? "Class1" : "File1", [variant])
        {
            Own = new OwnTemplate(template.Extension, (name, style) => template.Text
                .Replace("$namespace$", style.Namespace, StringComparison.Ordinal)
                .Replace("$name$", name, StringComparison.Ordinal), template.DeclaresType),
            Titled = Words.Verbatim(template.Name),
        };
    }

    private sealed record Content(IReadOnlyList<LiveTemplate> Live, IReadOnlyList<ProjectTemplate> Items);
}
