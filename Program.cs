using Cpp2CS;
using CppAstWrapper;
using System.Text.Json;

unsafe class Program
{
    static unsafe void Main()
    {
        try
        {
            var config = Cpp2CSConfig.Load();

            var cppText = string.Join(
                Environment.NewLine,
                config.Includes.Select(h => $"#include {h}"));

            Console.WriteLine($"C++ソース構造解析開始");
            var generator = new CSGenerator(cppText, CSGenerator.OptionsForWinDesktop());

            // 診断メッセージの出力
            foreach (var message in generator.Messages)
            {
                Console.WriteLine(message);
            }

            Console.WriteLine($"C++ソース構造解析終了");

            Console.WriteLine($"C#ソース生成開始");
            var source = generator.GenerateSource(config.Interfaces);

            var outPath = Path.GetFullPath(config.OutputFile);
            var outDir = Path.GetDirectoryName(outPath);
            if( !Directory.Exists(outDir) )
            {
                Console.WriteLine($"ディレクトリ作成 {outDir}");
                Directory.CreateDirectory(outDir!);
            }

            File.WriteAllText(config.OutputFile, source.ToString());

            Console.WriteLine($"C#ソース生成完了 {outPath}");
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.ToString());
        }
    }
}
