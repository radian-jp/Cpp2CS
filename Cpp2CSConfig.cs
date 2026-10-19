using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cpp2CS;

public sealed class Cpp2CSConfig
{
    public const string FileName = "Cpp2CS.config.json";

    private static Cpp2CSConfig? _instance;

    public static Cpp2CSConfig Load()
    {
        if (_instance != null)
            return _instance;

        var json = File.ReadAllText(FileName);
        var config = JsonSerializer.Deserialize<Cpp2CSConfig>(
            json,
            new JsonSerializerOptions
            {
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
            })
            ?? throw new InvalidOperationException($"{FileName} の読み込みに失敗しました。");

        Console.WriteLine($"{FileName} を読み込みました。");
        Console.WriteLine(json);

        _instance = config;
        return config;
    }

    public sealed class MatchRule
    {
        public enum MatchRuleType
        {
            None = 0,
            Exact,
            Constains,
            StartsWith,
            Regex
        }

        public MatchRuleType RuleType { get; set; } = MatchRuleType.None;

        public List<string> SearchList { get; set; } = [];
    }

    public sealed class ReplaceRule
    {
        public class ReplaceInfo
        {
            public string Before { get; set; } = "";
            public string After { get; set; } = "";
        }

        public List<ReplaceInfo> ExactList { get; set; } = [];
    }

    public sealed class DllImportRule
    {
        public class DllInfo
        {
            public string DllName { get; set; } = "";
            public List<string> FindPrefix { get; set; } = [];
            public List<string> FindExact { get; set; } = [];
        }

        public bool UseLibraryImport { get; set; } = true;
        public bool UnicodeOnly { get; set; } = true;
        public List<DllInfo> DllInfos { get; set; } = [];
    }

    public sealed class MakeValueTypeRule
    {
        public List<string> IntPtrValues { get; set; } = new();
        public List<string> Uint32Values { get; set; } = new();
    }

    public string AccessModifier { get; set; } = "public";
    public string Namespace { get; set; } = "";
    public CallingConvention CallConv { get; set; } = CallingConvention.StdCall;
    public bool GenerateComUtilityType { get; set; } = true;
    public int DeepSearchTypeDepth { get; set; } = 100;

    public List<string> Includes { get; set; } = new();
    public List<string> ComInterfaces { get; set; } = new();
    public string OutputFile { get; set; } = "";

    public MatchRule ConstantsDeny { get; set; } = new();
    public MatchRule ConstantsAllow { get; set; } = new();
    public MatchRule ClassesDeny { get; set; } = new();
    public MatchRule ClassesAllow { get; set; } = new();

    public ReplaceRule Replace { get; set; } = new();
    public DllImportRule DllImport { get; set; } = new();
    public MakeValueTypeRule MakeValueType { get; set; } = new();
}
