using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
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

    public sealed class NameConverterRule
    {
        public class ReplaceInfo
        {
            public string Before { get; set; } = "";
            public string After { get; set; } = "";
        }

        public List<string> ExcludeExact { get; set; } = [];
        public List<string> ExcludeContains { get; set; } = [];
        public List<string> ExcludeRegex { get; set; } = [];

        public List<ReplaceInfo> ReplaceExact { get; set; } = [];
        public List<ReplaceInfo> ReplaceContains { get; set; } = [];
        public List<ReplaceInfo> ReplaceRegex { get; set; } = [];
    }

    public sealed class GuidDetectRule
    {
        public List<string> Prefixes { get; set; } = [];
    }

    public sealed class DllImportRule
    {
        public class DllInfo
        {
            public string DllName { get; set; } = "";
            public CallingConvention CallConv { get; set; } = CallingConvention.StdCall;
            public List<string> FunctionPrefixes { get; set; } = [];
            public List<string> FunctionExact { get; set; } = [];
        }

        public bool UseLibraryImport { get; set; } = true;
        public bool UnicodeOnly { get; set; } = true;
        public List<DllInfo> DllInfos { get; set; } = [];
    }

    public string AccessModifier { get; set; } = "public";
    public bool GenerateComUtilityType { get; set; } = true;
    public List<string> Includes { get; set; } = new();
    public List<string> ComInterfaces { get; set; } = new();
    public string OutputFile { get; set; } = "";

    public NameConverterRule NameConverter { get; set; } = new();
    public GuidDetectRule GuidDetect { get; set; } = new();
    public DllImportRule DllImport { get; set; } = new();
}
