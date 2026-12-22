# .NET Agent IDE

CLI tools specialized for navigating, understanding, and exploring C# codebases for AI agents.

English | [日本語](README.ja.md)

## Overview

.NET Agent IDE is a CLI tool specialized for AI agents working with C# codebases, inspired by [MoonBit Agent IDE](https://docs.moonbitlang.com/en/stable/toolchain/moonide/). Available as the `dotnet ide` command, it provides high-precision code navigation and editing powered by Roslyn-based semantic analysis.

## Installation

### CLI

.NET 10 or later is required. Install it from NuGet with:

```sh
dotnet tool install --global dotnet-ide
dotnet ide --help
```

### Skills

A [dotnet-ide Skill](skills/dotnet-ide/SKILL.md) for AI agents is also available.

```sh
# GitHub CLI
gh skill install nuskey8/DotnetAgentIde

# skills CLI
npx skills add nuskey8/DotnetAgentIde
```

## Commands

```sh
dotnet ide <command> [arguments] [options]
```

| Command           | Description                                                          |
| ----------------- | -------------------------------------------------------------------- |
| `outline`         | List declarations in a file or workspace                             |
| `symbols`         | Search declarations by name or export a JSONL index                  |
| `definition`      | Show definitions with source context                                 |
| `hover`           | Show types, XML documentation, or overloads                          |
| `references`      | Find symbol usages                                                   |
| `implementations` | Find derived types, interface implementations, or overrides          |
| `diagnostics`     | List compiler errors and warnings                                    |
| `doc`             | Search source declarations and XML documentation                     |
| `analyze`         | Count references to public APIs in this compilation                  |
| `rename`          | Preview identifier rename edits (use `--apply` to write to files)    |

---

### `outline`

Lists declarations in a file or workspace. Omit the file argument to inspect the entire workspace.

```console
$ dotnet ide outline Store.cs --references
Store.cs
    1 | public interface IStore  // 1 reference
    3 |     void Save(string id)  // 0 references
    6 | public class OrderStore : IStore  // 1 reference
    9 |     public string Find(int id)  // 1 reference
   12 |     public string Find(string code)  // 1 reference
   14 |     public void Save(string id)  // 1 reference
   16 |     public void Archive(int id)  // 0 references
   19 | public class Use  // 0 references
   21 |     public void Run(OrderStore store)  // 0 references
```

### `symbols`

Searches declarations by partial match. Use `--jsonl` or `--output` to export an index in JSONL format.

```console
$ dotnet ide symbols Find
Store.cs
   9:19  Method      OrderStore.Find(int)
  12:19  Method      OrderStore.Find(string)
```

### `definition`

Shows the definition of the specified target. Use `--context` to include surrounding lines.

```console
$ dotnet ide definition 'OrderStore.Find(int)' --context 1
Store.cs
  Method  string OrderStore.Find(int)
    8 |     /// <summary>Find an order by its numeric ID.</summary>
>   9 |     public string Find(int id) => $"order-{id}";
      |                   ^^^^
   10 |
```

### `hover`

Shows type information and XML documentation for the specified target. Pass `--overloads` to list overloads by method name or invocation position.

```console
$ dotnet ide hover 'OrderStore.Find(int)'
Store.cs
  Method  string OrderStore.Find(int)
>   9 |     public string Find(int id) => $"order-{id}";
      |                   ^^^^
  summary  Find an order by its numeric ID.
```

```console
$ dotnet ide hover OrderStore.Find --overloads
Store.cs
   9:19  Method      string OrderStore.Find(int id)
  12:19  Method      string OrderStore.Find(string code)
```

### `references`

Finds usages of the specified symbol. Overloads are distinguished by signature.

```console
$ dotnet ide references 'OrderStore.Find(int)'
Store.cs
>  23 |         var a = store.Find(42);
      |                       ^^^^

1 reference.
```

### `implementations`

Finds derived types, interface implementations, or overrides.

```console
$ dotnet ide implementations IStore.Save
Store.cs
  14:17  Method      void OrderStore.Save(string)
```

### `diagnostics`

Lists compiler errors and warnings for a file or the entire workspace.

```console
$ dotnet ide diagnostics Broken.cs
Broken.cs
  Error  CS0246 The type or namespace name 'MissingType' could not be found (are you missing a using directive or an assembly reference?)
>   1 | class Broken : MissingType { }
      |                ^^^^^^^^^^^
```

### `doc`

Searches source declarations and XML documentation. Pass `--external` to search XML documentation in referenced assemblies.

```console
$ dotnet ide doc Find
Store.cs
   9:19  Method      OrderStore.Find(int)
  summary  Find an order by its numeric ID.
  12:19  Method      OrderStore.Find(string)
  summary  Find an order by its code.
```

### `analyze`

Counts references to public APIs in this compilation. Pass `--unused` to show only APIs with zero explicit references.

```console
$ dotnet ide analyze --unused
Store.cs
   3:10  Method      IStore.Save(string)  // 0 references
  16:17  Method      OrderStore.Archive(int)  // 0 references
  19:14  Type        Use  // 0 references
  21:17  Method      Use.Run(OrderStore)  // 0 references
```

### `rename`

Previews identifier rename edits. By default, files are not modified; edits are written to disk as UTF-8 only when `--apply` is specified.

```console
$ dotnet ide rename 'OrderStore.Find(int)' FindById
Store.cs
  Rename  Find -> FindById
>   9 |     public string Find(int id) => $"order-{id}";
      |                   ^^^^
  Rename  Find -> FindById
>  23 |         var a = store.Find(42);
      |                       ^^^^
```

## License

[MIT](LICENSE)
