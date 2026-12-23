# Extensions for Passenger+: design plan

Status: phase 0 built. Written against `main` at `bfc9cad41` (0.5.9).

## Goal

A person installs, updates, disables and removes extensions inside Passenger+, this fork of Passenger, as in Visual Studio,
VS Code or Rider.
Creating extensions happens in a separate app, **Passenger Extension Studio**. The IDE gains no authoring tools.

## What the code gives us today

| Piece | Where | What it means for extensions |
|---|---|---|
| Every action is an `IdeAction` in `ActionRegistry` | `src/Passenger.App/ActionRegistry.cs` | Extension commands plug straight in, and get menus, keys, Find Action and agent access. |
| Tool windows are added with `Dock.Add` | `src/Passenger.App/Docking/ToolWindow.cs` | A clean registration point. Window ids are kept in saved layouts, so they must stay stable. |
| VS Code themes and icon themes from Open VSX, read as data only | `src/Passenger.App/Theme/OpenVsx.cs`, `VsCodeThemes.cs` | Download, size check and `.vsix` reading already exist. |
| Languages are fixed `static readonly` entries; `LanguageService` is a closed enum | `src/Passenger.Languages/Language.cs` | Must become an open registry before an extension can add a language. |
| Web language servers are a fixed list, `WebServers.All` | `src/Passenger.App/Web/WebServers.cs` | Same: must accept servers at run time. |
| An LSP client and a DAP protocol library | `src/Passenger.Lsp`, `src/Passenger.Dap` | Reusable for contributed servers. The DAP side needs a check that it can drive an adapter other than Passenger's own. |
| Child processes, workspace trust, state, localized words | `ChildProcesses`, `WorkspaceTrust`, `StateDocument`, `.resx` | Extensions must go through all four. |

Before phase 0 there was no plugin loader and no stable public API. Many types are `public`, but nothing promises they
stay as they are.

## Decisions

### 1. Extension code runs in its own process

A new `Passenger.ExtensionHost` program runs an extension's .NET code and talks to the IDE over JSON-RPC on pipes
(StreamJsonRpc, already used by the LSP client). One process per active extension.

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

### 2. Declarative first

Most of the value needs no code: themes, grammars, snippets, file templates, language servers. These are read as data,
which is safe and cheap.

### 3. No compatibility with other IDEs' extensions

VS Code, Visual Studio and Rider extensions are not supported. Passenger+ has its own format and, later, its own
marketplace. (The theme explorer and Add from File, which Passenger already has, still read VS Code themes.)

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
  "activation": ["onCommand:hello.say", "onLanguage:toml"],
  "permissions": ["workspace.read", "editor.write"],
  "contributes": {
    "commands": [{ "id": "hello.say", "title": "Say Hello", "menu": "Tools" }],
    "languages": [],
    "grammars": [],
    "snippets": [],
    "themes": [],
    "fileTemplates": [],
    "languageServers": [],
    "debugAdapters": [],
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
| `Passenger.Extensibility` | Private repository | The SDK an extension compiles against (phase 3). |
| `Passenger.ExtensionHost` | Private repository | Loads one extension and speaks the protocol (phase 3). |

Phase 3 has to settle how the public IDE starts a private host: the protocol is public, and the IDE must build and run
without the host.

## What phase 0 does

- A package is a zip, `<anything>.pext`, with `passenger-extension.json` at its root.
- It may contribute `themes` and `codeColours`, each `{"path": "…"}` to a Passenger theme file in the zip. A package with
  `main` or any other contribution is refused.
- Settings › Extensions installs from a file (asking first), turns extensions on or off and uninstalls, at once. Only the
  person can, never an agent.
- Each extension's themes are kept as a theme source of their own, and offered beside the others in Appearance.

## Extension Studio

A separate Avalonia app in the private repository, built on `Passenger.Extensions` and
`Passenger.Extensibility`, plus a `passenger-ext` command line tool with the same functions.

It does:

- New extension from a template (theme, language, language server, command, tool window)
- A form-based manifest editor with live validation
- Previews for themes, grammars and snippets
- Run and debug in an isolated Passenger (`--extension-dev <folder>` with its own `PASSENGER_SETTINGS`)
- Package to `.pext`, and publish

It does **not** include a code editor. Code is written in Passenger or any editor; building a second IDE would cost far
more than the extension system itself.

The IDE needs two small things for the Studio: the `--extension-dev` flag and an extension log.

## Phases

| Phase | Size | Delivers | Done when |
|---|---|---|---|
| 0. Foundations (built) | M | Manifest, `.pext`, install from file, enable, disable, uninstall, Extensions page | A theme packaged as `.pext` installs, applies, survives a restart and uninstalls cleanly. |
| 1. Declarative | M to L | Open language registry; grammars, snippets, file templates, themes, icons | A TOML-like sample language colors and offers snippets with no code. |
| 2. Servers | M | Contributed language servers and debug adapters | A sample language shows diagnostics and completion from its server. |
| 3. Code extensions | L | Host process, SDK, commands, menus, keys, settings, editor and workspace API | A sample command edits the open file as one undo step; killing its host leaves the IDE running. |
| 4. UI | L | Declarative tool windows and web views | A sample tool window follows the theme and keeps its place after a restart. |
| 5. Marketplace | M | A static JSON index in a Git repository, signed packages, updates | A published update is offered, verified and installed. |
| Studio | L | CLI after phase 0, app after phase 1, debugging after phase 3 | A new person creates, tests and installs an extension using only the Studio and an editor. |

Sizes are relative, not time estimates.

## Rules of this repository the work must respect

- Every program is started through `ChildProcesses`.
- Extension code runs only after the person allows that extension; folder-provided servers also need folder trust.
- Agents cannot install or allow an extension; only the person can.
- Secrets never go on a command line.
- Words come from `.resx`, colors from theme tokens, and each action is an `IdeAction`.
- **"No link to or download of software Passenger doesn't make"** (`CLAUDE.md`, held by `RefusalsTests`) conflicts with
  a marketplace of other people's code. Phase 5 needs that rule changed in the fork, explicitly and narrowly.

## Risks

- **Upstream may build its own extension system**, which would leave two incompatible ones. A title search of its issues
  found no such plan. Asking the maintainer first is cheap. Upstream takes pull requests only for `help wanted` issues.
- **A public API is a promise.** Keep phase 3's surface small and versioned.
- **Supply chain.** A marketplace needs publisher identity, signatures and a way to block a bad version.
- **Memory.** One .NET process per extension adds up. Activate only on demand, and measure in phase 3.

## Later

- Rebrand to Passenger+ before any build is shipped: its own settings folder and app identity, and its own update feed
  (an installed build still reads the original Passenger's releases).
