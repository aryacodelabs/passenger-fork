using Passenger.App.Extensions;
using Passenger.App.Run;
using Passenger.App.Workspace;
using Passenger.Core;
using Passenger.ExtensionProtocol;
using Passenger.Text;

namespace Passenger.App;

/// <summary>The commands of the extensions that are on, each an action of the window: in the Tools menu and Find Action,
/// run in the extension's host on the file shown, its edits applied as one step of undo.</summary>
public sealed partial class MainWindow
{
    /// <summary>The ids of the extension actions this window has registered.</summary>
    private readonly List<string> extensionActions = [];

    private int extensionRequests;

    private void AddExtensionCommands()
    {
        ExtensionContent.Changed += SyncExtensionCommands;
        Closed += (_, _) => ExtensionContent.Changed -= SyncExtensionCommands;
        SyncExtensionCommands();
    }

    private void SyncExtensionCommands()
    {
        foreach (string id in extensionActions)
        {
            actions!.Remove(id);
        }
        extensionActions.Clear();
        int order = 0;
        foreach (LoadedCommand command in ExtensionContent.Commands)
        {
            string id = $"extension.{command.Extension}.{command.Id}";
            actions!.Add(new IdeAction(id, Words.Verbatim(command.Title), ActionGroups.Ide, context => RunExtensionCommand(command, context))
            {
                Menus = [new MenuPlace("Tools", 7, order++)],
                WhyNot = context => context.File is null ? Refusals.NoFile
                    : context.ReadOnlyWhy ?? (ExtensionHosts.Present ? null : ExtensionWords.NoHost),
            });
            extensionActions.Add(id);
        }
        if (menuBar is not null)
        {
            BuildMenuBar();
        }
    }

    private void RunExtensionCommand(LoadedCommand command, ActionContext context)
    {
        OpenDocument file = context.File!;
        Editor.CodeEditor editor = context.Editor;
        TextDocument document = editor.Document;
        Selection chosen = editor.Selections.Primary;
        ExecuteRequest request = new(++extensionRequests, command.Id, file.FilePath ?? string.Empty, document.Snapshot.ToString(), chosen.Start, chosen.Length);
        IdeErrors.Observe(ApplyAsync(command, request, editor, document, document.Version));
    }

    private async Task ApplyAsync(LoadedCommand command, ExecuteRequest request, Editor.CodeEditor editor, TextDocument document, int version)
    {
        (ExecuteResponse? answer, Words? why) = await BackgroundWork.Run(() =>
            ExtensionHosts.ExecuteAsync(command.Extension, command.Title, command.Assembly, request));
        if (answer is null)
        {
            status.Say(why!, ProblemSeverity.Warning);
            return;
        }
        if (answer.Edits is { Count: > 0 } asked)
        {
            if (editor.Document != document || document.Version != version)
            {
                status.Say(Refusals.NotAppliedEditedMeanwhile(Words.Verbatim(command.Title), [Path.GetFileName(request.FilePath)]), ProblemSeverity.Warning);
                return;
            }
            if (EditsOf(asked, request.Text.Length) is not { } edits)
            {
                status.Say(ExtensionWords.BadEdits(command.Title), ProblemSeverity.Warning);
                return;
            }
            editor.ApplyPlan(new EditPlan(edits, TextEditing.MapThrough(editor.Selections, edits), EditKind.Other));
        }
        if (answer.Message is { Length: > 0 } message)
        {
            status.Say(Words.Verbatim(message), null);
        }
    }

    /// <summary>A host's edits in the order a plan takes them; null where one lies outside the text or over another.</summary>
    private static List<TextEdit>? EditsOf(IReadOnlyList<ExtensionEdit> asked, int length)
    {
        List<TextEdit> edits = [];
        int end = 0;
        foreach (ExtensionEdit edit in asked.OrderBy(e => e.Start))
        {
            if (edit.Text is null || edit.Start < end || edit.Length < 0 || edit.Start > length - edit.Length)
            {
                return null;
            }
            end = edit.Start + edit.Length;
            edits.Add(new TextEdit(edit.Start, edit.Length, edit.Text));
        }
        return edits;
    }
}
