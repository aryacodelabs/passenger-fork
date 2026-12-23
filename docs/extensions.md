# Extensions for Passenger+: design plan

Status: phases 0 and 1 built (XAML snippets excepted). Written against `main` at `bfc9cad41` (0.5.9).

## Goal

A person installs, updates, disables and removes extensions inside Passenger+, this fork of Passenger, as in Visual Studio,
VS Code or Rider.
Passenger+ is for C# developers: extensions serve C# and .NET work, and add no programming languages.
Creating extensions happens in a separate app, **Passenger Extension Studio**. The IDE gains no authoring tools.

## What the code gives us today

| Piece | Where | What it means for extensions |
|---|---|---|
| Every action is an `IdeAction` in `ActionRegistry` | `src/Passenger.App/ActionRegistry.cs` | Extension commands plug straight in, and get menus, keys, Find Action and agent access. |
| Tool windows are added with `Dock.Add` | `src/Passenger.App/Docking/ToolWindow.cs` | A clean registration point. Window ids are kept in saved layouts, so they must stay stable. |
| VS Code themes and icon themes, read as data only | `src/Passenger.App/Theme/OpenVsx.cs`, `VsCodeThemes.cs` | Already there, through the theme explorer and Add from File. |
| Live templates, and `dotnet new` templates | `src/Passenger.App/CSharp`, `src/Passenger.App/Templates` | What an extension's snippets and file templates join. |
| Child processes, workspace trust, state, localized words | `ChildProcesses`, `WorkspaceTrust`, `StateDocument`, `.resx` | Extensions must go through all four. |

Before phase 0 there was no plugin loader and no stable public API. Many types are `public`, but nothing promises they
stay as they are.

## Decisions

### 1. Extension code runs in its own process

A `Passenger.ExtensionHost` program runs an extension's .NET code and talks to the IDE over its standard input and
output, one JSON object a line, one request at a time (the wire is small enough to need no RPC library). One process per
active extension.

| | Out of process (chosen) | In process (`AssemblyLoadContext`) |
|---|---|---|
| A crash or hang | Ends the extension | Ends or freezes the IDE |
| API stability | A versioned protocol | Every internal type extensions touch |
| Dependency clashes | None | Avalonia, Roslyn and others must match |
| Unload and update | End the process | Unreliable |
| Custom UI | Limited, see below | Anything |

**The cost:** extensions cannot draw inside the editor or hand Avalonia controls to the IDE. They describe trees,
lists, tables, forms and Markdown that Passenger draws in its own style, or use a web view
(`Avalonia.Controls.WebView`, already allowed).

A separate process is **not a sandbox**. An extension runs with the person's own rights. Manifest permissions limit
what it can ask of the IDE, not what it can do to the machine, and the install dialog must say so.

### 2. Content first

Snippets, file templates, themes and icons need no code. They are read as data, which is safe and cheap.

### 3. No new languages, and VS Code data only

Extensions add no programming languages, grammars or language servers. Analyzers and refactorings for C# already come
as NuGet packages, so extensions don't repeat them.

VS Code compatibility stops at data: color and icon themes, and C# and XAML snippets. No VS Code extension code runs,
and Visual Studio and Rider extensions are not supported. Passenger+ has its own format and, later, its own marketplace.

### 4. Keep the fork mergeable

Upstream made about 4,100 commits in the 30 days to 2026-12-23. New work goes into new projects, and existing files get
small, marked hook points. Merge from upstream at least weekly.

## Package format

A `.pext` file is a zip with `passenger-extension.json` at its root.

```json
{
  "id": "aryacodelabs.hello",
  "name": "Hello",
  "version": "1.0.0",
  "publisher": "aryacodelabs",
  "engines": { "passenger": ">=0.6.0", "api": "1" },
  "main": "bin/Hello.dll",
  "activation": ["onCommand:hello.say"],
  "permissions": ["workspace.read", "editor.write"],
  "contributes": {
    "commands": [{ "id": "hello.say", "title": "Say Hello", "menu": "Tools" }],
    "snippets": [],
    "themes": [],
    "codeColours": [],
    "fileTemplates": [],
    "iconThemes": [],
    "toolWindows": [],
    "settings": []
  }
}
```

Ids are prefixed with the extension's id, so two extensions cannot collide. Titles can carry per-language files; an
extension without them shows its own text as written.

## Public and private

Extensions are written in C# only; other languages are later scope.

| Part | Where | Holds |
|---|---|---|
| The installer | Public, this fork: `src/Passenger.App/Extensions/` | Reading a `.pext`, install, turn on or off, uninstall, the Extensions page. It depends on nothing private. |
| `Passenger.Extensions` | Private repository | Creating extensions: validation and packing for authors. |
| `Passenger.Extensibility` | Private repository | The SDK an extension compiles against (phase 2). |
| `Passenger.ExtensionHost` | Private repository | Loads one extension and speaks the protocol (phase 2). |

The protocol is public (`src/Passenger.App/Extensions/Protocol/`) and the host compiles that same file. Installers carry
the host beside the app, in `extension-host/`; a build from public source alone has none, and greys extension commands
saying so. `PASSENGER_EXTENSION_HOST` names another host's assembly, for developing it.

## What is built

- A package is a zip, `<anything>.pext`, with `passenger-extension.json` at its root. One with any contribution not
  listed here, or another `engines.api` than `1`, is refused.
- Settings › Extensions installs from a file (asking first), turns extensions on or off and uninstalls, at once. Only the
  person can, never an agent.

| `contributes` | Each entry | What it does |
|---|---|---|
| `themes`, `codeColours` | `{"path"}`: a Passenger theme file | Offered in Appearance, as a source of the extension's own. |
| `snippets` | `{"language": "csharp", "path"}`: a VS Code snippet file | Live templates: the prefix and Tab, or completion. One using `$TM_SELECTED_TEXT` is offered by Surround With too. |
| `fileTemplates` | `{"name", "path", "declaresType"}`: a text file | Listed in New Item. `$name$` and `$namespace$` are filled in; the file's extension is the made file's. |
| `iconThemes` | `{"id", "label", "path"}`, as a VS Code extension's manifest names them | Chosen under **File icons** on the Extensions page, over the color theme's own icons. |

**Code.** `main` names the entry assembly, in a folder of the package; `commands` (`{"id", "title"}`) are what it does.
Installing asks first, saying the code runs with the person's rights. The folder is unpacked under Passenger's state
folder. Each command is in Tools and Find Action; it gets the shown file's text and selection, and its edits are applied
as one step of undo, or not at all where the file changed meanwhile. A host that crashes, or takes over 30 seconds, is
ended and the next command starts another.

**Not built yet of code:** shortcuts, settings, the solution API, `menu`, `activation`, `permissions`, per-language
titles, and putting the host into the installers.

A snippet may be typed anywhere unless its entry says where: `"passenger.contexts": ["statement", "member", "type"]`.
A shortcut Passenger or the person already uses stays theirs.

**Not built:** XAML snippets (Passenger types XAML templates only through Surround With, so this needs its own expansion),
and taking snippets or icons straight from a `.vsix`. Another Passenger process already open sees a change only after a
restart.
## Extension Studio

A separate Avalonia app in the private repository, built on `Passenger.Extensions` and
`Passenger.Extensibility`, plus a `passenger-ext` command line tool with the same functions.

It does:

- New extension from a template (theme, snippets, command, tool window)
- A form-based manifest editor with live validation
- Previews for themes and snippets
- Run and debug in an isolated Passenger (`--extension-dev <folder>` with its own `PASSENGER_SETTINGS`)
- Package to `.pext`, and publish

It does **not** include a code editor. Code is written in Passenger or any editor; building a second IDE would cost far
more than the extension system itself.

The IDE needs two small things for the Studio: the `--extension-dev` flag and an extension log.

## Phases

| Phase | Size | Delivers | Done when |
|---|---|---|---|
| 0. Foundations (built) | M | Manifest, `.pext`, install from file, enable, disable, uninstall, Extensions page | A theme packaged as `.pext` installs, applies, survives a restart and uninstalls cleanly. |
| 1. Content (built) | S to M | C# snippets and live templates, file templates, icon themes (XAML snippets still to do) | A pack of snippets and a file template work after installing, with no code. |
| 2. Code extensions | L | Host process, SDK, commands, menus, keys, settings, editor and solution API | A sample command edits the open file as one undo step; killing its host leaves the IDE running. |
| 3. Tool windows | L | Declarative tool windows and web views | A sample tool window follows the theme and keeps its place after a restart. |
| 4. Marketplace | M | A static JSON index in a Git repository, signed packages, updates | A published update is offered, verified and installed. |
| Studio | L | CLI after phase 0, app after phase 1, debugging after phase 2 | A new person creates, tests and installs an extension using only the Studio and an editor. |

Sizes are relative, not time estimates.

## Rules of this repository the work must respect

- Every program is started through `ChildProcesses`.
- Extension code runs only after the person allows that extension.
- Agents cannot install or allow an extension; only the person can.
- Secrets never go on a command line.
- Words come from `.resx`, colors from theme tokens, and each action is an `IdeAction`.
- **"No link to or download of software Passenger doesn't make"** (`CLAUDE.md`, held by `RefusalsTests`) conflicts with
  a marketplace of other people's code. Phase 4 needs that rule changed in the fork, explicitly and narrowly.

## Risks

- **Upstream may build its own extension system**, which would leave two incompatible ones. A title search of its issues
  found no such plan. Asking the maintainer first is cheap. Upstream takes pull requests only for `help wanted` issues.
- **A public API is a promise.** Keep phase 2's surface small and versioned.
- **Supply chain.** A marketplace needs publisher identity, signatures and a way to block a bad version.
- **Memory.** One .NET process per extension adds up. Activate only on demand, and measure in phase 2.

## Later

- Rebrand to Passenger+ before any build is shipped: its own settings folder and app identity, and its own update feed
  (an installed build still reads the original Passenger's releases).
