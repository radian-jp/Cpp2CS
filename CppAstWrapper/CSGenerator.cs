using Cpp2CS;
using Cpp2CS.CppAstWrapper;
using CppAst;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace CppAstWrapper;

public class CSGenerator
{
    public record ValueTypeInfo(string Name, string TypeName);
    public record MacroInfo(string Name, object Value, Type Type);

    public string[] Messages;

    private static Cpp2CSConfig _configApp = Cpp2CSConfig.Load();

    private List<CppFunction> _functions;
    private List<CppClass> _classes;
    private List<CppField> _fields;
    private List<CppEnum> _enums;
    private List<CppMacro> _macros;

    private Dictionary<string, CppElement> _dicAllElements = new();
    private Dictionary<string, CppTypedef> _typeDefs;
    private Dictionary<string, (string Name, CppEnum Element)> _mapEnumNames;
    private List<CppEnum> _constantsEnums;

    private readonly string _cppText;
    private readonly CppParserOptions _options;

    private readonly SortedSet<string> _warnings = new(StringComparer.Ordinal);

    /// <summary>
    /// GenerateSource で見つかった、出力から抜けたものなどの警告
    /// </summary>
    public IReadOnlyCollection<string> Warnings => _warnings;

    private readonly MatchFilter _classesDeny = new(_configApp.ClassesDeny);
    private readonly MatchFilter _classesAllow = new(_configApp.ClassesAllow);
    private readonly MatchFilter _constantsDeny = new(_configApp.ConstantsDeny);
    private readonly MatchFilter _constantsAllow = new(_configApp.ConstantsAllow);

    private static HashSet<string> _blittableTypes = new()
    {
        "byte",
        "sbyte",
        "short",
        "ushort",
        "int",
        "uint",
        "long",
        "ulong",
        "char",
        "float",
        "double",
        "bool",
    };

    /// <summary>C#の予約語。識別子に使う場合は "@" を付ける</summary>
    private static HashSet<string> _reservedWords = new()
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch",
        "char", "checked", "class", "const", "continue", "decimal", "default", "delegate",
        "do", "double", "else", "enum", "event", "explicit", "extern", "false",
        "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit",
        "in", "int", "interface", "internal", "is", "lock", "long", "namespace",
        "new", "null", "object", "operator", "out", "override", "params", "private",
        "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw",
        "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort",
        "using", "virtual", "void", "volatile", "while",
    };

    private static Dictionary<string, string> _dicConvertTypes = new Dictionary<string, string>
    {
        { "char", "sbyte" },
        { "wchar_t", "char" },
        { "long", "int" },
        { "long long", "long" },
        { "unsigned char", "byte" },
        { "unsigned short", "ushort" },
        { "unsigned int", "uint" },
        { "unsigned long", "uint" },
        { "unsigned long long", "ulong" },
        { "BOOL", "BOOL" },
        { "GUID", "Guid" },
        { "_GUID", "Guid" },
        { "HINSTANCE", "IntPtr" },
        { "HRESULT", "HRESULT" },
        { "LARGE_INTEGER", "long" },
        { "_LARGE_INTEGER", "long" },
        { "ULARGE_INTEGER", "ulong" },
        { "_ULARGE_INTEGER", "ulong" },
        { "size_t", "nuint" },
        { "SIZE_T", "nuint" },
    };

    private static readonly Dictionary<string, Type> _dicCSType = new()
    {
        ["bool"] = typeof(bool),
        ["byte"] = typeof(byte),
        ["sbyte"] = typeof(sbyte),
        ["short"] = typeof(short),
        ["ushort"] = typeof(ushort),
        ["int"] = typeof(int),
        ["uint"] = typeof(uint),
        ["long"] = typeof(long),
        ["ulong"] = typeof(ulong),
        ["float"] = typeof(float),
        ["double"] = typeof(double),
        ["decimal"] = typeof(decimal),
        ["char"] = typeof(char),
        ["string"] = typeof(string),
        ["object"] = typeof(object),
        ["IntPtr"] = typeof(IntPtr),
        ["UIntPtr"] = typeof(UIntPtr),
    };

    private static IEnumerable<ICppGlobalDeclarationContainer> GetAllContainers(CppCompilation compilation)
    {
        yield return compilation;
        yield return compilation.System;
        foreach (var ns in GetAllNameSpaces(compilation.System.Namespaces.Concat(compilation.Namespaces)))
            yield return ns;
    }

    private static IEnumerable<CppNamespace> GetAllNameSpaces(IEnumerable<CppNamespace> namespaces)
    {
        foreach (var ns in namespaces)
        {
            yield return ns;
            foreach (var nsChild in GetAllNameSpaces(ns.Namespaces))
                yield return nsChild;
        }
    }

    private List<CppFunction> GetFunctions(IEnumerable<ICppAttributeContainer> containers)
    {
        var result = new List<CppFunction>();
        foreach (var container in containers)
        {
            if (container is CppNamespace ns)
                result.AddRange(ns.Functions);
            if (container is CppGlobalDeclarationContainer cont)
                result.AddRange(cont.Functions);
        }

        foreach (var item in result)
            _dicAllElements.TryAdd(item.Name, item);

        return result;
    }

    private List<CppField> GetFields(IEnumerable<ICppAttributeContainer> containers)
    {
        var result = new List<CppField>();
        foreach (var container in containers)
        {
            if (container is CppNamespace ns)
                result.AddRange(ns.Fields);
            if (container is CppGlobalDeclarationContainer cont)
                result.AddRange(cont.Fields);
        }

        foreach (var item in result)
            _dicAllElements.TryAdd(item.Name, item);

        return result;
    }

    private static List<CppMacro> GetMacros(IEnumerable<ICppAttributeContainer> containers)
    {
        var result = new List<CppMacro>();
        foreach (var container in containers)
        {
            if (container is CppGlobalDeclarationContainer cont)
                result.AddRange(cont.Macros);
        }
        return result;
    }

    private List<CppEnum> GetEnums(IEnumerable<ICppAttributeContainer> containers)
    {
        var result = new List<CppEnum>();
        foreach (var container in containers)
        {
            if (container is CppNamespace ns)
                result.AddRange(ns.Enums);
            if (container is CppGlobalDeclarationContainer cont)
                result.AddRange(cont.Enums);
        }

        foreach (var item in result)
            _dicAllElements.TryAdd(item.Name, item);

        return result;
    }

    private List<CppClass> GetClasses(IEnumerable<ICppAttributeContainer> containers)
    {
        var result = new List<CppClass>();
        foreach (var container in containers)
        {
            if (container is CppNamespace ns)
                result.AddRange(ns.Classes);
            if (container is CppGlobalDeclarationContainer cont)
                result.AddRange(cont.Classes);
        }

        foreach (var item in result)
            _dicAllElements.TryAdd(item.Name, item);

        return result;
    }

    private List<CppTypedef> GetTypedefs(IEnumerable<ICppAttributeContainer> containers)
    {
        var result = new List<CppTypedef>();
        foreach (var container in containers)
        {
            if (container is CppNamespace ns)
                result.AddRange(ns.Typedefs);
            if (container is CppGlobalDeclarationContainer cont)
                result.AddRange(cont.Typedefs);
        }

        foreach (var item in result)
            _dicAllElements.TryAdd(item.Name, item);

        return result;
    }

    internal CSGenerator(string cppText, CppParserOptions opts)
    {
        _cppText = cppText;
        _options = opts;
        var compilation = CppParser.Parse(cppText, opts);

        ThrowIfParseError(compilation);

        Messages = compilation.Diagnostics.Messages.Select(x => x.ToString()).ToArray();

        foreach (var rep in _configApp.Replace.ExactList)
        {
            if (!_dicConvertTypes.ContainsKey(rep.Before))
                _dicConvertTypes[rep.Before] = rep.After;
        }

        var containers = GetAllContainers(compilation);

        var functions = GetFunctions(containers);
        _functions =
            functions
            .Where(x => (x.Flags & (CppFunctionFlags.Inline | CppFunctionFlags.FunctionTemplate)) == 0) // テンプレートとインライン関数を除外
            .GroupBy(x => x.Name)
            .Select(x => x.Last())
            .OrderBy(x => x.Name)
            .ToList();

        var classes = GetClasses(containers);
        _classes =
            classes
            .GroupBy(x => x.Name)
            .Select(x => x.Last())
            .OrderBy(x => x.Name)
            .ToList();

        var fields = GetFields(containers);
        _fields =
            fields
            .GroupBy(x => x.Name)
            .Select(x => x.Last())
            .OrderBy(x => x.Name)
            .ToList();

        var macros = GetMacros(containers);
        _macros =
            macros
            .GroupBy(x => x.Name)
            .Select(x => x.Last())
            .OrderBy(x => x.Name)
            .ToList();

        var enums = GetEnums(containers);

        // enum名を修正する
        _constantsEnums = FixEnumNames(enums);

        _enums =
            enums
            .GroupBy(x => x.Name)
            .Select(x => x.Last())
            .OrderBy(x => x.Name)
            .ToList();

        var targetTypeKinds = new[] { CppTypeKind.StructOrClass, CppTypeKind.Enum };
        _typeDefs = GetTypedefs(containers)
            .Where(x => targetTypeKinds.Contains(x.ElementType.TypeKind))
            .GroupBy(x => x.ElementType.FullName)
            .ToDictionary(g => g.Key, g => g.Last());

        // enum名 → 出力名
        _mapEnumNames = _enums
            .SelectMany(e =>
            {
                var entries = new List<(string Key, (string Name, CppEnum Enum) Value)>();

                // まずtypedef名があれば取り出す
                var name = e.Name;
                if (_typeDefs.TryGetValue(e.FullName, out var typedef))
                {
                    name = typedef.FullName;
                }

                // 修正名を作成(enumのNameも修正する)
                // "tag" と "_" で始まる場合除去する
                var fixName = name.StartsWith("tag") ? name[3..] : name;
                fixName = new string(fixName.TrimStart('_'));
                e.Name = fixName;

                // 修正前名と修正後名のマッピング追加
                entries.Add((name, (fixName, e)));
                entries.Add((fixName, (fixName, e)));
                return entries;
            })
            .GroupBy(x => x.Key)
            .ToDictionary(
                g => g.Key,
                g => g.Last().Value);
    }

    public static CppParserOptions OptionsForWinDesktop(CppTargetCpu cpu = CppTargetCpu.X86_64, int winver = 0x0A00)
    {
        var opts = new CppParserOptions();
        opts.ConfigureForWindowsMsvc(cpu);
        opts.ParserKind = CppParserKind.Cpp;
        opts.EnableMacros();
        // opts.AutoSquashTypedef = true;

        // パーティション設定
        opts.Defines.Add("WINAPI_PARTITION_DESKTOP");
        opts.Defines.Add("WINAPI_PARTITION_APP");
        opts.Defines.Add("WINAPI_PARTITION_PC_APP");
        opts.Defines.Add("WINAPI_PARTITION_GAMES");
        //opts.Defines.Add("_WIN32_WINNT_WIN7=0x0601");
        //opts.Defines.Add("_WIN32_WINNT_WIN8=0x0602");
        //opts.Defines.Add("_WIN32_WINNT_WIN10=0x0A00");

        opts.Defines.Add($"WINVER=0x{winver:X4}");
        opts.Defines.Add($"_WIN32_WINNT=0x{winver:X4}");
        opts.Defines.Add($"NTDDI_VERSION=0x{winver:X4}0000");

        // 不要なヘッダを読み込まない
        opts.Defines.Add("WIN32_LEAN_AND_MEAN");

        // Unicode使用
        opts.Defines.Add("UNICODE");

        return opts;
    }

    public StringBuilder GenerateSource()
    {
        var dllRule = _configApp.DllImport;
        var enums = _enums;
        var classes = _classes;
        var fields = _fields;
        var macros = _macros;

        WarnMissingNames();

        // DLLインポート対象の関数
        var importFuncs = _functions.Where(
            fnc => !IsExcludedAnsiFunction(fnc, dllRule) && dllRule.DllInfos.Any(dllInfo => IsDllFunction(fnc, dllInfo)));

        // 関数の型抽出
        var dicElements = new Dictionary<string, CppElement>();
        foreach (var fnc in importFuncs)
        {
            DeepSearchType(dicElements, fnc.Name);
        }

        // COMインターフェースの型抽出
        foreach (var comif in _configApp.ComInterfaces)
        {
            DeepSearchType(dicElements, comif);
        }

        // 名前で指定された構造体の型抽出
        foreach (var structName in _configApp.Structs)
        {
            DeepSearchType(dicElements, structName);
        }

        // PROPERTYKEYの定数を出力する場合は、その型も出力する
        var propertyKeys = ComHelper.GetPropertyKeys(_constantsAllow.ExecuteAllow(_constantsDeny.ExecuteDeny(fields)));
        if (propertyKeys.Count > 0)
        {
            DeepSearchType(dicElements, "_tagpropertykey");
        }

        // DeepSearchTypeで抽出された型から構造体を抽出
        classes = classes.Where(x => dicElements.Keys.Contains(x.Name)).ToList();

        // 構造体名フィルター適用
        classes = _classesAllow.ExecuteAllow(_classesDeny.ExecuteDeny(classes)).ToList();

        // 定数フィルター適用
        enums = _constantsAllow.ExecuteAllow(_constantsDeny.ExecuteDeny(enums)).ToList();
        fields = _constantsAllow.ExecuteAllow(_constantsDeny.ExecuteDeny(fields)).ToList();
        macros = _constantsAllow.ExecuteAllow(_constantsDeny.ExecuteDeny(macros)).ToList();

        // GUID群作成
        var guidBuilder = new StringBuilder();
        GenerateGuids(guidBuilder, fields);

        // PROPERTYKEY群作成
        var propertyKeyBuilder = new StringBuilder();
        GeneratePropertyKeys(propertyKeyBuilder, propertyKeys);

        // const作成
        var constBuilder = new StringBuilder();
        GenerateConstants(constBuilder, fields, macros, _constantsEnums, _constantsAllow, _constantsDeny);

        // enum 作成
        var enumBuilder = new StringBuilder();
        foreach (var cppEnum in enums.OrderBy(x => x.Name))
        {
            GenerateEnum(enumBuilder, cppEnum);
        }

        // COMインターフェース作成
        var comifBuilder = new StringBuilder();
        foreach (var cppClass in classes.Where(x => ComHelper.IsComInterface(x)).OrderBy(x => x.Name))
        {
            GenerateComInterface(comifBuilder, cppClass, fields);
        }
        if (comifBuilder.Length > 0)
        {
            // COMインターフェースを出力した場合、IUnknownを固定出力
            comifBuilder.AppendLine(
                """
                [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]                
                public unsafe struct IUnknown : IComObj<IUnknown>
                {
                    private readonly void** _pVTable;

                    private void* ThisPtr { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => Unsafe.AsPointer(ref this); }

                    public static Guid IID => new Guid("00000000-0000-0000-C000-000000000046");

                    public HRESULT QueryInterface(Guid* riid, void** ppvObject)                    
                    	=> ((delegate* unmanaged[Stdcall]<void*, Guid*, void**, HRESULT>)_pVTable[0])(ThisPtr, riid, ppvObject);

                    public uint AddRef()
                    	=> ((delegate* unmanaged[Stdcall]<void*, uint>)_pVTable[1])(ThisPtr);

                    public uint Release()
                    	=> ((delegate* unmanaged[Stdcall]<void*, uint>)_pVTable[2])(ThisPtr);
                }
                
                """);
        }

        // DLLインポート作成
        var dllImportBuilder = new StringBuilder();
        foreach (var dllInfo in dllRule.DllInfos)
        {
            var functions = _functions
                .Where(f => IsDllFunction(f, dllInfo))
                .ToArray();

            if (functions.Length == 0)
                continue;

            GenerateDllClass(
                dllImportBuilder,
                dllRule,
                dllInfo,
                functions);
        }

        // 構造体作成
        var structBuilder = new StringBuilder();
        foreach (var cppClass in classes.Where(x => !ComHelper.IsComInterface(x)).OrderBy(x => GetDefinedStructName(x)))
        {
            GenerateStruct(structBuilder, cppClass);
        }

        // 値型作成
        var valueTypeBuilder = new StringBuilder();
        var valueTypes = new List<ValueTypeInfo>();
        valueTypes.AddRange(
            _configApp.MakeValueType.IntPtrValues
                .Select(x => new ValueTypeInfo(x, "IntPtr")));
        valueTypes.AddRange(
            _configApp.MakeValueType.Uint32Values
                .Select(x => new ValueTypeInfo(x, "uint")));
        foreach (var valueType in valueTypes.OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            GenerateValueType(
                valueTypeBuilder,
                valueType.Name,
                valueType.TypeName);
        }

        var sb = new StringBuilder(
            constBuilder.Length +
            enumBuilder.Length +
            guidBuilder.Length +
            propertyKeyBuilder.Length +
            structBuilder.Length +
            valueTypeBuilder.Length +
            dllImportBuilder.Length +
            comifBuilder.Length +
            1000);
        sb.AppendLine(
            """
            // Generated by Cpp2CS(https://github.com/radian-jp/Cpp2CS)

            using System;
            using System.Runtime.InteropServices;
            using System.Runtime.CompilerServices;
            """);
        sb.AppendLine();
        if (!string.IsNullOrEmpty(_configApp.Namespace))
        {
            sb.AppendLine($"namespace {_configApp.Namespace};");
            sb.AppendLine();
        }

        if (constBuilder.Length > 0)
        {
            sb.AppendLine("// --- Constants ---");
            sb.Append(constBuilder);
        }
        if (enumBuilder.Length > 0)
        {
            sb.AppendLine("// --- Enums ---");
            sb.Append(enumBuilder);
        }
        if (guidBuilder.Length > 0)
        {
            sb.AppendLine("// --- Guids ---");
            sb.Append(guidBuilder);
        }
        if (propertyKeyBuilder.Length > 0)
        {
            sb.AppendLine("// --- PropertyKeys ---");
            sb.Append(propertyKeyBuilder);
        }
        if (dllImportBuilder.Length > 0)
        {
            sb.AppendLine("// --- DllImport ---");
            sb.Append(dllImportBuilder);
        }
        if (comifBuilder.Length > 0)
        {
            sb.AppendLine("// --- COM Interfaces ---");
            sb.Append(comifBuilder);
        }
        // BOOLやHRESULTは、COMインターフェース以外でも使う
        if (_configApp.GenerateComUtilityType &&
            comifBuilder.Length + dllImportBuilder.Length + structBuilder.Length > 0)
        {
            ComUtilityGenerator.Generate(sb);
        }
        if (structBuilder.Length > 0)
        {
            sb.AppendLine("// --- Structs ---");
            sb.Append(structBuilder);
        }
        if (valueTypeBuilder.Length > 0)
        {
            sb.AppendLine("// --- ValueTypes(Struct) ---");
            sb.Append(valueTypeBuilder);
        }
        return sb;
    }

    /// <summary>
    /// 指定された名前の型、その関連する型の要素を検索して elements に抽出する。
    /// </summary>
    /// <remarks>
    /// 深さの上限で打ち切る型が、たどる順番で変わらないよう、浅い階層から順に調べる。
    /// </remarks>
    /// <param name="elements">見つかった型名とCppElementのペアを格納するDictionary。（プリミティブ型は格納されない）</param>
    /// <param name="searchName">検索する型名</param>
    private void DeepSearchType(Dictionary<string, CppElement> elements, string searchName)
    {
        var queue = new Queue<(string Name, int Depth)>();
        queue.Enqueue((searchName, 0));
        while (queue.TryDequeue(out var item))
        {
            foreach (var name in SearchRelatedTypes(elements, item.Name))
            {
                if (string.IsNullOrEmpty(name) || elements.ContainsKey(name))
                    continue;

                if (item.Depth < _configApp.DeepSearchTypeDepth)
                    queue.Enqueue((name, item.Depth + 1));
                else if (_dicAllElements.ContainsKey(name))
                    _warnings.Add($"DeepSearchTypeDepth（{_configApp.DeepSearchTypeDepth}）を超えたため、{item.Name} が使う {name} をたどりませんでした。");
            }
        }
    }

    /// <summary>
    /// 指定された名前の要素を elements に加え、その要素が直接使っている型の名前を返す。
    /// </summary>
    private List<string> SearchRelatedTypes(Dictionary<string, CppElement> elements, string searchName)
    {
        var names = new List<string>();

        // voidに置き換える型は出力しないので、関連する型も検索しない
        if (IsReplacedWithVoid(searchName))
            return names;

        // 変換名がある場合は、そちらでも探す
        if (_dicConvertTypes.TryGetValue(searchName, out var convName) && convName != searchName)
            names.Add(convName);

        if (!_dicAllElements.TryGetValue(searchName, out var elm))
            return names;

        switch (elm)
        {
            // クラス（構造体）
            case CppClass cls:
                if (!elements.TryAdd(searchName, elm))
                    break;

                names.AddRange(cls.BaseTypes.Select(x => x.Type.FullName));
                foreach (var func in cls.Functions)
                    AddFunctionTypes(names, func);
                foreach (var fld in cls.Fields)
                    AddFieldTypes(names, fld);
                break;

            // 関数
            case CppFunction fnc:
                if (elements.TryAdd(searchName, elm))
                    AddFunctionTypes(names, fnc);
                break;

            // 列挙体
            case CppEnum:
                elements.TryAdd(searchName, elm);
                break;

            // typedef定義
            case CppTypedef tdef:
                // 元名称がenumにある場合はenum名で追加
                if (_mapEnumNames.TryGetValue(tdef.FullName, out var enumName))
                {
                    elements.TryAdd(tdef.FullName, enumName.Element);
                    break;
                }

                // 構造体の場合は、フィールドの型もたどれるように元の構造体で探す
                var canonicalType = tdef.GetCanonicalType();
                if (canonicalType is CppClass)
                    names.Add(canonicalType.FullName);
                else
                    elements.TryAdd(canonicalType.FullName, tdef);

                // ポインタ型、更なるTypedefがあるなら検索
                if (tdef.ElementType is CppTypedef nextTdef)
                    names.Add(nextTdef.Name);
                else if (tdef.ElementType is CppPointerType ptrType)
                    names.Add(GetCppTypeName(ptrType.ElementType));
                break;
        }

        return names;
    }

    /// <summary>
    /// 関数の引数と戻り値の型の名前を names に加える。
    /// </summary>
    private void AddFunctionTypes(List<string> names, CppFunction func)
    {
        // typedefの場合は、その名前で探す
        names.AddRange(func.Parameters.Select(x => x.Type is CppTypedef tdef ? tdef.Name : GetCppTypeName(x.Type)));
        names.Add(GetCppTypeName(func.ReturnType));
    }

    /// <summary>
    /// 設定の Replace で void に置き換える型かどうか。typedef名で指定された場合も含む
    /// </summary>
    private bool IsReplacedWithVoid(string typeName)
        => IsVoid(typeName) || (_typeDefs.TryGetValue(typeName, out var tdef) && IsVoid(tdef.Name));

    private static bool IsVoid(string typeName)
        => _dicConvertTypes.TryGetValue(typeName, out var convName) && convName == "void";

    /// <summary>
    /// クラス内のフィールドの型の名前を names に加える。
    /// </summary>
    private void AddFieldTypes(List<string> names, CppField fld)
    {
        names.Add(GetCppTypeName(fld.Type));

        // 更に内部に構造体がある場合は再帰でフィールド検索
        if (fld.Type is CppClass innerCls)
        {
            foreach (var innerFld in innerCls.Fields)
                AddFieldTypes(names, innerFld);
        }
    }

    private static readonly Regex NumberLiteralRegex =
        new(@"(?:0X[0-9A-F]+|\d+)(ULL|LLU|UL|LU|LL|U|L)?",
            RegexOptions.Compiled);

    private static readonly Regex FloatLiteralRegex =
        new(@"\d+\.\d+(F|L)?",
            RegexOptions.Compiled);

    private static readonly Regex ParenthesizedRegex =
        new(@"\((.*?)\)",
            RegexOptions.Compiled);

    static string? GetNumberLiteral(string value)
    {
        value = value.Trim().ToUpperInvariant();

        static string? MatchLiteral(string text)
        {
            // 浮動小数を先に見る
            var f = FloatLiteralRegex.Match(text);
            if (f.Success && f.Value == text)
                return f.Value;

            // 整数
            var n = NumberLiteralRegex.Match(text);
            if (n.Success && n.Value == text)
                return n.Value;

            return null;
        }

        // まず全体が数値ならそのまま
        var full = MatchLiteral(value);
        if (full != null)
            return full;

        // () 内だけ見る
        foreach (Match p in ParenthesizedRegex.Matches(value))
        {
            var inner = p.Groups[1].Value.Trim();

            var m = FloatLiteralRegex.Match(inner);
            if (m.Success)
                return m.Value;

            m = NumberLiteralRegex.Match(inner);
            if (m.Success)
                return m.Value;
        }

        return null;
    }

    private static readonly HashSet<char> _charsBitOp = new HashSet<char> { '<', '>', '|', '&', '^', '~' };

    /// <summary>数値だけのマクロ。計算しなくても値が分かる</summary>
    private static readonly Regex LiteralOnlyRegex =
        new(@"^\(*\s*(?:0X[0-9A-F]+(?:ULL|LLU|UL|LU|LL|U|L)?|\d+\.\d+[FL]?|\d+(?:ULL|LLU|UL|LU|LL|U|L)?)\s*\)*$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// マクロの値を求める。数値だけではないものは、clang に計算させる。
    /// </summary>
    private List<MacroInfo> ResolveMacros(IEnumerable<CppMacro> macros)
    {
        // "_" 開始はほぼプリプロセッサ関係。引数のあるものは、値が決まらない
        var targets = macros
            .Where(x => !x.Name.StartsWith('_') && x.Parameters == null && !string.IsNullOrWhiteSpace(x.Value))
            .ToList();
        var literals = ParseValueMacro(targets).ToDictionary(x => x.Name);

        var result = new List<MacroInfo>();
        var expressions = new List<CppMacro>();
        foreach (var macro in targets)
        {
            var isLiteral = literals.TryGetValue(macro.Name, out var literal)
                && (literal.Type == typeof(string) || LiteralOnlyRegex.IsMatch(macro.Value.Trim()));
            if (isLiteral)
                result.Add(literal!);
            else
                expressions.Add(macro);
        }

        var values = MacroEvaluator.Evaluate(_cppText, _options, expressions.Select(x => x.Name));
        foreach (var macro in expressions)
        {
            literals.TryGetValue(macro.Name, out var literal);
            if (values.TryGetValue(macro.Name, out var value))
                result.Add(CreateMacroInfo(macro, value, literal));
            else if (literal != null)
                _warnings.Add($"値を計算できないため、出力しません: {macro.Name} ({macro.Value})");
        }
        return result;
    }

    /// <param name="literal">マクロの中で見つけた数値。計算した値と同じ場合は、書かれている数値の形に合う、この型を使う</param>
    private static MacroInfo CreateMacroInfo(CppMacro macro, MacroEvaluator.Result value, MacroInfo? literal)
    {
        if (value.Kind == MacroEvaluator.NumberKind.Float)
        {
            var number = BitConverter.Int64BitsToDouble(value.Bits);
            return value.Size == sizeof(float)
                ? new(macro.Name, (float)number, typeof(float))
                : new(macro.Name, number, typeof(double));
        }

        var isLong = value.Size > sizeof(int);
        long? literalBits = literal?.Value switch
        {
            int x => x,
            uint x => x,
            long x => x,
            ulong x => unchecked((long)x),
            _ => null
        };
        if (literalBits is { } bits && (isLong ? bits == value.Bits : unchecked((uint)bits == (uint)value.Bits)))
            return literal!;

        // ハンドルやリソースの番号など。-1 のような値も多いため、収まる場合は int にする
        if (value.Kind == MacroEvaluator.NumberKind.Pointer && value.Bits is >= int.MinValue and <= int.MaxValue)
            return new(macro.Name, (int)value.Bits, typeof(int));

        // ビット演算や16進数を使っているものは、フラグなどとして使うため、符号なしの16進数で出力する
        var isUnsigned = value.Kind != MacroEvaluator.NumberKind.Signed
            || macro.Value.Any(_charsBitOp.Contains)
            || macro.Value.Contains("0x", StringComparison.OrdinalIgnoreCase);
        return (isLong, isUnsigned) switch
        {
            (true, true) => new(macro.Name, unchecked((ulong)value.Bits), typeof(ulong)),
            (true, false) => new(macro.Name, value.Bits, typeof(long)),
            (false, true) => new(macro.Name, unchecked((uint)value.Bits), typeof(uint)),
            (false, false) => new(macro.Name, unchecked((int)value.Bits), typeof(int)),
        };
    }

    /// <summary>
    /// マクロに書かれている数値を取り出す。計算はしないため、式の場合は正しい値とは限らない。
    /// </summary>
    static IEnumerable<MacroInfo> ParseValueMacro(IEnumerable<CppMacro> macros)
    {
        foreach (var macro in macros)
        {
            // ビット演算の場合、書かれている数値の1つは、値にならない
            if (macro.Value.Any(_charsBitOp.Contains))
                continue;

            var value = macro.Value.Trim();
            if (string.IsNullOrEmpty(value))
                continue;

            // 文字列
            if (value.StartsWith("\"") && value.EndsWith("\""))
            {
                yield return new(macro.Name, value, typeof(string));
                continue;
            }

            value = value.ToUpperInvariant();

            // 数値部を抽出16進数を抽出
            value = GetNumberLiteral(value)?.Trim();
            if (string.IsNullOrEmpty(value))
                continue;

            bool isHex = value.StartsWith("0X");
            bool isFloat = value.Contains(".");
            if (isHex)
            {
                value = value[2..];
            }

            // サフィックス判定
            if (value.EndsWith("ULL") || value.EndsWith("LLU"))
            {
                if (isHex)
                {
                    if (ulong.TryParse(value[..^3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parseVal))
                    {
                        yield return new(macro.Name, parseVal, typeof(ulong));
                        continue;
                    }
                }
                else
                {
                    if (ulong.TryParse(value[..^3], out var parseVal))
                    {
                        yield return new(macro.Name, parseVal, typeof(ulong));
                        continue;
                    }
                }
            }
            if (value.EndsWith("LL"))
            {
                if (isHex)
                {
                    if (ulong.TryParse(value[..^2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parseVal))
                    {
                        yield return new(macro.Name, parseVal, typeof(ulong));
                        continue;
                    }
                }
                else
                {
                    if (long.TryParse(value[..^2], out var parseVal))
                    {
                        yield return new(macro.Name, parseVal, typeof(long));
                        continue;
                    }
                }
            }

            if (value.EndsWith("UL") || value.EndsWith("LU") || value.EndsWith("U"))
            {
                if (isHex)
                {
                    if (uint.TryParse(value.TrimEnd('U', 'L'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parseVal))
                    {
                        yield return new(macro.Name, parseVal, typeof(uint));
                        continue;
                    }
                }
                else
                {
                    if (uint.TryParse(value.TrimEnd('U', 'L'), out var parseVal))
                    {
                        yield return new(macro.Name, parseVal, typeof(uint));
                        continue;
                    }
                }
            }

            if (value.EndsWith("L"))
            {
                if (isFloat)
                {
                    if (double.TryParse(value[..^1], out var parseVal))
                    {
                        yield return new(macro.Name, parseVal, typeof(double));
                        continue;
                    }
                }
                else if (isHex)
                {
                    if (uint.TryParse(value[..^1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parseVal))
                    {
                        yield return new(macro.Name, parseVal, typeof(uint));
                        continue;
                    }
                }
                else
                {
                    if (int.TryParse(value[..^1], out var parseVal))
                    {
                        yield return new(macro.Name, parseVal, typeof(int));
                        continue;
                    }
                }
            }

            if (isFloat && value.EndsWith("F"))
            {
                if (float.TryParse(value[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var parseVal))
                {
                    yield return new(macro.Name, parseVal, typeof(float));
                    continue;
                }
                value = value[..^1];
            }

            // 残りは値から推定
            value = value.TrimEnd('U', 'L');
            if (isFloat)
            {
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parseVal))
                {
                    yield return new(macro.Name, parseVal, typeof(double));
                    continue;
                }
            }
            else if (isHex)
            {
                if (uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parseValU2))
                {
                    yield return new(macro.Name, parseValU2, typeof(uint));
                    continue;
                }

                if (ulong.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parseValUL2))
                {
                    yield return new(macro.Name, parseValUL2, typeof(ulong));
                    continue;
                }
            }
            else
            {
                if (int.TryParse(value, out var parseValI))
                {
                    yield return new(macro.Name, parseValI, typeof(int));
                    continue;
                }

                if (long.TryParse(value, out var parseValL))
                {
                    yield return new(macro.Name, parseValL, typeof(long));
                    continue;
                }
            }
        }
    }

    private void GenerateConstants(
        StringBuilder sb,
        List<CppField> fields,
        List<CppMacro> macros,
        List<CppEnum> constantsEnums,
        MatchFilter allowFilter,
        MatchFilter denyFilter
    )
    {
        var parsedMacros = ResolveMacros(macros);
        foreach (var enm in constantsEnums)
        {
            Type enmType;
            switch (enm.SizeOf)
            {
                case 1:
                    enmType = typeof(byte);
                    break;

                case 2:
                    enmType = typeof(ushort);
                    break;

                case 4:
                    enmType = typeof(uint);
                    break;

                case 8:
                    enmType = typeof(ulong);
                    break;

                default:
                    continue;
            }

            foreach (var enmItem in enm.Items)
            {
                // 負の値は、出力する型の大きさに合わせる
                object value = enm.SizeOf switch
                {
                    1 => unchecked((byte)enmItem.Value),
                    2 => unchecked((ushort)enmItem.Value),
                    4 => unchecked((uint)enmItem.Value),
                    _ => unchecked((ulong)enmItem.Value),
                };
                parsedMacros.Add(new MacroInfo(enmItem.Name, value, enmType));
            }
        }

        // 数値フィールドのみ抽出
        foreach (var fld in fields)
        {
            Type fldType;
            if (!decimal.TryParse(fld.InitValue?.ToString(), out var d))
                continue;

            switch (fld.Type.SizeOf)
            {
                case 1:
                    fldType = typeof(byte);
                    parsedMacros.Add(new MacroInfo(fld.Name, d < 0 ? unchecked((byte)(long)d) : (byte)d, fldType));
                    break;

                case 2:
                    fldType = typeof(ushort);
                    parsedMacros.Add(new MacroInfo(fld.Name, d < 0 ? unchecked((ushort)(long)d) : (ushort)d, fldType));
                    break;

                case 4:
                    fldType = typeof(uint);
                    parsedMacros.Add(new MacroInfo(fld.Name, d < 0 ? unchecked((uint)(long)d) : (uint)d, fldType));
                    break;

                case 8:
                    fldType = typeof(ulong);
                    parsedMacros.Add(new MacroInfo(fld.Name, d < 0 ? unchecked((ulong)(long)d) : (ulong)d, fldType));
                    break;
            }
        }

        parsedMacros = allowFilter.ExecuteAllow(denyFilter.ExecuteDeny(parsedMacros)).ToList();

        var hashFieldName = new HashSet<string>();
        sb.AppendLine(
            $$"""
            {{_configApp.AccessModifier}} class Constants
            {
            """);
        foreach (var macro in parsedMacros
            .GroupBy(x => x.Name)
            .Select(x => x.Last())
            .OrderBy(x => x.Name))
        {
            if (!hashFieldName.Add(macro.Name))
                continue;

            string value = "";
            string typeName = "";
            switch (Type.GetTypeCode(macro.Type))
            {
                case TypeCode.UInt64:
                    typeName = "ulong";
                    value = $"0x{macro.Value:X16}UL";
                    break;

                case TypeCode.Int64:
                    typeName = "long";
                    value = $"{macro.Value}L";
                    break;

                case TypeCode.UInt32:
                    typeName = "uint";
                    value = $"0x{macro.Value:X8}U";
                    break;

                case TypeCode.Int32:
                    typeName = "int";
                    value = $"{macro.Value}";
                    break;

                case TypeCode.UInt16:
                    typeName = "ushort";
                    value = $"{macro.Value}";
                    break;

                case TypeCode.Byte:
                    typeName = "byte";
                    value = $"{macro.Value}";
                    break;

                case TypeCode.Single:
                    typeName = "float";
                    value = $"{macro.Value}F";
                    break;

                case TypeCode.Double:
                    typeName = "double";
                    value = $"{macro.Value}D";
                    break;

                case TypeCode.String:
                    typeName = "string";
                    value = $"{macro.Value}";
                    break;

                default:
                    System.Diagnostics.Debug.WriteLine($"unknown macro Name:{macro.Name} Value:{macro.Value}");
                    continue;
            }

            sb.AppendLine($"    public const {typeName} {macro.Name} = {value};");

        }
        sb.AppendLine("}");
        sb.AppendLine("");
    }

    /// <summary>
    /// 列挙型の出力
    /// </summary>
    void GenerateEnum(StringBuilder sb, CppEnum enm)
    {
        // typedef 名前解決
        var dicTypeDefs = _typeDefs;
        var displayName = enm.Name;
        if (string.IsNullOrEmpty(displayName))
            return; // 無名の enum はスキップ

        var csName = GetCSTypeName(enm.IntegerType);

        var csType = ParseCSType(csName)!;
        var csSize = Marshal.SizeOf(csType);
        var outType = "";
        switch (csSize)
        {
            case 1:
                outType = "byte";
                break;
            case 2:
                outType = "ushort";
                break;
            case 4:
                outType = "uint";
                break;
            case 8:
                outType = "ulong";
                break;
        }

        sb.AppendLine($"{_configApp.AccessModifier} enum {displayName} : {outType}");
        sb.AppendLine("{");
        foreach (var item in enm.Items)
        {
            sb.AppendLine($"    {EscapeName(item.Name)} = {FormatSizeHex(item.Value, csSize)},");
        }
        sb.AppendLine("}");
        sb.AppendLine("");
    }

    void GenerateGuids(StringBuilder sb, List<CppField> fields)
    {
        var guids = ComHelper.GetGuids(fields);
        if (guids.Count > 0)
        {
            sb.AppendLine(
                $$"""
                {{_configApp.AccessModifier}} static class Guids
                {
                """);
            foreach (var entry in guids.OrderBy(x => x.Key))
            {
                sb.AppendLine($"    public static Guid {entry.Key} = new (\"{entry.Value}\");");
            }
            sb.AppendLine("}");
            sb.AppendLine();
        }
    }

    void GeneratePropertyKeys(StringBuilder sb, Dictionary<string, (string FormatId, uint Id)> propertyKeys)
    {
        if (propertyKeys.Count == 0)
            return;

        sb.AppendLine(
            $$"""
            {{_configApp.AccessModifier}} static class PropertyKeys
            {
            """);
        foreach (var entry in propertyKeys.OrderBy(x => x.Key))
        {
            sb.AppendLine($"    public static PROPERTYKEY {entry.Key} = new () {{ fmtid = new (\"{entry.Value.FormatId}\"), pid = {entry.Value.Id} }};");
        }
        sb.AppendLine("}");
        sb.AppendLine();
    }

    void GenerateComInterface(StringBuilder sb, CppClass cls, List<CppField> fields)
    {
        var name = cls.Name;

        // IUnknownは固定出力するので無視
        if (name == "IUnknown")
            return;

        // IID取得
        string? iid = ComHelper.GetIID(cls);
        if (string.IsNullOrEmpty(iid))
        {
            var iidName = $"IID_{name}";
            var iidField = fields.FirstOrDefault(f => f.Name == iidName);
            iid = iidField != null ? ComHelper.FormatGuid(Convert.ToString(iidField.InitExpression)) : null;
        }

        string iidValue;
        if (!string.IsNullOrEmpty(iid))
            iidValue = $"new Guid(\"{iid}\")";
        else
            iidValue = "throw new NotImplementedException()";

        sb.AppendLine(
            $$"""
            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            {{_configApp.AccessModifier}} unsafe struct {{name}} : IComObj<{{name}}>
            {
                private readonly void** _pVTable;

                private void* ThisPtr { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => Unsafe.AsPointer(ref this); }

                public static Guid IID => {{iidValue}};
                
                public HRESULT QueryInterface(Guid* riid, void** ppvObject)
                    => ((delegate* unmanaged[Stdcall]<void*, Guid*, void**, HRESULT>)_pVTable[0])(ThisPtr, riid, ppvObject);

                public uint AddRef()
                    => ((delegate* unmanaged[Stdcall]<void*, uint>)_pVTable[1])(ThisPtr);

                public uint Release()
                    => ((delegate* unmanaged[Stdcall]<void*, uint>)_pVTable[2])(ThisPtr);
            """);

        var methods = new List<CppFunction>();
        ComHelper.GetFunctions(cls, methods);

        // --- ラッパーメソッドの出力 ---
        int i = 3; // QueryInterface, AddRef, Releaseで0～2なので3から開始
        foreach (var method in methods)
        {
            // 引数名をチェックし、空なら argN を割り当てる

            var parameters = method.Parameters.Select((p, i) => new {
                Type = GetCSTypeName(p.Type),
                Name = GetParameterName(p, $"arg{i}")
            }).ToList();

            var paramList = string.Join(", ", parameters.Select(p => $"{p.Type} {p.Name}"));
            var argList = string.Join(", ", parameters.Select(p => p.Name));
            string callArgs = string.IsNullOrEmpty(argList) ? "ThisPtr" : $"ThisPtr, {argList}";
            string returnType = GetCSTypeName(method.ReturnType);
            string returnPrefix = returnType == "void" ? "" : "return ";
            var funcPtrArgs = new List<string> { $"void*" }; // 第一引数は常に ThisPtr
            funcPtrArgs.AddRange(method.Parameters.Select(p => GetCSTypeName(p.Type)));
            funcPtrArgs.Add(GetCSTypeName(method.ReturnType)); // 最後は戻り値の型

            // C#で構造体を返すCOMメソッドを呼び出す場合、
            // 呼出規約に MemberFunction を付与しないとクラッシュする。
            // ※関係ないメソッドに MemberFunction を付与すると逆に動作しなくなる事があるので、
            // 一律で付与すればいい訳ではない
            var callConv = method.ReturnType.GetCanonicalType().TypeKind == CppTypeKind.StructOrClass
                ? "Stdcall, MemberFunction"
                : "Stdcall";

            sb.AppendLine($$"""

                    public {{returnType}} {{method.Name}}({{paramList}})                    
                        => ((delegate* unmanaged[{{callConv}}]<{{string.Join(", ", funcPtrArgs)}}>)_pVTable[{{i}}])({{callArgs}});
                """);

            i++;
        }

        sb.AppendLine("}");
        sb.AppendLine();
    }

    private bool IsDllFunction(
        CppFunction func,
        Cpp2CSConfig.DllImportRule.DllInfo dll)
    {
        if (dll.FindExact.Contains(func.Name))
            return true;

        foreach (var prefix in dll.FindPrefix)
        {
            if (func.Name.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>
    /// UnicodeOnly のために出力しない、ANSI 版の関数かどうか
    /// </summary>
    private static bool IsExcludedAnsiFunction(CppFunction func, Cpp2CSConfig.DllImportRule rule)
        => rule.UnicodeOnly && func.Name.EndsWith("A", StringComparison.Ordinal);

    /// <summary>
    /// 設定で指定された名前のうち、ヘッダーに見つからないものを警告に加える。
    /// </summary>
    private void WarnMissingNames()
    {
        void Warn(string kind, IEnumerable<string> names, Func<string, bool> exists)
        {
            foreach (var name in names.Where(x => !exists(x)))
                _warnings.Add($"{kind} に指定された {name} が、ヘッダーに見つかりません。");
        }

        Warn("ComInterfaces", _configApp.ComInterfaces, _dicAllElements.ContainsKey);
        Warn("Structs", _configApp.Structs, _dicAllElements.ContainsKey);
        foreach (var dll in _configApp.DllImport.DllInfos)
        {
            Warn($"{dll.DllName} の FindExact", dll.FindExact, x => _functions.Any(f => f.Name == x));
            Warn($"{dll.DllName} の FindPrefix", dll.FindPrefix, x => _functions.Any(f => f.Name.StartsWith(x, StringComparison.Ordinal)));
        }
    }

    private void GenerateDllClass(
        StringBuilder sb,
        Cpp2CSConfig.DllImportRule rule,
        Cpp2CSConfig.DllImportRule.DllInfo dllInfo,
        IReadOnlyList<CppFunction> functions)
    {
        if (functions.Count == 0)
            return;

        // "kernel32.dll" → "Kernel32"
        string className = Path.GetFileNameWithoutExtension(dllInfo.DllName);
        className = char.ToUpperInvariant(className[0]) + className.Substring(1);

        sb.AppendLine($"{_configApp.AccessModifier} static partial class {className}");
        sb.AppendLine("{");

        var funcs = functions.OrderBy(f => f.Name).ToArray();
        for (int i = 0; i < funcs.Length; i++)
        {
            var func = funcs[i];

            // UnicodeOnly の場合は ANSI 版を除外
            if (IsExcludedAnsiFunction(func, rule))
                continue;

            if (i > 0)
                sb.AppendLine();

            GenerateDllImport(
                sb,
                func,
                rule,
                dllInfo);
        }

        sb.AppendLine("}");
        sb.AppendLine();
    }

    private void GenerateDllImport(
        StringBuilder sb,
        CppFunction func,
        Cpp2CSConfig.DllImportRule rule,
        Cpp2CSConfig.DllImportRule.DllInfo dll)
    {
        var name = func.Name;
        if (name == null)
            return;

        string returnType = GetCSTypeName(func.ReturnType);
        var parameters = func.Parameters
            .Select((p, i) => $"{GetCSTypeName(p.Type)} {GetParameterName(p, $"arg{i}")}")
            .ToArray();

        bool unsafeMethod =
            returnType.Contains("*") ||
            parameters.Any(x => x.Contains("*"));

        string unsafeText =
            unsafeMethod ? "unsafe " : "";

        if (rule.UseLibraryImport)
        {
            var callConv = _configApp.CallConv == CallingConvention.StdCall ? "Stdcall" : "Cdecl";
            sb.AppendLine($"    [UnmanagedCallConv(CallConvs = new[] {{ typeof(CallConv{callConv}) }})]");

            string marshalling =
                rule.UnicodeOnly
                ? ", StringMarshalling = StringMarshalling.Utf16"
                : "";

            sb.AppendLine(
                $"""
                    [LibraryImport("{dll.DllName}"{marshalling})]
                    public static {unsafeText}partial {returnType} {name}({string.Join(", ", parameters)});
                """);
        }
        else
        {
            string charset =
                rule.UnicodeOnly
                ? "Unicode"
                : "Ansi";

            sb.AppendLine(
                $"""
                    [DllImport("{dll.DllName}", CallingConvention = CallingConvention.{_configApp.CallConv}, CharSet = CharSet.{charset}, ExactSpelling = true)]
                    public static {unsafeText}extern {returnType} {name}({string.Join(", ", parameters)});
                """);
        }
    }

    private static bool IsHandle(CppClass cppClass)
    {
        return cppClass.Name.EndsWith("__")
            && cppClass.Fields.Count == 1
            && cppClass.Fields[0].Name == "unused";
    }

    private string GetDefinedStructName(CppClass cppClass)
    {
        return _typeDefs.ContainsKey(cppClass.Name) ? _typeDefs[cppClass.Name].FullName : cppClass.Name;
    }

    /// <summary>
    /// 継承元のものも含めて、構造体の項目を先頭から順に取得する
    /// </summary>
    /// <returns>項目と、その項目がある型の先頭の位置</returns>
    private static IEnumerable<(CppField Field, int BaseOffset)> GetAllFields(CppClass cppClass, int offset = 0)
    {
        var baseOffset = offset;
        foreach (var baseClass in GetBaseStructs(cppClass))
        {
            var align = Math.Max(baseClass.AlignOf, 1);
            baseOffset = (baseOffset + align - 1) / align * align;
            foreach (var field in GetAllFields(baseClass, baseOffset))
                yield return field;
            baseOffset += baseClass.SizeOf;
        }

        // 継承先の項目の位置には、継承元の大きさが含まれている
        foreach (var field in cppClass.Fields)
            yield return (field, offset);
    }

    /// <summary>
    /// 項目のある継承元を取得する
    /// </summary>
    private static IEnumerable<CppClass> GetBaseStructs(CppClass cppClass)
        => cppClass.BaseTypes
            .Select(x => x.Type is CppTypedef typedef ? typedef.GetCanonicalType() : x.Type)
            .OfType<CppClass>()
            .Where(x => GetAllFields(x).Any());

    /// <summary>
    /// 構造体の出力
    /// </summary>
    private void GenerateStruct(StringBuilder sb, CppClass cppClass)
    {
        var structName = GetDefinedStructName(cppClass);

        // 型変換対象は出力しない
        if (_dicConvertTypes.ContainsKey(structName))
            return;

        // 共用体が含まれる場合と、継承している場合は、項目の位置を指定する。
        // 継承先の項目は、継承元の末尾の余白の後に置かれるため、順に並べるだけでは位置がずれることがある
        var fields = GetAllFields(cppClass).ToArray();
        bool isExplicit = GetBaseStructs(cppClass).Any()
            || fields.Any(f => f.Field.Type is CppClass c && c.ClassKind == CppClassKind.Union);

        // 構造体本体を作成
        bool containsChar = false;
        StringBuilder sbBody = new();
        HashSet<(string name, int size)> nestedInlineArrays = new(); // この構造体専用のInlineArray定義
        sbBody.AppendLine("{");
        HashSet<string> hashField = new();
        foreach (var (field, baseOffset) in fields)
        {
            // 既にあるフィールド名を追加しない
            if (!string.IsNullOrEmpty(field.Name) && hashField.Contains(field.Name))
                continue;

            hashField.Add(field.Name);
            GenerateField(
                sbBody,
                field,
                baseOffset,
                isExplicit,
                (field.Type is CppClass cls && cls.ClassKind == CppClassKind.Union),
                ref containsChar,
                nestedInlineArrays);
        }

        // 構造体配列用の入れ子構造体の定義
        if (nestedInlineArrays.Count > 0)
        {
            foreach (var inlineDef in nestedInlineArrays.Distinct())
            {
                string def = $$"""

                        [InlineArray({{inlineDef.size}})]
                        public struct {{MakeArrayStructName(inlineDef.name, inlineDef.size)}}
                        {
                            private {{inlineDef.name}} _element0;
                        }
                    """;
                sbBody.AppendLine(def);
            }
        }
        sbBody.AppendLine("}");
        sbBody.AppendLine();

        // レイアウト、パックサイズ、文字セット設定
        string layout = isExplicit ? "LayoutKind.Explicit" : "LayoutKind.Sequential";
        var pack = cppClass.AlignOf < 4 ? $", Pack = {cppClass.AlignOf}" : "";
        string charSet = containsChar ? ", CharSet = CharSet.Unicode" : "";

        // 構造体出力
        sb.AppendLine($"[StructLayout({layout}{pack}{charSet})]");
        sb.AppendLine($"{_configApp.AccessModifier} struct {structName}");
        sb.Append(sbBody.ToString());
    }

    private static string MakeArrayStructName(string baseName, int size)
        => $"_Array_{baseName}_{size}";

    private void GenerateField(
        StringBuilder sb,
        CppField field,
        int baseOffset,
        bool isExplicit,
        bool parentIsUnion,
        ref bool containsChar,
        HashSet<(string name, int size)> nestedInlineArrays)
    {
        var fieldType = field.Type;
        int currentOffset = baseOffset + (int)field.Offset;

        // フィールドが無名構造体/共用体である場合、再帰的に展開する
        if (fieldType is CppClass nestedCls && string.IsNullOrEmpty(nestedCls.Name))
        {
            foreach (var nestedField in nestedCls.Fields)
            {
                // フィールドが共用体の場合はオフセットを加算しない
                int nextBase = currentOffset;
                if (parentIsUnion && nestedCls.ClassKind == CppClassKind.Struct)
                    nextBase = baseOffset;

                GenerateField(
                    sb,
                    nestedField,
                    nextBase,
                    isExplicit,
                    nestedCls.ClassKind == CppClassKind.Union,
                    ref containsChar, nestedInlineArrays);
            }
            return;
        }

        // --- ここから通常の出力処理 ---
        string offsetAttr = isExplicit ? $"[FieldOffset({currentOffset})] " : "";

        if (fieldType is CppArrayType arrayType)
        {
            var (baseType, totalSize) = GetFlattenedArrayInfo(arrayType);
            string elementType = GetCSTypeName(baseType);
            if (elementType.Trim('*').Equals("char", StringComparison.Ordinal))
                containsChar = true;

            var fieldName = EscapeName(field.Name);

            // fixed可能な型かチェックし、可能ならfixed配列を出力
            // fixed不可かつ長さ1なら、通常のフィールドとして出力
            // fixed不可かつ長さ2以上なら、内部に専用構造体を作成
            //bool canFixed = _blittableTypes.Contains(elementType);
            bool canFixed = false; // 現在は常にfixed不可とする
            if (canFixed)
            {
                sb.AppendLine(
                    $$"""
                        {{offsetAttr}}private unsafe fixed {{elementType}} _{{fieldName}}[{{totalSize}}];
                        public Span<{{elementType}}> {{fieldName}}
                        {
                            get
                            {
                                unsafe
                                {
                                    return new Span<{{elementType}}>(Unsafe.AsPointer(ref _{{fieldName}}[0]), {{totalSize}});
                                }
                            }
                        }
                    """
                );
            }
            else if (arrayType.Size == 1)
            {
                sb.AppendLine($"    {offsetAttr}public {elementType} {fieldName};");
            }
            else
            {
                // --- 入れ子構造体としてInlineArrayを定義 ---
                nestedInlineArrays.Add((elementType, totalSize));
                string inlineTypeName = MakeArrayStructName(elementType, totalSize);

                // フィールドの型として使用
                sb.AppendLine($"    {offsetAttr}public {inlineTypeName} {fieldName};");
            }
        }
        else
        {
            string typeName = GetCSTypeName(fieldType);
            if (typeName.Trim('*').Equals("char", StringComparison.Ordinal))
                containsChar = true;

            // 無名フィールド対策
            string fieldName = string.IsNullOrEmpty(field.Name) ? $"Anonymous_{currentOffset}" : EscapeName(field.Name);

            string strUnsafe = typeName.Contains("*") ? "unsafe " : "";

            sb.AppendLine($"    {offsetAttr}public {strUnsafe}{typeName} {fieldName};");
        }
    }

    /// <summary>
    /// 値型の出力
    /// </summary>
    private void GenerateValueType(StringBuilder sb, string valueTypeName, string baseTypeName)
    {
        var baseType = ParseCSType(baseTypeName)!;
        var typeSize = Marshal.SizeOf(baseType);
        string formatStr = $"X" + typeSize * 2;

        string template =
            $$"""
            [StructLayout(LayoutKind.Sequential)]
            public struct {{valueTypeName}} : IEquatable<{{valueTypeName}}>, IEquatable<{{baseTypeName}}>
            {
                public static readonly {{valueTypeName}} Null = default;

                private readonly {{baseTypeName}} _value;

                public {{valueTypeName}}({{baseTypeName}} value)
                    => _value = value;

                public {{baseTypeName}} Value => _value;

                public bool IsNull => _value == default;
                public bool IsNotNull => _value != default;

                public static implicit operator {{valueTypeName}}({{baseTypeName}} value)
                    => new(value);

                public static implicit operator {{baseTypeName}}({{valueTypeName}} value)
                    => value._value;

                public bool Equals({{valueTypeName}} other)
                    => _value.Equals(other._value);

                public bool Equals({{baseTypeName}} other)
                    => _value.Equals(other);

                public override bool Equals(object? obj)
                {
                    return obj switch
                    {
                        {{valueTypeName}} value => Equals(value),
                        {{baseTypeName}} value => Equals(value),
                        _ => false,
                    };
                }

                public override int GetHashCode()
                    => _value.GetHashCode();

                public static bool operator ==({{valueTypeName}} left, {{valueTypeName}} right)
                    => left.Equals(right);

                public static bool operator !=({{valueTypeName}} left, {{valueTypeName}} right)
                    => !left.Equals(right);

                public override string ToString()
                    => $"0x{_value.ToString("{{formatStr}}")}";
            }

            """;

        sb.AppendLine(template);
    }

    /// <summary>
    /// ポインタ・参照・const等を除いた純粋な型名を取得する
    /// </summary>
    /// <param name="typeName">元の型名</param>
    /// <returns>純粋型名</returns>
    private static string GetPureTypeName(string typeName)
    {
        return typeName.Replace(" const", "")
            .Replace(" &", "")
            .Replace(" *", "")
            .Replace("&", "")
            .Replace("*", "");
    }

    /// <summary>
    /// ポインタ・参照・const等を除いた純粋な型名を取得する
    /// </summary>
    /// <param name="cppType">元の型</param>
    /// <returns>純粋型名</returns>
    private static string GetPureTypeName(CppType cppType)
    {
        return cppType is CppClass cls
            ? GetPureTypeName(cls.Name)
            : GetPureTypeName(cppType.FullName);
    }

    /// <summary>
    /// CppTypeからC++型名を取得する
    /// </summary>
    /// <param name="cppType">取得対象CppType</param>
    /// <returns>型名</returns>
    private string GetCppTypeName(CppType cppType)
    {
        // 配列、ポインタ、参照の場合は、要素の型を再帰的に取得
        if (cppType is CppArrayType arrayType)
            return GetCppTypeName(arrayType.ElementType);
        else if (cppType is CppPointerType ptrType)
            return GetCppTypeName(ptrType.ElementType);
        else if (cppType is CppReferenceType refType)
            return GetCppTypeName(refType.ElementType);

        // enum型名と一致する場合はenum型名を取得
        var origTypeName = GetPureTypeName(cppType);
        if (_mapEnumNames.TryGetValue(origTypeName, out var enumName))
            return enumName.Name;

        // typedef定義の型名がある場合は取得
        var canoType = cppType.GetCanonicalType();
        string outTypeName = GetPureTypeName(canoType);
        if (_typeDefs.TryGetValue(outTypeName, out var typedef))
            outTypeName = typedef.GetCanonicalType().FullName;

        // 最後の文字が : で終わる場合は無名構造体
        if (!string.IsNullOrEmpty(outTypeName) && outTypeName.Last() == ':')
            outTypeName = "";

        return outTypeName;
    }

    /// <summary>
    /// CppTypeからC#型名を取得する
    /// </summary>
    private string GetCSTypeName(CppType cppType)
    {
        // 型変換Dictionaryを検索、あればその名前を返す
        string? convName;
        if (_dicConvertTypes.TryGetValue(cppType.FullName, out convName))
            return convName;

        // 関数ポインタ用処理
        if (cppType is CppPointerType ptr && ptr.ElementType is CppFunctionType funcType)
        {
            var retType = GetCSTypeName(funcType.ReturnType);
            var paramTypes = string.Join(", ", funcType.Parameters.Select(p => GetCSTypeName(p.Type)));
            var callConv = _configApp.CallConv == CallingConvention.StdCall ? "Stdcall" : "Cdecl";
            return $"delegate* unmanaged[{callConv}]<{paramTypes}, {retType}>";
        }

        // ポインタ・参照・配列
        if (cppType is CppPointerType ptrType)
        {
            // ハンドル型の処理 (HWND__* -> HWND)
            if (ptrType.ElementType is CppClass cl && IsHandle(cl))
                return cl.Name.Substring(0, cl.Name.Length - 2);

            return GetCSElementTypeName(ptrType.ElementType) + "*";
        }
        if (cppType is CppReferenceType refType)
            return GetCSElementTypeName(refType.ElementType) + "*";
        if (cppType is CppArrayType arrayType)
            return GetCSElementTypeName(arrayType.ElementType) + "*";

        // enum名があればそれを返す
        if (cppType is CppEnum enm)
        {
            return enm.Name;
        }
        else
        {
            if (_mapEnumNames.TryGetValue(cppType.FullName, out var enmName))
                return enmName.Name;
        }

        // ポインタのtypedef（LPBOOLなど）は、指す先のtypedef名が残っている状態で調べる
        var declaredType = UnwrapTypedef(cppType);
        if (declaredType is CppPointerType)
            return GetCSTypeName(declaredType);

        // 元になる型で調べる
        cppType = cppType.GetCanonicalType();

        // 再帰的にポインタを剥がす（typedef 経由のポインタ対策）
        if (cppType is CppPointerType bPtr)
            return GetCSTypeName(bPtr);

        var typeName = GetPureTypeName(cppType);

        // typedefマッピング
        var tdefName = "";
        if (_typeDefs.TryGetValue(typeName, out var tdef))
            tdefName = tdef.FullName;

        // 再度型変換Dictionaryを検索、あればその名前を返す
        if (_dicConvertTypes.TryGetValue(typeName, out convName))
            return convName;
        if (_dicConvertTypes.TryGetValue(tdefName, out convName))
            return convName;

        // typedef名があればtypedef名優先、なければ元の名称
        return string.IsNullOrEmpty(tdefName) ? typeName : tdefName;
    }

    /// <summary>
    /// ポインタ、参照、配列の要素の型から、C#型名を取得する。
    /// BOOL* が int* にならないよう、型変換の対象になっているtypedef名を優先する。
    /// </summary>
    private string GetCSElementTypeName(CppType elementType)
    {
        for (var type = elementType; ; )
        {
            if (_dicConvertTypes.TryGetValue(type is CppTypedef tdef ? tdef.Name : type.FullName, out var convName))
                return convName;

            if (type is CppTypedef typedef)
                type = typedef.ElementType;
            else if (type is CppQualifiedType qualified)
                type = qualified.ElementType;
            else if (type is CppPointerType)
                return GetCSTypeName(type);
            else
                return GetCSTypeName(elementType.GetCanonicalType());
        }
    }

    /// <summary>
    /// typedefとconstなどを外した型を取得する。GetCanonicalTypeと違い、ポインタが指す先のtypedefは残す。
    /// </summary>
    private static CppType UnwrapTypedef(CppType type)
    {
        while (true)
        {
            if (type is CppTypedef typedef)
                type = typedef.ElementType;
            else if (type is CppQualifiedType qualified)
                type = qualified.ElementType;
            else
                return type;
        }
    }

    private static Type? ParseCSType(string csTypeName)
    {
        var t = Type.GetType(csTypeName);
        if (t == null && _dicCSType.TryGetValue(csTypeName, out t))
            return t;

        return null;
    }

    private static string FormatSizeHex(long value, int size)
    {
        switch (size)
        {
            case 1:
                return $"0x{(byte)value:X2}";

            case 2:
                return $"0x{(ushort)value:X4}";

            case 4:
                return $"0x{(uint)value:X8}";

            default:
                return $"0x{(ulong)value:X16}";
        }
    }

    private void ThrowIfParseError(CppCompilation compilation)
    {
        bool isError = compilation
            .Diagnostics
            .Messages
            .Select(x => x.Type)
            .Contains(CppLogMessageType.Error);

        if (isError)
            throw new ParseException(compilation.Diagnostics);
    }

    /// <summary>
    /// enum名を修正する。
    /// </summary>
    /// <param name="enums">enumリスト</param>
    /// <returns>共通名が短すぎて変換できなかったenum値</returns>
    private static List<CppEnum> FixEnumNames(List<CppEnum> enums)
    {
        var unnamedEnums = enums.Where(x => string.IsNullOrEmpty(x.Name));
        var midlEnums = enums.Where(x => x.Name.Contains("_MIDL"));

        // 無名enum、MIDL生成enumは要素から名前をつける
        var unresolvedEnums = new List<CppEnum>();
        foreach (var enm in unnamedEnums.Union(midlEnums))
        {
            var names = enm.Items.Select(x => x.Name).ToArray();
            if (names.Length == 0)
                continue;

            // 全要素で共通している名称を取り出す
            string prefix = names[0];
            foreach (var name in names.Skip(1))
            {
                int i = 0;
                while (i < prefix.Length &&
                       i < name.Length &&
                       prefix[i] == name[i])
                {
                    i++;
                }

                prefix = prefix[..i];

                if (prefix.Length == 0)
                    break;
            }
            prefix = prefix.TrimEnd('_');

            // 共通部分が短すぎる場合は名前割り当て不可リストへ
            if (prefix.Length <= 3)
            {
                unresolvedEnums.Add(enm);
                continue;
            }

            enm.Name = prefix;
        }

        //名前を割り当て出来なかったものは定数に回すので、元のリストから除去
        foreach (var enm in unresolvedEnums)
            enums.Remove(enm);

        return unresolvedEnums;
    }


    /// <summary>
    /// パラメータ名を取得する。名前なしパラメータの場合、emptyParamName を返す。
    /// </summary>
    /// <param name="p">パラメータ</param>
    /// <param name="emptyParamName">名前なしの時に返す名前。</param>
    /// <returns>パラメータ名</returns>
    private string GetParameterName(CppParameter p, string emptyParamName)
    {
        if (string.IsNullOrWhiteSpace(p.Name))
            return emptyParamName;

        return EscapeName(p.Name);
    }

    /// <summary>
    /// C#の予約語と同じ名前に "@" を付ける。
    /// </summary>
    private static string EscapeName(string name)
        => _reservedWords.Contains(name) ? "@" + name : name;

    /// <summary>
    /// 多次元配列のベース型と一次元換算での長さを取得する。
    /// </summary>
    /// <param name="arrayType">CppArrayTypeオブジェクト</param>
    /// <returns>タプル(配列のベース型, 全体の長さ)</returns>
    private static (CppType ElementType, int Length) GetFlattenedArrayInfo(CppArrayType arrayType)
    {
        long length = 1;
        CppType elementType = arrayType;

        while (elementType is CppArrayType array)
        {
            length = checked(length * array.Size);
            elementType = array.ElementType;
        }

        return (elementType, checked((int)length));
    }
}

public class ParseException : Exception
{
    public CppDiagnosticBag Diagnostics { get; }
    public string[] Errors { get; }
    public string[] Warnings { get; }

    internal ParseException(CppDiagnosticBag diagnostics, string message = "C++ソースの解析に失敗しました。") : base(message)
    {
        Diagnostics = diagnostics;
        Errors = diagnostics.Messages
            .Where(x => x.Type == CppLogMessageType.Error)
            .Select(x => x.ToString())
            .ToArray();

        Warnings = diagnostics.Messages
            .Where(x => x.Type == CppLogMessageType.Warning)
            .Select(x => x.ToString())
            .ToArray();
    }
}
