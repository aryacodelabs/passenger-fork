using System.Text.Json;
using Passenger.App.Theme;
using Passenger.Core;

namespace Passenger.App.Extensions;

/// <summary>A theme or code colour scheme of a package, read and ready to keep, with the pictures it names.</summary>
public sealed record PackagedTheme(string Name, bool Code, byte[] Bytes, IReadOnlyDictionary<string, byte[]> Images);

/// <summary>A <c>.pext</c> file read whole: a zip with <see cref="ManifestName"/> at its root and the files it names. It is
/// read as data alone, nothing in it run; a package that needs more than this build does is refused, never half taken.</summary>
public sealed record ExtensionPackage(string Id, string Name, string Version, string Publisher, string Description,
    IReadOnlyList<PackagedTheme> Themes)
{
    public const string ManifestName = "passenger-extension.json";

    public const string Extension = ".pext";

    /// <summary>The most a package may be on disk.</summary>
    public const long MostBytes = 64L << 20;

    /// <summary>The package at a path, or why it cannot be installed.</summary>
    public static async Task<(ExtensionPackage? Package, Words? Why)> ReadAsync(string path, IReadOnlyDictionary<string, ThemeTokenKind> tokens)
    {
        string file = Path.GetFileName(path);
        try
        {
            if (new FileInfo(path).Length > MostBytes)
            {
                return (null, ExtensionWords.TooLarge(file: file, most: Sizes.Words(MostBytes)));
            }
            using ZipEntries zip = ZipEntries.Open(path);
            if (zip.Entry(ManifestName) is not { } manifest)
            {
                return (null, ExtensionWords.NoManifest(file: file, manifest: ManifestName));
            }
            using JsonDocument json = JsonDocument.Parse(manifest.Bytes(ZipEntries.MostManifest));
            return await FromAsync(file, json.RootElement, zip, tokens);
        }
        catch (PastMostException)
        {
            return (null, ExtensionWords.EntryTooLarge(file));
        }
        catch (Exception error) when (error is InvalidDataException or JsonException)
        {
            return (null, ExtensionWords.NotAPackage(file));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return (null, ExtensionWords.Unread(file: file, why: RefusedException.Of(error)));
        }
    }

    private static async Task<(ExtensionPackage?, Words?)> FromAsync(string file, JsonElement root, ZipEntries zip,
        IReadOnlyDictionary<string, ThemeTokenKind> tokens)
    {
        string? id = JsonMembers.Text(root, "id");
        string? name = JsonMembers.Text(root, "name");
        string? version = JsonMembers.Text(root, "version");
        string? publisher = JsonMembers.Text(root, "publisher");
        if (id is null || !ExtensionIds.Is(id))
        {
            return (null, ExtensionWords.BadId(file));
        }
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(publisher) || !System.Version.TryParse(version, out _))
        {
            return (null, ExtensionWords.Incomplete(file));
        }
        if (JsonMembers.Text(JsonMembers.Object(root, "engines"), "passenger") is { } needs)
        {
            if (!needs.StartsWith(">=", StringComparison.Ordinal) || !System.Version.TryParse(needs[2..].Trim(), out System.Version? least))
            {
                return (null, ExtensionWords.Incomplete(file));
            }
            if (System.Version.TryParse(Product.Version.Split('-')[0], out System.Version? running) && running < least)
            {
                return (null, ExtensionWords.NeedsNewer(name: name, version: least.ToString()));
            }
        }
        // Code and every other kind of contribution wait for a later Passenger.
        IReadOnlyList<JsonProperty> contributes = JsonMembers.Properties(root, "contributes");
        if (JsonMembers.Value(root, "main") is not null || contributes.Any(c => c.Name is not ("themes" or "codeColours")))
        {
            return (null, ExtensionWords.NotSupportedYet(name));
        }
        List<PackagedTheme> themes = [];
        foreach ((string member, bool code) in new[] { ("themes", false), ("codeColours", true) })
        {
            foreach (JsonElement item in JsonMembers.Items(JsonMembers.Object(root, "contributes"), member))
            {
                (PackagedTheme? theme, Words? why) = await ThemeAsync(file, zip, JsonMembers.Text(item, "path"), code, tokens);
                if (theme is null)
                {
                    return (null, why);
                }
                if (themes.Any(t => t.Code == code && t.Name == theme.Name))
                {
                    return (null, ExtensionWords.Twice(file: file, name: theme.Name));
                }
                themes.Add(theme);
            }
        }
        return themes.Count == 0 ? (null, ExtensionWords.NothingIn(name))
            : (new ExtensionPackage(id, name, version!, publisher, JsonMembers.Text(root, "description") ?? string.Empty, themes), null);
    }

    private static async Task<(PackagedTheme?, Words?)> ThemeAsync(string file, ZipEntries zip, string? path, bool code,
        IReadOnlyDictionary<string, ThemeTokenKind> tokens)
    {
        if (path is null || zip.Entry(path) is not { } entry)
        {
            return (null, ExtensionWords.LacksFile(file: file, path: path ?? string.Empty));
        }
        byte[] bytes = entry.Bytes(ThemeFiles.MostBytes);
        Words named = Words.Verbatim(path);
        ThemeRead<ThemeFile> read = code ? ThemeFiles.ReadCodeColours(named, bytes, tokens) : ThemeFiles.ReadTheme(named, bytes, tokens);
        if (read.Read is not { } theme)
        {
            return (null, read.Refused);
        }
        if (theme.Base is not null || theme.DarkIconTheme is not null || theme.LightIconTheme is not null)
        {
            return (null, ExtensionWords.VsCodeInTheme(theme.Name));
        }
        string folder = path.Contains('/', StringComparison.Ordinal) ? path[..(path.LastIndexOf('/') + 1)] : string.Empty;
        (Dictionary<string, byte[]> images, Words? unseen) = await ThemeImages.ReadAsync(theme, image => Task.FromResult(
            zip.Entry(folder + image) is { } picture ? ((byte[]?)picture.Bytes(MostBytes), (Words?)null)
                : (null, ExtensionWords.LacksFile(file: file, path: folder + image))));
        return unseen is null ? (new PackagedTheme(theme.Name, code, bytes, images), null) : (null, unseen);
    }
}
