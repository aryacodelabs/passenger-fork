using System.Text.Json;
using Passenger.App.Theme;
using Passenger.Core;
using Passenger.ExtensionProtocol;

namespace Passenger.App.Extensions;

/// <summary>A theme or code colour scheme of a package, read and ready to keep, with the pictures it names.</summary>
public sealed record PackagedTheme(string Name, bool Code, byte[] Bytes, IReadOnlyDictionary<string, byte[]> Images);

/// <summary>A command of a package's code: what the manifest calls it and the words its menu item says.</summary>
public sealed record ExtensionCommand(string Id, string Title);

/// <summary>A package's code: its entry assembly's path, its commands, and every file kept beside the assembly.</summary>
public sealed record PackagedCode(string Main, IReadOnlyList<ExtensionCommand> Commands, IReadOnlyDictionary<string, byte[]> Files);

/// <summary>A file icon theme of a package: what the manifest calls it, where its JSON is, and that JSON with every SVG it
/// draws.</summary>
public sealed record PackagedIconTheme(string Id, string Label, string Path, IReadOnlyDictionary<string, byte[]> Files);

/// <summary>A <c>.pext</c> file read whole: a zip with <see cref="ManifestName"/> at its root and the files it names. It is
/// read as data alone, nothing in it run; a package that needs more than this build does is refused, never half taken.</summary>
public sealed record ExtensionPackage(string Id, string Name, string Version, string Publisher, string Description,
    IReadOnlyList<PackagedTheme> Themes, IReadOnlyList<ExtensionSnippet> Snippets, IReadOnlyList<ExtensionFileTemplate> FileTemplates,
    IReadOnlyList<PackagedIconTheme> IconThemes, PackagedCode? Code = null)
{
    public const string ManifestName = "passenger-extension.json";

    public const string Extension = ".pext";

    /// <summary>The most a package's code may unpack to.</summary>
    public const long MostCodeBytes = 128L << 20;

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
        // Every other kind of contribution waits for a later Passenger.
        IReadOnlyList<JsonProperty> contributes = JsonMembers.Properties(root, "contributes");
        if (JsonMembers.Text(JsonMembers.Object(root, "engines"), "api") is { } api && api != Wire.Api
            || contributes.Any(c => c.Name is not ("themes" or "codeColours" or "snippets" or "fileTemplates" or "iconThemes" or "commands")))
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
        (List<ExtensionSnippet>? snippets, Words? unsnipped) = ReadSnippets(file, name, root, zip);
        if (snippets is null)
        {
            return (null, unsnipped);
        }
        (List<ExtensionFileTemplate>? templates, Words? untemplated) = await ReadFileTemplatesAsync(file, root, zip);
        if (templates is null)
        {
            return (null, untemplated);
        }
        (List<PackagedIconTheme>? icons, Words? uniconed) = ReadIconThemes(file, root, zip);
        if (icons is null)
        {
            return (null, uniconed);
        }
        (PackagedCode? program, Words? uncoded) = ReadCode(file, root, zip);
        if (uncoded is not null)
        {
            return (null, uncoded);
        }
        return themes.Count + snippets.Count + templates.Count + icons.Count + (program?.Commands.Count ?? 0) == 0 ? (null, ExtensionWords.NothingIn(name))
            : (new ExtensionPackage(id, name, version!, publisher, JsonMembers.Text(root, "description") ?? string.Empty, themes, snippets, templates, icons, program), null);
    }

    /// <summary>The snippets of every file the manifest names: C#'s alone, Passenger typing no other language's by an
    /// abbreviation.</summary>
    private static (List<ExtensionSnippet>?, Words?) ReadSnippets(string file, string name, JsonElement root, ZipEntries zip)
    {
        List<ExtensionSnippet> snippets = [];
        foreach (JsonElement item in JsonMembers.Items(JsonMembers.Object(root, "contributes"), "snippets"))
        {
            if (JsonMembers.Text(item, "language") is not "csharp")
            {
                return (null, ExtensionWords.NotSupportedYet(name));
            }
            string? path = JsonMembers.Text(item, "path");
            if (path is null || zip.Entry(path) is not { } entry)
            {
                return (null, ExtensionWords.LacksFile(file: file, path: path ?? string.Empty));
            }
            using JsonDocument json = JsonDocument.Parse(entry.Bytes(ZipEntries.MostManifest),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (SnippetFiles.Read(json.RootElement) is not { } read)
            {
                return (null, ExtensionWords.BadSnippets(file: file, path: path));
            }
            snippets.AddRange(read);
        }
        return snippets.GroupBy(s => s.Abbreviation, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { Key: var twice }
            ? (null, ExtensionWords.Twice(file: file, name: twice))
            : (snippets, null);
    }

    private static async Task<(List<ExtensionFileTemplate>?, Words?)> ReadFileTemplatesAsync(string file, JsonElement root, ZipEntries zip)
    {
        List<ExtensionFileTemplate> templates = [];
        foreach (JsonElement item in JsonMembers.Items(JsonMembers.Object(root, "contributes"), "fileTemplates"))
        {
            string? path = JsonMembers.Text(item, "path");
            if (path is null || zip.Entry(path) is not { } entry)
            {
                return (null, ExtensionWords.LacksFile(file: file, path: path ?? string.Empty));
            }
            string? called = JsonMembers.Text(item, "name");
            string extension = Path.GetExtension(path);
            if (string.IsNullOrWhiteSpace(called) || called.Any(char.IsControl) || extension.Length < 2 || !extension[1..].All(char.IsAsciiLetterOrDigit))
            {
                return (null, ExtensionWords.BadFileTemplate(file: file, path: path));
            }
            if (templates.Any(t => t.Name == called))
            {
                return (null, ExtensionWords.Twice(file: file, name: called));
            }
            using StreamReader reader = new(new MemoryStream(entry.Bytes(ZipEntries.MostManifest)));
            templates.Add(new ExtensionFileTemplate(called, extension, await reader.ReadToEndAsync(),
                JsonMembers.Value(item, "declaresType") is { ValueKind: JsonValueKind.True }));
        }
        return (templates, null);
    }

    /// <summary>The code <c>main</c> names with the commands it contributes: every file of the folder it is in. Neither
    /// without the other.</summary>
    private static (PackagedCode?, Words?) ReadCode(string file, JsonElement root, ZipEntries zip)
    {
        string? main = JsonMembers.Text(root, "main");
        IReadOnlyList<JsonElement> contributed = JsonMembers.Items(JsonMembers.Object(root, "contributes"), "commands");
        if (main is null && contributed.Count == 0)
        {
            return (null, null);
        }
        if (main is null || !main.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || !Safe(main) || main.LastIndexOf('/') <= 0)
        {
            return (null, ExtensionWords.BadCode(file));
        }
        List<ExtensionCommand> commands = [];
        foreach (JsonElement item in contributed)
        {
            string? id = JsonMembers.Text(item, "id");
            string? title = JsonMembers.Text(item, "title");
            if (id is not { Length: > 0 and <= 100 } || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-')
                || string.IsNullOrWhiteSpace(title) || title.Any(char.IsControl) || commands.Any(c => c.Id == id))
            {
                return (null, ExtensionWords.BadCode(file));
            }
            commands.Add(new ExtensionCommand(id, title));
        }
        if (zip.Entry(main) is null)
        {
            return (null, ExtensionWords.LacksFile(file: file, path: main));
        }
        string folder = main[..(main.LastIndexOf('/') + 1)];
        Dictionary<string, byte[]> files = new(StringComparer.OrdinalIgnoreCase);
        long left = MostCodeBytes;
        foreach (ZipEntry entry in zip.Entries.Where(e => e.Path.StartsWith(folder, StringComparison.Ordinal) && e.Name.Length > 0))
        {
            if (!Safe(entry.Path))
            {
                return (null, ExtensionWords.BadCode(file));
            }
            byte[] bytes = entry.Bytes(left);
            left -= bytes.Length;
            files[entry.Path] = bytes;
        }
        return (new PackagedCode(main, commands, files), null);

        // A path that stays inside the folder it is unpacked to, on every system.
        static bool Safe(string path) => path.Split('/').All(part => part.Length > 0 && part is not ("." or "..")
            && part.IndexOfAny(['\\', ':']) < 0);
    }

    /// <summary>The file icon themes the manifest contributes, as a VS Code extension's manifest names them, read as one is.</summary>
    private static (List<PackagedIconTheme>?, Words?) ReadIconThemes(string file, JsonElement root, ZipEntries zip)
    {
        (byte[]?, Words?) Read(string path) => zip.Entry(path) is { } entry ? (entry.Bytes(ThemeFiles.MostBytes), null)
            : (null, ExtensionWords.LacksFile(file: file, path: path));

        List<PackagedIconTheme> themes = [];
        List<Words> problems = [];
        foreach (VsCodeIconContribution contributed in VsCodeIconThemes.Contributed(Words.Verbatim(file), root, problems))
        {
            (byte[]? json, Words? missing) = Read(contributed.Path);
            if (json is null)
            {
                return (null, missing);
            }
            ThemeRead<VsCodeIconTheme> read = VsCodeIconThemes.ReadTheme(contributed.Path, contributed.Label, json);
            if (read.Read is not { } theme)
            {
                return (null, read.Refused);
            }
            if (themes.Any(t => t.Id == contributed.Id))
            {
                return (null, ExtensionWords.Twice(file: file, name: contributed.Label));
            }
            (Dictionary<string, byte[]> svgs, _) = VsCodeIconThemes.Svgs(theme, Read);
            svgs[contributed.Path] = json;
            themes.Add(new PackagedIconTheme(contributed.Id, contributed.Label, contributed.Path, svgs));
        }
        return problems.Count > 0 ? (null, problems[0]) : (themes, null);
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
