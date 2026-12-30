using Cpp2CS;
using CppAst;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CppAstWrapper;

internal class ComHelper
{
    /// <summary>
    /// COMインターフェースのIIDを取得
    /// </summary>
    public static string GetIID(CppClass cls)
    {
        var uuid = cls.Attributes.FirstOrDefault(x => x.Name == "uuid");
        if (uuid == null)
            return "";

        var span = uuid.Span;
        if (span.Start.File == null)
            return "";

        try
        {
            if (!File.Exists(span.Start.File))
                return "";

            // 位置はバイト単位。日本語のコメントなどがあると、文字単位の位置とは一致しない
            var source = File.ReadAllBytes(span.Start.File);
            var rawText = Encoding.UTF8.GetString(source.AsSpan(span.Start.Offset..span.End.Offset));
            var match = Regex.Match(rawText, "\"(.*)\"");
            if (match.Success)
                return FormatGuid(match.Groups[1].Value);
        }
        catch
        {
        }
        return "";
    }

    private readonly static string[] _cppGuidTypes = { "_GUID", "GUID", "CLSID", "IID" };

    /// <summary>
    /// CppFieldからGUIDを抽出
    /// </summary>
    public static Dictionary<string, string> GetGuids(List<CppField> fields)
    {
        var cfg = Cpp2CSConfig.Load();
        Dictionary<string, string> dic = new();
        var fieldsGuid = fields
            .Where(x => _cppGuidTypes.Any(cppType => x.Type.FullName.StartsWith(cppType)))
            .ToArray();
        foreach (var field in fieldsGuid)
        {
            string clsName = field.Name;
            if (dic.ContainsKey(clsName))
                continue;

            string? clsid = ComHelper.FormatGuid(Convert.ToString(field.InitExpression));
            if (!string.IsNullOrEmpty(clsid))
            {
                dic[clsName] = clsid;
                fields.Remove(field);
                continue;
            }

            var span = field.Span;
            if (span.Start.File == null)
                continue;

            try
            {
                // CLSIDを見つけた行から先にある DECLSPEC_UUID を検索
                var lines = SourceCache.ReadLines(span.Start.File);
                if (lines.Length == 0)
                    continue;

                bool findClass = false;
                for (int i = (int)field.Span.Start.Line; i < lines.Length; i++)
                {
                    // 10行まで検索
                    if (i >= (int)field.Span.Start.Line + 10)
                        break;

                    var line = lines[i];
                    if ( string.IsNullOrEmpty(clsid) )
                    {
                        if(line.Contains("DECLSPEC_UUID"))
                        {
                            var match = Regex.Match(line, @"([a-fA-F0-9]{8}[-][a-fA-F0-9]{4}[-][a-fA-F0-9]{4}[-][a-fA-F0-9]{4}[-][a-fA-F0-9]{12})");
                            if (!match.Success)
                                continue;

                            clsid = FormatGuid(match.Value);
                        }
                        if (string.IsNullOrEmpty(clsid))
                            continue;
                    }

                    if (!findClass)
                    {
                        findClass = line.Contains("class") ||
                                 (i + 1 < lines.Length && lines[i + 1].Contains("class"));
                        if (!findClass)
                            continue;
                    }

                    dic[clsName] = clsid;
                    fields.Remove(field);
                }
            }
            catch
            {
            }
        }
        return dic;
    }

    private readonly static string[] _cppPropertyKeyTypes = { "_tagpropertykey", "PROPERTYKEY" };

    /// <summary>
    /// PROPERTYKEY（GUIDと番号の組）の定数かどうか
    /// </summary>
    public static bool IsPropertyKey(CppField field)
        => _cppPropertyKeyTypes.Contains(field.Type.FullName.Replace("const", "").Trim());

    /// <summary>
    /// CppFieldからPROPERTYKEYを抽出
    /// </summary>
    public static Dictionary<string, (string FormatId, uint Id)> GetPropertyKeys(IEnumerable<CppField> fields)
    {
        var dic = new Dictionary<string, (string, uint)>();
        foreach (var field in fields.Where(IsPropertyKey))
        {
            // {{0xB725F130, 0x47EF, 0x101A, {0xA5, ...}}, 12} の最後の数値が番号、残りがGUID
            var match = Regex.Match(Convert.ToString(field.InitExpression) ?? "", @"^(.*),\s*(0x[0-9A-Fa-f]+|\d+)\s*\}\s*$");
            if (!match.Success)
                continue;

            var formatId = FormatGuid(match.Groups[1].Value);
            if (!string.IsNullOrEmpty(formatId))
                dic[field.Name] = (formatId, ParseUInt(match.Groups[2].Value));
        }
        return dic;
    }

    public static void GetFunctions(CppClass cls, List<CppFunction> funcs)
    {
        // IUnknownのメソッドは固定出力するので取得しない
        if (cls.Name == "IUnknown")
            return;

        // 基底クラスを再帰処理
        if (cls.BaseTypes.Count > 0 && cls.BaseTypes[0].Type is CppClass baseCls)
            GetFunctions(baseCls, funcs);

        // 現在のクラスのメソッドを追加する
        foreach (var func in cls.Functions.Where(f => !f.IsFunctionTemplate && f.IsPureVirtual))
        {
            funcs.Add(func);
        }
    }

    public static bool IsComInterface(CppClass cls)
    {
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
        if (string.IsNullOrWhiteSpace(strGuid))
            return "";

        // Guid.TryParseできる形式はそのまま
        if (Guid.TryParse(strGuid, out var guid))
            return guid.ToString("D").ToUpperInvariant();

        // C++ GUID初期化子から変換
        if (TryParseCppGuid(strGuid, out guid))
            return guid.ToString("D").ToUpperInvariant();

        return "";
    }

    private static bool TryParseCppGuid(string value, out Guid guid)
    {
        guid = Guid.Empty;
        var nums = Regex.Matches(value, @"0x[0-9A-Fa-f]+|\d+")
                        .Select(m => ParseUInt(m.Value))
                        .ToArray();
        if (nums.Length != 11)
            return false;

        guid = new Guid(
            (int)nums[0],
            (short)nums[1],
            (short)nums[2],
            (byte)nums[3],
            (byte)nums[4],
            (byte)nums[5],
            (byte)nums[6],
            (byte)nums[7],
            (byte)nums[8],
            (byte)nums[9],
            (byte)nums[10]);

        return true;
    }

    private static uint ParseUInt(string s)
    {
        s = s.Trim();

        return s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? uint.Parse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : uint.Parse(s, CultureInfo.InvariantCulture);
    }
}
