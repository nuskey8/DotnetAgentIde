# .NET Agent IDE

CLI tools specialized for navigating, understanding, and exploring C# codebases for AI agents.

[English](README.md) | 日本語

## 概要

.NET Agent IDEは[MoonBit Agent IDE](https://docs.moonbitlang.com/ja/stable/toolchain/moonide/)にインスパイアされた、AIエージェントがC#のコードベースを扱うことに特化したCLIツールです。`dotnet ide`コマンドとして、Roslynベースの意味解析を用いた高精度なコード探索・編集の機能を提供します。

## インストール

### CLI

インストールには.NET 10以上が必要です。NuGetから以下を実行して入手できます。

```sh
dotnet tool install --global dotnet-ide
dotnet ide --help
```

### Skills

AIエージェント向けの [dotnet-ide Skill](skills/dotnet-ide/SKILL.md) も合わせて提供されています。

```sh
# GitHub CLI
gh skill install nuskey8/DotnetAgentIde

# skills CLI
npx skills add nuskey8/DotnetAgentIde
```

## コマンド一覧

```sh
dotnet ide <command> [arguments] [options]
```

| コマンド          | 説明                                                                |
| ----------------- | ------------------------------------------------------------------- |
| `outline`         | ファイルまたはワークスペース内の宣言一覧を表示                      |
| `symbols`         | 名前による宣言の検索、またはJSONLインデックスのエクスポート         |
| `definition`      | 定義箇所をソースのコンテキスト付きで表示                            |
| `hover`           | 型・XMLドキュメント・オーバーロード一覧を表示                       |
| `references`      | シンボルの参照箇所を検索                                            |
| `implementations` | 派生型・インターフェース実装・オーバーライドを検索                  |
| `diagnostics`     | コンパイラのエラーと警告を一覧表示                                  |
| `doc`             | ソース宣言とXMLドキュメントを検索                                   |
| `analyze`         | このコンパイル内での公開APIの参照数を集計                           |
| `rename`          | 識別子のリネーム差分をプレビュー（`--apply` でファイルに適用） |

---

### `outline`

ファイルまたはワークスペース内の宣言を一覧表示します。ファイルを省略するとワークスペース全体が対象になります。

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

部分一致で宣言を検索します。`--jsonl` や `--output` でJSONL形式のインデックスを出力できます。

```console
$ dotnet ide symbols Find
Store.cs
   9:19  Method      OrderStore.Find(int)
  12:19  Method      OrderStore.Find(string)
```

### `definition`

指定したターゲットの定義箇所を表示します。`--context` で前後の行を含めることができます。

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

指定したターゲットの型情報やXMLドキュメントを表示します。`--overloads` を指定すると、メソッド名や呼び出し位置からオーバーロード一覧を取得できます。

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

指定したシンボルの参照箇所を検索します。オーバーロードはシグネチャ単位で区別されます。

```console
$ dotnet ide references 'OrderStore.Find(int)'
Store.cs
>  23 |         var a = store.Find(42);
      |                       ^^^^

1 reference.
```

### `implementations`

派生型、インターフェース実装、またはオーバーライドを検索します。

```console
$ dotnet ide implementations IStore.Save
Store.cs
  14:17  Method      void OrderStore.Save(string)
```

### `diagnostics`

ファイルまたはワークスペース全体のコンパイラエラーと警告を一覧表示します。

```console
$ dotnet ide diagnostics Broken.cs
Broken.cs
  Error  CS0246 型または名前空間の名前 'MissingType' が見つかりませんでした (using ディレクティブまたはアセンブリ参照が指定されていることを確認してください)
>   1 | class Broken : MissingType { }
      |                ^^^^^^^^^^^
```

### `doc`

ソース内の宣言とXMLドキュメントを検索します。`--external` を指定すると参照アセンブリのXMLドキュメントを検索できます。

```console
$ dotnet ide doc Find
Store.cs
   9:19  Method      OrderStore.Find(int)
  summary  Find an order by its numeric ID.
  12:19  Method      OrderStore.Find(string)
  summary  Find an order by its code.
```

### `analyze`

このコンパイル内での公開APIの参照数を集計します。`--unused` を指定すると、明示的な参照が0件のAPIのみを表示します。

```console
$ dotnet ide analyze --unused
Store.cs
   3:10  Method      IStore.Save(string)  // 0 references
  16:17  Method      OrderStore.Archive(int)  // 0 references
  19:14  Type        Use  // 0 references
  21:17  Method      Use.Run(OrderStore)  // 0 references
```

### `rename`

識別子のリネームによる変更箇所をプレビューします。デフォルトではファイルを書き換えず、`--apply` を指定したときのみUTF-8でディスクに書き込みます。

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

## ライセンス

[MIT](LICENSE)
