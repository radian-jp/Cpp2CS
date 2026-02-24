using HexaGen.CppAst.Model.Declarations;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CppAstWrapper;

internal class ComHelper
{
    /// <summary>
    /// COMインターフェースのIIDを取得
    /// </summary>
    public static string GetIID(CppClass cls)
    {
        var uuid = cls.Attributes.Where(x => x.Name == "uuid").FirstOrDefault();
        if (uuid == null)
            return "";

        var span = uuid.Span;
        if (span.Start.File == null)
            return "";

        try
        {
            if (!File.Exists(span.Start.File))
                return "";

            string sourceText = File.ReadAllText(span.Start.File);
            string rawText = sourceText.Substring((int)span.Start.Offset, (int)span.End.Offset - (int)span.Start.Offset);
            var match = Regex.Match(rawText, "\"(.*)\"");
            if (match.Success)
                return FormatGuid(match.Groups[1].Value);
        }
        catch
        {
        }
        return "";
    }

    /// <summary>
    /// COMインターフェースのCLSIDを取得
    /// </summary>
    public static string GetCLSID(CppClass cls, CppField[] fields)
    {
        var clsName = cls.Name.Substring(1);
        var clsidName = $"CLSID_{clsName}";
        var clsidField = fields.Where(f => f.Name == clsidName).FirstOrDefault();
        if (clsidField == null)
            return "";

        string? clsid = ComHelper.FormatGuid(Convert.ToString(clsidField.InitExpression));
        if (!string.IsNullOrEmpty(clsid))
            return clsid;

        var span = clsidField.Span;
        if (span.Start.File == null)
            return "";

        try
        {
            if (!File.Exists(span.Start.File))
                return "";

            // CLSIDを見つけた行から先にある DECLSPEC_UUID を検索
            var lines = File.ReadAllLines(span.Start.File);
            for (int i = (int)clsidField.Span.Start.Line; i < lines.Length; i++)
            {
                // 10行以上は検索しない
                if (i < (int)clsidField.Span.Start.Line + 10)
                    break;

                var line = lines[i];
                if (!line.Contains("DECLSPEC_UUID"))
                    continue;

                bool containsClassName = line.Contains(clsName) ||
                         (i + 1 < lines.Length && lines[i + 1].Contains(clsName));
                if (!containsClassName)
                    return "";

                var match = Regex.Match(line, @"([a-fA-F0-9]{8}[-][a-fA-F0-9]{4}[-][a-fA-F0-9]{4}[-][a-fA-F0-9]{4}[-][a-fA-F0-9]{12})");
                if (match.Success)
                    return FormatGuid(match.Value);
            }
        }
        catch
        {
        }
        return "";
    }

    public static void GetFunctions(CppClass cls, List<CppFunction> funcs)
    {
        // 基底クラスを再帰処理
        if (cls.BaseTypes.Count > 0 && cls.BaseTypes[0].Type is CppClass baseCls)
            GetFunctions(baseCls, funcs);

        // 現在のクラスのメソッドを追加する
        // すでに親クラスの処理で追加済みの名前はスキップ（オーバーライド対応）
        var existingNames = new HashSet<string>(funcs.Select(f => f.Name));
        foreach (var func in cls.Functions.Where(f => !f.IsFunctionTemplate))
        {
            if (!existingNames.Contains(func.Name))
                funcs.Add(func);
        }
    }

    public static bool IsComInterface(CppClass cls)
    {
        // クラスが前方宣言のみ（定義がない）場合は判定不能なので除外
        if (cls.ClassKind == CppClassKind.Class && cls.Functions.Count == 0 && cls.BaseTypes.Count == 0)
            return false;

        // IUnknownを継承しているかチェック
        return InheritsFromIUnknown(cls);
    }

    private static bool InheritsFromIUnknown(CppClass cls)
    {
        // IUnknown 自体である場合
        if (cls.Name == "IUnknown")
            return true;

        foreach (var baseType in cls.BaseTypes)
        {
            if (baseType.Type is CppClass baseCls)
            {
                if (baseCls.Name == "IUnknown" || InheritsFromIUnknown(baseCls))
                    return true;
            }
        }
        return false;
    }

    public static string FormatGuid(string? strGuid)
    {
        // Parse可能ならそのまま整形して返す
        if (Guid.TryParse(strGuid, out Guid parsedGuid))
            return parsedGuid.ToString("D").ToUpper();

        return "";
    }
}
