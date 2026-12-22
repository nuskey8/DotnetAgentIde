---
name: dotnet-ide
description: >-
  Navigate C# code with the Roslyn-backed dotnet ide CLI. Use for resolving
  overloads, tracing references and interface implementations, inspecting
  public API usage, or previewing and applying a requested symbol rename.
  Exclude general C# syntax questions, SDK setup, and build troubleshooting.
---

# C# navigation with dotnet ide

Start with the symbol or source location the user supplied. If only a name
fragment is known, narrow the candidates before reading entire files.

## Choose the compilation

Run from the target repository. Check `dotnet ide --help` if the tool or
command set is uncertain. If unavailable, use the repository's existing C#
language tooling and state any limits on the result.

- Prefer `--project path/to/App.csproj` for binding, diagnostics, and edits.
  Use a restored project with its referenced projects built. MSBuild can
  execute project targets, so use this option only with trusted inputs.
- Use a trusted `.sln` or `.slnx` to discover consumers across projects.
  The CLI combines sources and references into one compilation. Confirm
  ambiguous results in the owning project.
- Omit `--project` for loose files. This scans C# sources under the working
  directory and can miss project references, implicit imports, and build symbols.

## Resolve the target

Use `--json` for structured results. Paths are relative to the working
directory. Pass a returned `path:line:column` directly to the next command.
Lines and columns are one-based, and columns count UTF-16 code units.

| Question                             | Example                                                               |
| ------------------------------------ | --------------------------------------------------------------------- |
| What does the file declare?          | `dotnet ide outline Orders.cs --references --json`                    |
| Which declaration matches?           | `dotnet ide symbols OrderStore.Find --limit 10 --json`                |
| Which overload binds here?           | `dotnet ide hover Orders.cs:8:35 --json`                              |
| Where is the implementation?         | `dotnet ide implementations IStore.Save --json`                       |
| What does a referenced API document? | `dotnet ide doc System.String.StartsWith --external --limit 3 --json` |

`symbols` performs a case-insensitive substring search. Exact targets are
case-sensitive. For overloads, use `hover OrderStore.Find --overloads` and
quote the selected C# signature. Use a source position for locals and shadowed
names. Refresh positions after edits.

```sh
dotnet ide definition 'OrderStore.Find(int)' --project Shop.csproj --context 2 --json
dotnet ide references 'OrderStore.Find(int)' --project Shop.csproj --limit 20 --json
```

Follow additional pages with `--offset` before claiming a complete result.
For an interface call, inspect both the contract and the implementing member.
References bind to the compile-time symbol. A zero count from `analyze --unused`
alone cannot establish that a public API is safe to delete. Check external
consumers, reflection, serialization, and generated code when relevant.

## Rename and verify

For an impact assessment, stop at the preview. For a requested edit, inspect
the proposed files, overload, and replacement spans before applying it.

```sh
dotnet ide rename 'OrderStore.Find(int)' FindById --project Shop.csproj --json
```

Repeat the reviewed command with `--apply` only when the requested change
covers those edits. If the CLI rejects a linked declaration or a conflict,
use a binding-aware refactoring tool or report the blocker. Avoid a global
text replacement.

Review the diff and run the repository's build and relevant tests. Inspect
the returned entries from `dotnet ide diagnostics --project Shop.csproj --json`
even on exit code 0. The CLI skips source generators and analyzers. Resolve
disagreements against the actual build. Report the scope searched, relevant
file locations, and any verification gaps.
