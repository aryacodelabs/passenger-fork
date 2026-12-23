using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Passenger.App.Settings;
using Passenger.Core;
using Passenger.Editor;

namespace Passenger.App.Extensions;

/// <summary>The installed extensions, a row each: its name and version, a box turning it on, and a × uninstalling it. The
/// table only asks; who holds it does.</summary>
public sealed class ExtensionTable : EditableTable
{
    /// <summary>One extension's row.</summary>
    public sealed record Row(string Id, CheckBox Enabled, Button Uninstall);

    private readonly List<Row> rows = [];

    public ExtensionTable()
        : base("*,80,36", [ExtensionWords.NameColumn, ExtensionWords.EnabledColumn, Words.Verbatim(string.Empty)])
    {
    }

    public IReadOnlyList<Row> Rows => rows;

    /// <summary>A box was turned on or off: the extension's id and what it says now.</summary>
    public event Action<string, bool>? EnabledAsked;

    /// <summary>A row's × was pressed: the extension's id.</summary>
    public event Action<string>? UninstallAsked;

    public void Set(IReadOnlyDictionary<string, InstalledExtension> installed) => Setting(() =>
    {
        rows.Clear();
        Table.Children.Clear();
        foreach ((string id, InstalledExtension extension) in installed.OrderBy(e => e.Value.Name, Collation.Shown))
        {
            TextBlock said = new()
            {
                [ShownWords.TextProperty] = ExtensionWords.Named(name: extension.Name, version: extension.Version, publisher: extension.Publisher),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(Gaps.Normal, 0),
                TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
            };
            CheckBox enabled = new() { IsChecked = extension.Enabled, HorizontalAlignment = HorizontalAlignment.Center };
            ShownWords.Set(enabled, Avalonia.Automation.AutomationProperties.NameProperty, ExtensionWords.Enable(extension.Name));
            Button uninstall = Remover(ExtensionWords.Uninstall);
            enabled.IsCheckedChanged += (_, _) => EnabledAsked?.Invoke(id, enabled.IsChecked == true);
            uninstall.Click += (_, _) => UninstallAsked?.Invoke(id);
            rows.Add(new Row(id, enabled, uninstall));
            Table.Children.Add(Ruled(said, enabled, uninstall));
        }
        SayInstead(rows.Count == 0 ? ExtensionWords.NoneInstalled : null);
    });
}
