# Cpp2CS

C++ のヘッダーを解析して、C# から使うための定義（P/Invoke、COM インターフェース、構造体、列挙型、定数、GUID）を出力するツールです。解析には [CppAst](https://github.com/xoofx/CppAst.NET) を使っています。

## 作った理由

Windows の API を C# から使う定義は、[CsWin32](https://github.com/microsoft/CsWin32) でも作れます。それでも自作したのは、次の2つのためです。

- **CsWin32 で出力できないものに対応する**: CsWin32 が出力できるのは、用意されたメタデータにあるものです。Cpp2CS はヘッダーを直接読むので、GameInput のように別に配布されている SDK や、自作の C++ ライブラリからも出力できます
- **COM の定義を好みの形にする**: 関数の並び（vtable）がそのまま見える、単純な構造体として出力します。参照は `ComPtr<T>` で持ち、`using` で解放します。実行時のマーシャリングに頼らないので、NativeAOT でも使えます

```csharp
using var item = new ComPtr<IShellItem2>();
var iid = IShellItem2.IID;
Shell32.SHCreateItemFromIDList(pidl, &iid, (void**)item.Address).ThrowIfFailed();
item.Value->GetUInt64(&key, &size);
```

## 使い方

必要なもの:

- Windows x64
- .NET 10 SDK
- Visual Studio の C++ ツールと Windows SDK（解析するヘッダー）

設定ファイルに出力したいものを書いて実行します。設定ファイルを省略すると、カレントフォルダの `Cpp2CS.config.json` を使います。

```powershell
dotnet run -- Cpp2CS_ShellApi.config.json
```

- 設定ファイル、`OutputFile`、`"..."` で指定したヘッダーの相対パスは、カレントフォルダが基準です
- 解析に失敗した場合は、原因を表示して終了コード 1 を返します
- 設定に書いた名前がヘッダーに見つからない場合などは、警告を表示して出力を続けます

## 設定

```json
{
  "Namespace": "Sample.Interop",
  "Includes": [ "<shlobj_core.h>", "\"C:/sdk/include/GameInput.h\"" ],
  "ComInterfaces": [ "IShellItem" ],
  "ConstantsAllow": { "RuleType": "startsWith", "SearchList": [ "SFGAO_", "SIGDN", "SICHINTF" ] },
  "DllImport": {
    "DllInfos": [
      { "DllName": "shell32.dll", "FindExact": [ "SHCreateItemFromIDList" ] }
    ]
  },
  "OutputFile": "./CppTypes.cs"
}
```

関数や COM インターフェースが使っている構造体は、自動でたどって出力します。ただし、使っている列挙型も `ConstantsAllow` で絞り込まれるので、必要なものは `SearchList` に加えてください（上の例の `SIGDN` と `SICHINTF`）。

| 項目 | 内容 |
|---|---|
| `Includes` | 読み込むヘッダー。`<...>` か、`"..."` でパスを指定する |
| `OutputFile` | 出力するファイル |
| `Namespace` | 出力する名前空間 |
| `AccessModifier` | 出力する型のアクセス修飾子（初期値は `public`。`BOOL` や `ComPtr<T>` などの共通の型は、常に `public`） |
| `ComInterfaces` | 出力する COM インターフェース |
| `DllImport.DllInfos` | DLL ごとの出力する関数。`FindExact` は名前の一致、`FindPrefix` は前方一致 |
| `DllImport.UseLibraryImport` | `true` で `LibraryImport`、`false` で `DllImport` を使う（初期値は `true`） |
| `DllImport.UnicodeOnly` | 名前が `A` で終わる関数（ANSI 版）を出力しない（初期値は `true`） |
| `CallConv` | 関数の呼び出し規約（初期値は `StdCall`） |
| `Structs` | 引数が `void*` などのため、関数からたどれない構造体 |
| `ConstantsAllow` / `ConstantsDeny` | 出力する、または除く定数、列挙型、GUID、プロパティキー |
| `ClassesAllow` / `ClassesDeny` | 出力する、または除く構造体と COM インターフェース |
| `Replace.ExactList` | 型名の置き換え。`After` を `void` にすると、その型を出力せず `void*` にし、その先の型もたどらない |
| `MakeValueType` | ハンドルなどを、専用の値型として出力する。`IntPtrValues` は `IntPtr`、`Uint32Values` は `uint` の値を持つ |
| `GenerateComUtilityType` | `BOOL`、`HRESULT`、`ComPtr<T>` などの共通の型を出力する（初期値は `true`） |
| `DeepSearchTypeDepth` | 使っている型をたどる深さの上限（初期値は 100）。超えた場合は警告を表示する |

`RuleType` には `exact`（一致）、`contains`（部分一致）、`startsWith`（前方一致）、`regex`（正規表現）を指定できます。`Allow` の `SearchList` が空の場合は、すべて出力します。

マクロの定数は、clang に計算させた値を出力します。`WM_USER + 68` のような式、ビット演算、`CTL_CODE(...)` のような関数形式のマクロ、`MAKEINTRESOURCE(...)` のように数値をポインターに変えたものにも対応します。

短い見本は `Cpp2CS.config.json`、ほかの実例は `Cpp2CS_*.config.json` にあります。

## 制限

- 数値の定数にならないマクロ（構造体の初期値や、関数の呼び出しなど）は出力しません。数値が書かれているのに計算できなかったものは、警告を表示します
- 文字列のマクロは、`"..."` だけのものを出力します。`L"..."` や `TEXT("...")` は出力しません
- 出力する C# は、`AllowUnsafeBlocks` を有効にしたプロジェクトで使います

## テスト

```powershell
dotnet test Cpp2CS.slnx
```

テスト用のヘッダー `tests/Cpp2CS.Tests/Sample/Sample.h` を読み込み、出力が `CppTypes.cs` と同じことを確かめます。出力の形を変えた場合は、次の手順で `CppTypes.cs` を作り直し、意図した差分だけであることを確認します。

```powershell
cd tests/Cpp2CS.Tests/Sample
dotnet run -c Release --project ../../../Cpp2CS.csproj -- Sample.config.json
```

## ライセンス

[LICENSE](LICENSE)（Unlicense）です。使っているライブラリのライセンスは `third-party-licenses` にあります。
