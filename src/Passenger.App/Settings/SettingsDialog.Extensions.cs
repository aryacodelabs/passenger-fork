using Avalonia.Controls;
using Passenger.App.Extensions;
using Passenger.App.Theme;
using Passenger.Core;
using Passenger.Editor;

namespace Passenger.App.Settings;

/// <summary>The Extensions page: the installed extensions, each turned on or off or uninstalled at once, and Install from
/// File, which asks first. All three are the person's alone.</summary>
public sealed partial class SettingsDialog
{
    public const string ExtensionsPage = "Extensions";

    /// <summary>The page's table; empty where the window keeps no state.</summary>
    public ExtensionTable Extensions { get; } = new();

    public Button InstallExtensionButton { get; } = new() { [ShownWords.ContentProperty] = ExtensionWords.InstallFromFile };

    /// <summary>Why the last install, or uninstall, did not happen.</summary>
    public TextBlock ExtensionProblem { get; } = new WrappingWords { IsVisible = false };

    /// <summary>Which file icon theme draws files and folders: the theme's own, or one of an extension that is on.</summary>
    public ComboBox FileIconsBox { get; } = new FormDropDown();

    /// <summary>The keys <see cref="FileIconsBox"/> lists after the theme's own, in its order.</summary>
    private List<string> iconKeys = [];

    private bool fillingIcons;

    /// <summary>The installed extensions; null where the window keeps no state.</summary>
    private readonly ExtensionLibrary? extensions;

    private void AddExtensions()
    {
        if (extensions is null)
        {
            return;
        }
        Extensions.Set(extensions.Installed);
        FillFileIcons();
        ShownWords.Set(FileIconsBox, Avalonia.Automation.AutomationProperties.NameProperty, ExtensionWords.FileIcons);
        FileIconsBox.SelectionChanged += (_, _) => ChooseFileIcons();
        Extensions.EnabledAsked += SetExtensionEnabled;
        Extensions.UninstallAsked += UninstallExtension;
        InstallExtensionButton.Click += (_, _) => IdeErrors.Observe(PickExtensionAsync());
        Add(ExtensionsPage, ExtensionWords.InstalledLabel,
            new StackPanel { Spacing = Gaps.Small, MaxWidth = OptionRow.EditorWidth, Children = { Extensions, InstallExtensionButton, ExtensionProblem, new TextBlock { [ShownWords.TextProperty] = ExtensionWords.FileIcons }, FileIconsBox } },
            ExtensionWords.Keywords, ExtensionWords.Note);
    }

    private async Task PickExtensionAsync()
    {
        if (await Pickers.FileAsync(this, ExtensionWords.InstallTitle,
            types: [Pickers.Type(ExtensionWords.FileType, ["*" + ExtensionPackage.Extension])]) is { } path)
        {
            await InstallExtensionAsync(path);
        }
    }

    /// <summary>Installs the package at a path once the person agrees; why not is said under the table.</summary>
    public async Task InstallExtensionAsync(string path)
    {
        if (extensions is null)
        {
            return;
        }
        IReadOnlyDictionary<string, ThemeTokenKind> kinds = ThemeResources.Kinds;
        (ExtensionPackage? package, Words? why) = await BackgroundWork.Run(() => ExtensionPackage.ReadAsync(path, kinds));
        if (package is null)
        {
            SayExtension(why);
            return;
        }
        ConfirmDialog asked = new(ExtensionWords.InstallTitle,
            package.Code is null
                ? ExtensionWords.InstallAsked(name: package.Name, version: package.Version, publisher: package.Publisher)
                : ExtensionWords.InstallCodeAsked(name: package.Name, version: package.Version, publisher: package.Publisher),
            ExtensionWords.Install)
        {
            Lasting = package.Code is not null,
            PersonsAlone = ExtensionWords.PersonsAlone,
        };
        if (!await asked.ShowDialog<bool>(this))
        {
            return;
        }
        SayExtension(extensions.Install(package));
        await ExtensionsMovedAsync(ThemeSource.OfExtension(package.Id));
    }

    private void SetExtensionEnabled(string id, bool enabled)
    {
        if (extensions is null || AgentAsks.PersonsAlone(ExtensionWords.PersonsAlone))
        {
            Extensions.Set(extensions?.Installed ?? new Dictionary<string, InstalledExtension>());
            return;
        }
        extensions.SetEnabled(id, enabled);
        if (!enabled)
        {
            LetGoOfThemes(id);
        }
        IdeErrors.Observe(ExtensionsMovedAsync(ThemeSource.OfExtension(id)));
    }

    private void UninstallExtension(string id)
    {
        if (extensions is null || AgentAsks.PersonsAlone(ExtensionWords.PersonsAlone))
        {
            return;
        }
        LetGoOfThemes(id);
        SayExtension(extensions.Uninstall(id));
        IdeErrors.Observe(ExtensionsMovedAsync(ThemeSource.OfExtension(id)));
    }

    /// <summary>A theme or scheme in force from an extension gives way to Passenger's own.</summary>
    private void LetGoOfThemes(string id)
    {
        string source = ThemeSource.OfExtension(id).Name;
        Change(s => s with
        {
            Look = s.Look?.Source == source ? null : s.Look,
            ColourScheme = s.ColourScheme?.Source == source ? null : s.ColourScheme,
        });
    }

    private async Task ExtensionsMovedAsync(ThemeSource source)
    {
        Extensions.Set(extensions!.Installed);
        FillFileIcons();
        Themes.Reload();
        await ThemeListing.LookKeptAsync([source]);
        ThemePicker.Refill();
        SchemePicker.Refill();
    }

    private void FillFileIcons()
    {
        fillingIcons = true;
        (string Key, string Label)[] offered = [.. extensions!.Installed.Where(e => e.Value.Enabled)
            .SelectMany(e => e.Value.IconThemes.Select(t => (ExtensionsState.IconsKey(e.Key, t.Id), t.Label)))
            .OrderBy(o => o.Label, Collation.Shown)];
        iconKeys = [.. offered.Select(o => o.Key)];
        FileIconsBox.ItemsSource = (object[])[.. DropDown.Choices([ExtensionWords.ThemesOwnIcons, .. offered.Select(o => Words.Verbatim(o.Label))])];
        FileIconsBox.SelectedIndex = extensions.FileIcons is { } chosen ? iconKeys.IndexOf(chosen) + 1 : 0;
        fillingIcons = false;
    }

    private void ChooseFileIcons()
    {
        if (extensions is null || fillingIcons || FileIconsBox.SelectedIndex < 0)
        {
            return;
        }
        if (AgentAsks.PersonsAlone(ExtensionWords.PersonsAlone))
        {
            FillFileIcons();
            return;
        }
        extensions.ChooseFileIcons(FileIconsBox.SelectedIndex == 0 ? null : iconKeys[FileIconsBox.SelectedIndex - 1]);
    }

    private void SayExtension(Words? why)
    {
        ShownWords.Set(ExtensionProblem, TextBlock.TextProperty, why);
        ExtensionProblem.IsVisible = why is not null;
    }
}
