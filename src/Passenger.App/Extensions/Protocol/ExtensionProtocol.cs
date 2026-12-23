using System.Text.Json;

namespace Passenger.ExtensionProtocol;

/// <summary>What the IDE and the extension host say to each other: one JSON object a line, the IDE asking on the host's
/// standard input and the host answering on its standard output, a request at a time. This file is compiled into both
/// ends, so it takes nothing but the framework.</summary>
public static class Wire
{
    /// <summary>The API version a manifest's <c>engines.api</c> names.</summary>
    public const string Api = "1";

    public static JsonSerializerOptions Options { get; } = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
}

/// <summary>Run a command on a file: its text, and the selection in it as UTF-16 offsets.</summary>
public sealed record ExecuteRequest(int Id, string Command, string FilePath, string Text, int SelectionStart, int SelectionLength);

/// <summary>Text to put in place of a stretch of the text asked about.</summary>
public sealed record ExtensionEdit(int Start, int Length, string Text);

/// <summary>What a command came to: its edits and words for the status bar, or why it failed.</summary>
public sealed record ExecuteResponse(int Id, IReadOnlyList<ExtensionEdit>? Edits = null, string? Message = null, string? Error = null);
