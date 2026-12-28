using Cpp2CS;
using CppAst;
using CppAstWrapper;
using System.Text.Json;

unsafe class Program
{
    /// <param name="args">設定ファイルのパス。省略した場合は、カレントフォルダの Cpp2CS.config.json</param>
    /// <returns>成功した場合は 0、失敗した場合は 1</returns>
    static int Main(string[] args)
    {
        try
        {
            var config = Cpp2CSConfig.Load(args.Length > 0 ? args[0] : Cpp2CSConfig.FileName);

            var options = CSGenerator.OptionsForWinDesktop();
            var cppText = string.Join(
                Environment.NewLine,
                config.Includes.Select(h => $"#include {ToSystemInclude(h, options)}"));

            Console.WriteLine($"C++ソース構造解析開始");
            var generator = new CSGenerator(cppText, options);

            // 診断メッセージの出力
            foreach (var message in generator.Messages)
            {
                Console.WriteLine(message);
            }

            Console.WriteLine($"C++ソース構造解析終了");

            Console.WriteLine($"C#ソース生成開始");
            var source = generator.GenerateSource();

            foreach (var warning in generator.Warnings)
            {
                Console.Error.WriteLine($"警告: {warning}");
            }

            var outPath = Path.GetFullPath(config.OutputFile);
            var outDir = Path.GetDirectoryName(outPath);
            if( !Directory.Exists(outDir) )
            {
                Console.WriteLine($"ディレクトリ作成 {outDir}");
                Directory.CreateDirectory(outDir!);
            }

            File.WriteAllText(config.OutputFile, source.ToString());

            Console.WriteLine($"C#ソース生成完了 {outPath}");
            return 0;
        }
        catch (ParseException ex)
        {
            Console.Error.WriteLine(ex.Message);
            foreach (var error in ex.Errors)
            {
                Console.Error.WriteLine(error);
            }
            return 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
            return 1;
        }
    }

    /// <summary>
    /// "" で指定されたヘッダーを、システムのヘッダーとして読み込む形に変える。
    /// </summary>
    /// <remarks>
    /// CppAst は、システムのヘッダーで定義された typedef をほかのヘッダーで使うと、元の型に置き換えてしまう。
    /// そのままでは、BOOL や HRESULT が int になり、HWND も元のポインタになる。
    /// </remarks>
    private static string ToSystemInclude(string include, CppParserOptions options)
    {
        var path = include.Trim();
        if (path.Length < 2 || path[0] != '"' || path[^1] != '"')
            return include;

        path = Path.GetFullPath(path[1..^1]);
        if (!File.Exists(path))
            return include;

        // Windows SDK に同じ名前のヘッダーがある場合に備えて、先に探させる
        var folder = Path.GetDirectoryName(path)!;
        if (!options.SystemIncludeFolders.Contains(folder))
            options.SystemIncludeFolders.Insert(0, folder);
        return $"<{Path.GetFileName(path)}>";
    }
}
