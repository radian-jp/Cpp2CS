using System.Diagnostics;

namespace Cpp2CS.Tests;

/// <summary>
/// ビルドした Cpp2CS.exe を、一時フォルダの中で実行する。
/// </summary>
/// <remarks>
/// 設定などを静的なフィールドに持っていて、同じプロセスでは2回目以降の結果が変わるため、毎回別のプロセスで動かす。
/// </remarks>
internal sealed class Cpp2CSRunner : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("Cpp2CS.Tests_").FullName;

    /// <returns>終了コードと、標準エラーに出力された内容（警告とエラー）</returns>
    public (int ExitCode, string Error) Run(string configName)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(AppContext.BaseDirectory, "Cpp2CS.exe"),
            ArgumentList = { configName },
            WorkingDirectory = Folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        })!;

        // 片方だけを読み終わるまで待つと、もう片方がいっぱいになって止まる
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        output.Wait();
        return (process.ExitCode, error.Result);
    }

    /// <summary>
    /// ヘッダーと、それを読み込む設定ファイルを作って実行する。
    /// </summary>
    /// <param name="settings">設定ファイルに加える項目（JSON）</param>
    public (int ExitCode, string Error) Run(string header, string settings)
    {
        File.WriteAllText(Path.Combine(Folder, "Test.h"), header);
        File.WriteAllText(Path.Combine(Folder, "Test.config.json"),
            $$"""{ "Includes": [ "\"Test.h\"" ], "OutputFile": "CppTypes.cs", {{settings}} }""");
        return Run("Test.config.json");
    }

    /// <summary>出力された C#。改行は \n にそろえる</summary>
    public string ReadOutput() => ReadText(Path.Combine(Folder, "CppTypes.cs"));

    public static string ReadText(string path) => File.ReadAllText(path).ReplaceLineEndings("\n");

    public void Dispose() => Directory.Delete(Folder, recursive: true);
}
