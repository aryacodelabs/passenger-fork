using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Passenger.App;
using Passenger.App.Extensions;
using Passenger.App.Settings;
using Passenger.App.Templates;
using Passenger.App.Theme;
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
    public void A_package_that_needs_what_this_build_lacks_is_refused_and_installs_nothing()
    {
        string package = Package("code.pext", ("passenger-extension.json", """
            {"id": "tester.code", "name": "Code", "version": "1.0.0", "publisher": "tester", "contributes": {"toolWindows": []}}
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

    [AvaloniaFact]
    public void An_extensions_snippet_types_and_its_file_template_makes_a_file()
    {
        string id = $"tester.templates-{Guid.NewGuid():N}";
        string package = Package("templates.pext",
            ("passenger-extension.json", $$$"""
                {"id": "{{{id}}}", "name": "Templates", "version": "1.0.0", "publisher": "tester",
                 "contributes": {"snippets": [{"language": "csharp", "path": "snippets.json"}],
                                 "fileTemplates": [{"name": "Handler", "path": "templates/handler.cs", "declaresType": true}]}}
                """),
            ("snippets.json", """
                {"Log": {"prefix": "extlog", "body": ["Log(\"${1:message}\", \\$0);$0"], "passenger.contexts": ["statement"]}}
                """),
            ("templates/handler.cs", "namespace $namespace$;\n\npublic class $name$;\n"));
        string folder = TestFolders.Create("extensions-code-");
        File.WriteAllText(Path.Combine(folder, "App.csproj"), TestProjects.Console());
        File.WriteAllText(Path.Combine(folder, "Program.cs"), "\n");
        MainWindow window = Open();
        window.OpenFolder(folder);
        Ui.WaitFor(() => window.CSharpService is { IsReady: true }, "the language server to load the project", TimeSpan.FromMinutes(3));
        try
        {
            SettingsDialog dialog = window.ShowSettings();
            Ui.Settle();
            Task installing = dialog.InstallExtensionAsync(package);
            Ui.WaitFor(() => dialog.OwnedWindows.OfType<ConfirmDialog>().Any(d => d.IsVisible), "the question before installing");
            Ui.Click(dialog.OwnedWindows.OfType<ConfirmDialog>().Single(d => d.IsVisible).GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault));
            Ui.Await(installing, "the extension installed");
            dialog.Close();
            Ui.Settle();

            window.OpenFile("Program.cs");
            Ui.Settle();
            window.KeyTextInput("extlog");
            Ui.Settle();
            Ui.Press(window, "ESCAPE");
            Ui.Press(window, "TAB");
            Assert.StartsWith("Log(\"message\", $0);", window.EditorArea.CodeEditor.Document.Snapshot.ToString(), StringComparison.Ordinal);

            Ui.Run(window, AppActions.NewItem);
            Ui.WaitFor(() => window.OwnedWindows.OfType<NewItemDialog>().Any(d => d.IsVisible), "New Item to open");
            NewItemDialog item = window.OwnedWindows.OfType<NewItemDialog>().Single(d => d.IsVisible);
            Ui.WaitFor(() => item.TemplatesRead.IsCompleted, "the templates to be read", TimeSpan.FromMinutes(3));
            Ui.Click(item.Row($"{id}/Handler") ?? throw new Xunit.Sdk.XunitException("New Item does not list the extension's file template"));
            item.ItemName = "Order";
            Ui.Settle();
            Ui.Click(item.CreateButton);
            string made = Path.Combine(folder, "Order.cs");
            Ui.WaitFor(() => File.Exists(made), "the file made from the extension's template");
            Assert.Contains("public class Order;", File.ReadAllText(made), StringComparison.Ordinal);
        }
        finally
        {
            ExtensionContent.Use(new ExtensionsState());
            window.Close();
            TestFolders.Delete(folder);
        }
    }

    [AvaloniaFact]
    public void An_extensions_icon_theme_is_chosen_on_its_page_and_goes_with_it()
    {
        string id = $"tester.icons-{Guid.NewGuid():N}";
        string package = Package("icons.pext",
            ("passenger-extension.json", $$$"""
                {"id": "{{{id}}}", "name": "Icons", "version": "1.0.0", "publisher": "tester",
                 "contributes": {"iconThemes": [{"id": "plain", "label": "Plain test icons", "path": "icons/theme.json"}]}}
                """),
            ("icons/theme.json", """{"iconDefinitions": {"f": {"iconPath": "./file.svg"}}, "file": "f"}"""),
            ("icons/file.svg", """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16"><rect width="16" height="16" fill="#c0306a"/></svg>"""));
        MainWindow window = Open();
        try
        {
            SettingsDialog dialog = window.ShowSettings();
            Ui.Settle();
            Task installing = dialog.InstallExtensionAsync(package);
            Ui.WaitFor(() => dialog.OwnedWindows.OfType<ConfirmDialog>().Any(d => d.IsVisible), "the question before installing");
            Ui.Click(dialog.OwnedWindows.OfType<ConfirmDialog>().Single(d => d.IsVisible).GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault));
            Ui.Await(installing, "the extension installed");
            Ui.Settle();
            Assert.False(HasIcons(window), "An icon theme is drawn before it was chosen");

            dialog.FileIconsBox.SelectedIndex = 1;
            Ui.Settle();
            Assert.True(HasIcons(window), "The chosen icon theme is not laid");

            dialog.Page = SettingsDialog.ExtensionsPage;
            Ui.Settle();
            Ui.Click(Assert.Single(dialog.Extensions.Rows).Uninstall);
            Ui.Settle();
            Assert.False(HasIcons(window), "Uninstalling left the icon theme laid");
            dialog.Close();
        }
        finally
        {
            ExtensionContent.Use(new ExtensionsState());
            window.Close();
        }
    }

    /// <summary>Needs the extension host, which is not this repository's: its path in the host's variable, and the sample
    /// package's in PASSENGER_TEST_PEXT.</summary>
    [AvaloniaFact]
    public void An_extensions_command_edits_as_one_undo_step_and_its_host_may_be_killed()
    {
        string? package = Environment.GetEnvironmentVariable("PASSENGER_TEST_PEXT");
        Assert.SkipUnless(ExtensionHosts.Present && File.Exists(package), "No extension host and sample package are named");
        const string Id = "aryacodelabs.hello";
        const string Command = "extension.aryacodelabs.hello.hello.upper";
        string folder = TestFolders.Create("extensions-command-");
        File.WriteAllText(Path.Combine(folder, "Notes.txt"), "text\n");
        MainWindow window = Open();
        try
        {
            window.OpenFolder(folder);
            SettingsDialog dialog = window.ShowSettings();
            Ui.Settle();
            Task installing = dialog.InstallExtensionAsync(package!);
            Ui.WaitFor(() => dialog.OwnedWindows.OfType<ConfirmDialog>().Any(d => d.IsVisible), "the question before installing");
            Ui.Click(dialog.OwnedWindows.OfType<ConfirmDialog>().Single(d => d.IsVisible).GetVisualDescendants().OfType<Button>().Single(b => !b.IsDefault));
            Ui.Await(installing, "the extension installed");
            dialog.Close();
            window.OpenFile("Notes.txt");
            Ui.Settle();
            string Text() => window.EditorArea.CodeEditor.Document.Snapshot.ToString();

            Assert.Null(window.Actions.Run(Command));
            Ui.WaitFor(() => Text() != "text\n", "the command's edit");
            Ui.Run(window, EditorActions.Undo);
            Assert.Equal("text\n", Text());

            int host = ExtensionHosts.ProcessOf(Id) ?? throw new Xunit.Sdk.XunitException("No host is running");
            using (System.Diagnostics.Process running = System.Diagnostics.Process.GetProcessById(host))
            {
                Passenger.Core.ChildProcesses.Kill(running);
                Ui.WaitFor(() => ExtensionHosts.ProcessOf(Id) is null, "the killed host noticed");
            }
            Assert.Null(window.Actions.Run(Command));
            Ui.WaitFor(() => Text() != "text\n", "the edit from a new host");
        }
        finally
        {
            ExtensionHosts.Stop(Id);
            ExtensionContent.Use(new ExtensionsState());
            window.Close();
            TestFolders.Delete(folder);
        }
    }

    private static bool HasIcons(MainWindow window) => window.TryFindResource(IconThemeIcons.Key, ThemeVariant.Dark, out _);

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
