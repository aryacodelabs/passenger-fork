using Passenger.App.State;
using Passenger.App.Theme;
using Passenger.Core;

namespace Passenger.App.Extensions;

/// <summary>The installed extensions and what changes them: the one way an extension is installed, turned on or off and
/// uninstalled. Each extension's themes are kept as a theme source of its own.</summary>
public sealed class ExtensionLibrary(StateDocument<ExtensionsState> kept)
{
    public IReadOnlyDictionary<string, InstalledExtension> Installed => kept.Value.Installed;

    /// <summary>The theme sources of the extensions that are on.</summary>
    public IEnumerable<ThemeSource> ThemeSources => Installed.Where(e => e.Value.Enabled).Select(e => ThemeSource.OfExtension(e.Key));

    /// <summary>Installs a package read, in place of any version of it installed; why not where its files cannot be kept.</summary>
    public Words? Install(ExtensionPackage package)
    {
        ThemeSource source = ThemeSource.OfExtension(package.Id);
        if (KeptThemes.Forget(source) is { } unremoved)
        {
            return unremoved;
        }
        foreach (PackagedTheme theme in package.Themes)
        {
            if (KeptThemes.Keep(source, theme.Code, theme.Name, theme.Bytes, theme.Images) is { } unkept)
            {
                KeptThemes.Forget(source);
                Drop(package.Id);
                return unkept;
            }
        }
        foreach (PackagedIconTheme icons in package.IconThemes)
        {
            if (KeptThemes.KeepFiles(source, icons.Files) is { } unkept)
            {
                KeptThemes.Forget(source);
                Drop(package.Id);
                return unkept;
            }
        }
        Put(package.Id, new InstalledExtension(package.Name, package.Version, package.Publisher, package.Description, true,
            [.. package.Themes.Where(t => !t.Code).Select(t => t.Name)], [.. package.Themes.Where(t => t.Code).Select(t => t.Name)])
        {
            Snippets = package.Snippets,
            FileTemplates = package.FileTemplates,
            IconThemes = [.. package.IconThemes.Select(i => new ExtensionIconTheme(i.Id, i.Label, i.Path))],
        });
        return null;
    }

    public void SetEnabled(string id, bool enabled)
    {
        if (Installed.TryGetValue(id, out InstalledExtension? extension))
        {
            Put(id, extension with { Enabled = enabled });
        }
    }

    /// <summary>Uninstalls an extension, its kept files first; why not where they cannot be removed.</summary>
    public Words? Uninstall(string id)
    {
        if (KeptThemes.Forget(ThemeSource.OfExtension(id)) is { } unremoved)
        {
            return unremoved;
        }
        Drop(id);
        return null;
    }

    private void Put(string id, InstalledExtension extension) =>
        Keep(new Dictionary<string, InstalledExtension>(Installed, StringComparer.Ordinal) { [id] = extension });

    private void Drop(string id) => Keep(Installed.Where(e => e.Key != id).ToDictionary(StringComparer.Ordinal));

    private void Keep(Dictionary<string, InstalledExtension> installed)
    {
        kept.Set(kept.Value with { Installed = installed });
        ExtensionContent.Use(kept.Value);
    }

    public string? FileIcons => kept.Value.FileIcons;

    /// <summary>Chooses an extension's file icon theme by <see cref="ExtensionsState.IconsKey"/>, or the theme's own.</summary>
    public void ChooseFileIcons(string? key)
    {
        kept.Set(kept.Value with { FileIcons = key });
        ExtensionContent.Use(kept.Value);
    }
}
