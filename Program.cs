using CppAstWrapper;

class Program
{
    static void Main()
    {
        try
        {
            /*
            var cppText = """
                #include <windows.h>
                #include <wtypes.h>
                #include <objidl.h>
                #include <guiddef.h>
                #include <mfidl.h>
                #include <mfreadwrite.h>
                #include <initguid.h>
                #include <dinput.h>
                """;
            */
            var cppText = """
                #include <windows.h>
                #include <shobjidl_core.h>
                """;
            var generator = new CSGenerator(cppText, CSGenerator.OptionsForWinDesktop());

            // 診断メッセージの出力
            foreach (var message in generator.Messages)
            {
                Console.WriteLine(message);
            }

            // var sb = generator.GenerateSource(new[] { "IMFSourceReader", "IDirectInputW" });
            var sb = generator.GenerateSource(new[] { "IFileOpenDialog" });
            File.WriteAllText(@"c:\test\Test.cs", sb.ToString());

        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.ToString());
        }
    }
}
