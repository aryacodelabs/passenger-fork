using System.Globalization;
using System.Text;
using System.Text.Json;
using Passenger.App.CSharp;
using Passenger.Core;
using Passenger.Languages.CSharp;

namespace Passenger.App.Extensions;

/// <summary>A VS Code snippet file read as live templates: each entry's prefix, body and description, the body's stops
/// written in the live template syntax. <c>passenger.contexts</c> says where one may be typed (statement, member, type),
/// everywhere when left out.</summary>
public static class SnippetFiles
{
    private const int LongestAbbreviation = 50;

    private const int LongestBody = 64 * 1024;

    /// <summary>The snippets of a file's root object; null where an entry is none this build can take whole.</summary>
    public static List<ExtensionSnippet>? Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        List<ExtensionSnippet> snippets = [];
        foreach (JsonProperty entry in root.EnumerateObject())
        {
            IReadOnlyList<string>? prefixes = Strings(JsonMembers.Value(entry.Value, "prefix"));
            IReadOnlyList<string>? lines = Strings(JsonMembers.Value(entry.Value, "body"));
            TemplateScope? scope = Scope(JsonMembers.Value(entry.Value, "passenger.contexts"));
            if (prefixes is null || lines is null || scope is null)
            {
                return null;
            }
            string body = string.Join('\n', lines).Replace("\r\n", "\n", StringComparison.Ordinal);
            if (body.Length > LongestBody)
            {
                return null;
            }
            (string text, List<TemplateVariable> variables, bool surrounds) = Converted(body);
            foreach (string prefix in prefixes)
            {
                if (prefix.Length is 0 or > LongestAbbreviation || prefix.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
                {
                    return null;
                }
                snippets.Add(new ExtensionSnippet(prefix, JsonMembers.Text(entry.Value, "description") ?? entry.Name, text, scope.Value, surrounds, variables));
            }
        }
        return snippets;
    }

    /// <summary>A string, or an array of them; null for anything else.</summary>
    private static List<string>? Strings(JsonElement? value)
    {
        if (value is { ValueKind: JsonValueKind.String } one)
        {
            return [one.GetString()!];
        }
        return value is { ValueKind: JsonValueKind.Array } many && many.GetArrayLength() > 0 && many.EnumerateArray().All(v => v.ValueKind == JsonValueKind.String)
            ? [.. many.EnumerateArray().Select(v => v.GetString()!)]
            : null;
    }

    private static TemplateScope? Scope(JsonElement? contexts)
    {
        if (contexts is null)
        {
            return TemplateScope.Statement | TemplateScope.Member | TemplateScope.Type;
        }
        TemplateScope scope = TemplateScope.None;
        foreach (string name in Strings(contexts) ?? [])
        {
            switch (name)
            {
                case "statement":
                    scope |= TemplateScope.Statement;
                    break;
                case "member":
                    scope |= TemplateScope.Member;
                    break;
                case "type":
                    scope |= TemplateScope.Type;
                    break;
                default:
                    return null;
            }
        }
        return scope == TemplateScope.None ? null : scope;
    }

    /// <summary>A body in the live template syntax, with the variables Tab visits by their numbers, and whether it wraps
    /// the code chosen.</summary>
    private static (string Text, List<TemplateVariable> Variables, bool Surrounds) Converted(string body)
    {
        StringBuilder text = new();
        SortedDictionary<int, string> stops = [];
        List<TemplateVariable> named = [];
        bool surrounds = false;
        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (c == '\\' && i + 1 < body.Length && body[i + 1] is '$' or '}' or '\\')
            {
                Literal(text, body[++i]);
                continue;
            }
            if (c != '$' || !Placeholder(body, i, out int end, out string key, out string fallback))
            {
                Literal(text, c);
                continue;
            }
            i = end;
            if (int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            {
                if (number == 0)
                {
                    text.Append("$END$");
                    continue;
                }
                if (!stops.TryGetValue(number, out string? known) || known.Length == 0)
                {
                    stops[number] = fallback;
                }
                text.Append(CultureInfo.InvariantCulture, $"$V{number}$");
                continue;
            }
            switch (key)
            {
                case "TM_SELECTED_TEXT":
                    surrounds = true;
                    text.Append("$SELECTION$");
                    break;
                case "TM_FILENAME_BASE":
                    Macro("FILE", "getFileNameWithoutExtension");
                    break;
                case "TM_FILENAME":
                    Macro("FILENAME", "getFileName");
                    break;
                default:
                    foreach (char written in fallback)
                    {
                        Literal(text, written);
                    }
                    break;
            }
        }
        return (text.ToString(), [.. stops.Select(s => new TemplateVariable(string.Create(CultureInfo.InvariantCulture, $"V{s.Key}"), "constant", s.Value)), .. named], surrounds);

        void Macro(string name, string macro)
        {
            text.Append('$').Append(name).Append('$');
            if (named.All(v => v.Name != name))
            {
                named.Add(new TemplateVariable(name, macro, Editable: false));
            }
        }
    }

    private static void Literal(StringBuilder text, char c)
    {
        if (c == '$')
        {
            text.Append('$');
        }
        text.Append(c);
    }

    /// <summary>A <c>$1</c>, <c>$NAME</c>, <c>${1:words}</c> or <c>${1|a,b|}</c> starting at a dollar: the index of its
    /// last character, its number or name, and the words it starts with (nested ones read as their words).</summary>
    private static bool Placeholder(string body, int at, out int end, out string key, out string fallback)
    {
        (end, key, fallback) = (at, string.Empty, string.Empty);
        int i = at + 1;
        bool braced = i < body.Length && body[i] == '{';
        i += braced ? 1 : 0;
        int start = i;
        while (i < body.Length && (char.IsAsciiLetterOrDigit(body[i]) || body[i] == '_'))
        {
            i++;
        }
        key = body[start..i];
        if (key.Length == 0)
        {
            return false;
        }
        if (!braced)
        {
            end = i - 1;
            return true;
        }
        int rest = i;
        for (int depth = 1; i < body.Length; i++)
        {
            if (body[i] == '\\')
            {
                i++;
            }
            else if (body[i] == '{')
            {
                depth++;
            }
            else if (body[i] == '}' && --depth == 0)
            {
                end = i;
                fallback = Words(body[rest..i]);
                return true;
            }
        }
        return false;
    }

    /// <summary>The words a placeholder starts with, from what follows its number or name.</summary>
    private static string Words(string rest)
    {
        if (rest.StartsWith('|'))
        {
            return rest.Trim('|').Split(',')[0];
        }
        if (!rest.StartsWith(':'))
        {
            return string.Empty;
        }
        StringBuilder words = new();
        for (int i = 1; i < rest.Length; i++)
        {
            if (rest[i] == '\\' && i + 1 < rest.Length)
            {
                words.Append(rest[++i]);
            }
            else if (rest[i] == '$' && i + 1 < rest.Length && rest[i + 1] == '{')
            {
                int colon = rest.IndexOf(':', i + 2);
                i = colon < 0 ? rest.Length : colon;
            }
            else if (rest[i] != '}')
            {
                words.Append(rest[i]);
            }
        }
        return words.ToString();
    }
}
