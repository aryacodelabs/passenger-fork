using System.Text.RegularExpressions;

namespace Passenger.App.Extensions;

/// <summary>What an extension's id may be.</summary>
public static partial class ExtensionIds
{
    /// <summary>Whether words are an extension's id: <c>publisher.name</c>, in lower-case letters, digits and hyphens.</summary>
    public static bool Is(string id) => id.Length <= 100 && Ids().IsMatch(id);

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]*\.[a-z0-9][a-z0-9-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Ids();
}
