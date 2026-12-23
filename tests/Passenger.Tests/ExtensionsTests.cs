using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Passenger.App;
using Passenger.App.Extensions;
using Passenger.App.Settings;
using Passenger.Editor;

namespace Passenger.Tests;

/// <summary>An extension packaged as <c>.pext</c>: installed from Settings once the person agrees, its theme chosen and
/// drawn, both still there as another window opens on the same state, and uninstalling it leaving Passenger's own theme.</summary>
public sealed class ExtensionsTests : IDisposable
{
    private readonly string settings = TestFolders.Create("extensions-settings-");
    private readonly string packages = TestFolders.Create("extensions-packages-");

    public void Dispose()
    {
        TestFolders.Delete(settings);
        TestFolders.Delete(packages);
    }

    [AvaloniaFact]
    public void A_theme_extension_installs_applies_survives_a_restart_and_uninstalls_cleanly()
    {
        string id = $"tester.pink-{Guid.NewGuid():N}";
        string theme = $"Pink of the test {Guid.NewGuid():N}";
        string package = Package("pink.pext",
            ("passenger-extension.json", $$$"""
                {"id": "{{{id}}}", "name": "Pink", "version": "1.0.0", "publisher": "tester",
                 "contributes": {"themes": [{"path": "themes/pink.json"}]}}
                """),
            ("themes/pink.json", $$$"""{"format": 1, "name": "{{{theme}}}", "tokens": {"Accent": "#C0306A"}}"""));
        string source = ThemeSource.OfExtension(id).Name;

        MainWindow window = Open();
        try
        {
            SettingsDialog dialog = window.ShowSettings();
            Ui.Settle();
            Task installing = dialog.InstallExtensionAsync(package);
            Ui.WaitFor(() => dialog.OwnedWindows.OfType<ConfirmDialog>().Any(d => d.IsVisible), "the question before installing");
            ConfirmDialog question = dialog.OwnedWindows.OfType<ConfirmDialog>().Single(d => d.IsVisible);
            Assert.Empty(dialog.Extensions.Rows);
            Ui.Click(question.GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault));
            Ui.Await(installing, "the extension installed");
            Ui.Settle();
            Assert.Equal(id, Assert.Single(dialog.Extensions.Rows).Id);

            dialog.ThemePicker.Choose(theme);
            Ui.Settle();
            dialog.Apply();
            dialog.Close();
            Ui.Settle();
            Assert.Equal(new SourcedTheme(source, theme), window.Settings.Look);
            Assert.True(Accent(window) == Color.Parse("#C0306A"), $"The extension's theme is not drawn: {Themes.Said}");
        }
        finally
        {
            window.Close();
        }

        MainWindow again = Open();
        try
        {
            Assert.Equal(new SourcedTheme(source, theme), again.Settings.Look);
            Assert.True(Accent(again) == Color.Parse("#C0306A"), "The extension's theme did not survive a restart");
            SettingsDialog dialog = again.ShowSettings();
            Ui.Settle();
            dialog.Page = SettingsDialog.ExtensionsPage;
            Ui.Settle();
            ExtensionTable.Row row = Assert.Single(dialog.Extensions.Rows);
            Ui.Click(row.Enabled);
            Ui.Settle();
            Assert.DoesNotContain(dialog.ThemePicker.Listed, listed => listed.StartsWith(theme, StringComparison.Ordinal));
            Assert.Null(dialog.Working.Look);
            Ui.Click(Assert.Single(dialog.Extensions.Rows).Enabled);
            Ui.Settle();
            Assert.Contains(dialog.ThemePicker.Listed, listed => listed.StartsWith(theme, StringComparison.Ordinal));
            row = Assert.Single(dialog.Extensions.Rows);
            Ui.Click(row.Uninstall);
            Ui.Settle();
            Assert.Empty(dialog.Extensions.Rows);
            dialog.Apply();
            dialog.Close();
            Ui.Settle();
            Assert.Null(again.Settings.Look);
            Assert.False(KeptThemes.Holds(ThemeSource.OfExtension(id), false, theme), "Uninstalling left the theme's files");
            Assert.True(Accent(again) != Color.Parse("#C0306A"), "The uninstalled theme is still drawn");
        }
        finally
        {
            again.ApplySettings(new AppSettings());
            again.Close();
        }
    }

    [AvaloniaFact]
    public void A_package_that_needs_more_than_themes_is_refused_and_installs_nothing()
    {
        string package = Package("code.pext", ("passenger-extension.json", """
            {"id": "tester.code", "name": "Code", "version": "1.0.0", "publisher": "tester", "main": "bin/Code.dll"}
            """));
        MainWindow window = Open();
        try
        {
            SettingsDialog dialog = window.ShowSettings();
            Ui.Settle();
            Ui.Await(dialog.InstallExtensionAsync(package), "the refusal");
            Assert.True(dialog.ExtensionProblem.IsVisible, "A package with code was not refused in words");
            Assert.Empty(dialog.OwnedWindows.OfType<ConfirmDialog>());
            Assert.Empty(dialog.Extensions.Rows);
            dialog.Close();
        }
        finally
        {
            window.Close();
        }
    }

    private MainWindow Open()
    {
        MainWindow window = new() { Width = 1200, Height = 800, StateFolder = settings };
        window.KeepState();
        window.Show();
        Ui.Settle();
        return window;
    }

    private static Color? Accent(MainWindow window) =>
        window.TryFindResource(TokenKeys.Accent, ThemeVariant.Dark, out object? found) && found is ISolidColorBrush brush ? brush.Color : null;

    private string Package(string file, params (string Path, string Text)[] entries)
    {
        string path = Path.Combine(packages, file);
        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach ((string entry, string text) in entries)
        {
            using StreamWriter writer = new(zip.CreateEntry(entry).Open());
            writer.Write(text);
        }
        return path;
    }
}
