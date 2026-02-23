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
            return match.Success ? match.Groups[1].Value : "";
        }
        catch
        {
            return "";
        }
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

            // 10行以内にあるDECLSPEC_UUIDを検索
            var lines = File.ReadAllLines(span.Start.File);
            for (int i = (int)clsidField.Span.Start.Line; i <= (int)clsidField.Span.Start.Line + 10; i++)
            {
                if (i >= lines.Length)
                    break;

                // DECLSPEC_UUID を含む行、またはその次の行に自クラス名を含む行の
                // DECLSPEC_UUIDのGUIDを抽出
                string line = lines[i];
                if (line.Contains("DECLSPEC_UUID"))
                {
                    bool containsClassName = line.Contains(clsName) ||
                                             (i + 1 < lines.Length && lines[i + 1].Contains(clsName));
                    if (containsClassName)
                    {
                        var match = Regex.Match(line, @"([a-fA-F0-9]{8}[-][a-fA-F0-9]{4}[-][a-fA-F0-9]{4}[-][a-fA-F0-9]{4}[-][a-fA-F0-9]{12})");
                        if (match.Success)
                            return match.Value;
                    }
                }
            }
        }
        catch
        {
        }
        return "";
    }

    public static void GetFunctions(CppClass cls, List<CppFunction> funcs)
    {
        // まず基底クラス（親）を再帰的に処理する
        // これにより、IUnknown -> IfA -> IfB の順でリストが構築される
        if (cls.BaseTypes.Count > 0 && cls.BaseTypes[0].Type is CppClass baseCls)
        {
            GetFunctions(baseCls, funcs);
        }

        // 現在のクラスのメソッドを追加する
        // すでに親クラスの処理で追加済みの名前はスキップ（オーバーライド対応）
        var existingNames = new HashSet<string>(funcs.Select(f => f.Name));
        foreach (var func in cls.Functions.Where(f => !f.IsFunctionTemplate))
        {
            if (!existingNames.Contains(func.Name))
            {
                funcs.Add(func);
            }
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
                {
                    return true;
                }
            }
        }
        return false;
    }

    public static string FormatGuid(string? strGuid)
    {
        if (string.IsNullOrEmpty(strGuid))
            return "";

        // Parse可能ならそのまま整形して返す
        if (Guid.TryParse(strGuid, out Guid parsedGuid))
        {
            return parsedGuid.ToString("D");
        }

        // 2. 構造体形式の場合、正規表現で「0x付きの数値」を抽出する
        // これなら 0x1 などの短い表記があっても正しく取得できます
        var hexValues = Regex.Matches(strGuid, @"0x([0-9A-Fa-f]+)")
                             .Cast<Match>()
                             .Select(m => m.Groups[1].Value)
                             .ToList();

        if (hexValues.Count == 11)
        {
            try
            {
                // 各要素を適切な型に変換してGuidを作成
                Guid guid = new Guid(
                    (int)Convert.ToUInt32(hexValues[0], 16), 
                    (short)Convert.ToUInt16(hexValues[1], 16),
                    (short)Convert.ToUInt16(hexValues[2], 16),
                    Enumerable.Range(3, 8).Select(i => Convert.ToByte(hexValues[i], 16)).ToArray()
                );
                return guid.ToString("D");
            }
            catch 
            {
                return "";
            }
        }

        return "";
    }
}
