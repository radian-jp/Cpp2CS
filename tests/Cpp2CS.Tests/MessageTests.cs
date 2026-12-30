namespace Cpp2CS.Tests;

/// <summary>
/// 出力できないものがあるときの、警告とエラーを確かめる。
/// </summary>
/// <remarks>文字コードは環境によって変わるため、メッセージの日本語の部分は比べない。</remarks>
[TestClass]
public class MessageTests
{
    [TestMethod]
    public void 見つからない名前を警告して出力を続ける()
    {
        using var runner = new Cpp2CSRunner();

        var (exitCode, error) = runner.Run(
            "#define TEST_VALUE 1",
            """
            "ComInterfaces": [ "INotFound" ], "Structs": [ "NOT_FOUND" ],
            "DllImport": { "DllInfos": [ { "DllName": "test.dll", "FindExact": [ "NotFound" ] } ] }
            """);

        Assert.AreEqual(0, exitCode, error);
        Assert.Contains("INotFound", error);
        Assert.Contains("NOT_FOUND", error);
        Assert.Contains("test.dll", error);
        Assert.Contains("TEST_VALUE = 1;", runner.ReadOutput());
    }

    [TestMethod]
    public void 計算できない数値は警告して出力しない()
    {
        using var runner = new Cpp2CSRunner();

        var (exitCode, error) = runner.Run(
            """
            int GetValue(int);
            #define TEST_CALL (GetValue(5))
            #define TEST_VALUE (1 + 2)
            """,
            """ "ConstantsAllow": { "RuleType": "startsWith", "SearchList": [ "TEST_" ] } """);

        Assert.AreEqual(0, exitCode, error);
        Assert.Contains("TEST_CALL", error);
        var output = runner.ReadOutput();
        Assert.DoesNotContain("TEST_CALL", output);
        Assert.Contains("TEST_VALUE = 3;", output);
    }

    [TestMethod]
    public void ヘッダーを解析できない場合は1を返して出力しない()
    {
        using var runner = new Cpp2CSRunner();

        var (exitCode, error) = runner.Run("struct {", """ "Namespace": "Test" """);

        Assert.AreEqual(1, exitCode);
        Assert.Contains("Test.h", error);
        Assert.IsFalse(File.Exists(Path.Combine(runner.Folder, "CppTypes.cs")));
    }
}
