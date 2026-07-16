using Cpp2CS;
using CppAst;
using System.Text;
using System.Runtime.InteropServices;

namespace CppAstWrapper;

public class CSGenerator
{
    public string[] Messages
        => _compilation.Diagnostics.Messages.Select(x => x.ToString()).ToArray();

    private static Cpp2CSConfig _configApp = Cpp2CSConfig.Load();

    private CppCompilation _compilation;
    private CppFunction[] _functions;
    private CppClass[] _classes;
    private CppField[] _fields;
    private CppEnum[] _enums;

    private Dictionary<string, CppTypedef> _typeDefs;
    private Dictionary<string, (string Name, CppEnum Element)> _mapEnumNames;

    private readonly NameConverter _nameConverter = new();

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
        { "LARGE_INTEGER", "long" },
        { "_LARGE_INTEGER", "long" },
        { "ULARGE_INTEGER", "ulong" },
        { "_ULARGE_INTEGER", "ulong" },
        { "size_t", "nuint" },
        { "HRESULT", "HRESULT" },
        { "SIZE_T", "nuint" },
        { "GUID", "Guid" },
        { "HINSTANCE", "IntPtr" },
    };

    internal CSGenerator(string cppText, CppParserOptions opts)
    {
        var compilation = CppParser.Parse(cppText, opts);
        ThrowIfParseError(compilation);

        _compilation = compilation;
        var sys = compilation.System;

        _functions = sys.Functions
            .Union(compilation.Functions)
            .ToArray();

        _classes = sys.Classes
            .Union(compilation.Classes)
            .ToArray();

        _fields = sys.Fields
            .Union(compilation.Fields)
            .ToArray();

        _enums = sys.Enums
            .Union(compilation.Enums)
            .ToArray();

        var typeDefs = sys.Typedefs.Union(compilation.Typedefs);
        var targetTypeKinds = new[] { CppTypeKind.StructOrClass, CppTypeKind.Enum };
        _typeDefs = typeDefs
            .Where(x => targetTypeKinds.Contains(x.ElementType.TypeKind))
            .GroupBy(x => x.ElementType.FullName)
            .ToDictionary(g => g.Key, g => g.Last());

        // enum名 → 出力名
        _mapEnumNames = _enums
            .SelectMany(e =>
            {
                string name = e.Name.StartsWith("_")
                    ? e.Name.Substring(1)
                    : e.Name;

                // typedef優先
                if (_typeDefs.TryGetValue(e.FullName, out var typedef))
                {
                    name = typedef.FullName;
                }

                return new[]
                {
                    new { Key = e.FullName, Value = (name, e) },
                    new { Key = name, Value = (name, e) }
                };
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
        // opts.EnableMacros();
        // opts.AutoSquashTypedef = true;

        // パーティション設定
        opts.Defines.Add("WINAPI_PARTITION_DESKTOP");
        opts.Defines.Add("WINAPI_PARTITION_APP");
        opts.Defines.Add("WINAPI_PARTITION_PC_APP");
        opts.Defines.Add("WINAPI_PARTITION_GAMES");
        opts.Defines.Add("_WIN32_WINNT_WIN7=0x0601");
        opts.Defines.Add("_WIN32_WINNT_WIN8=0x0602");
        opts.Defines.Add("_WIN32_WINNT_WIN10=0x0A00");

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
        var enums = new List<(string Name, CppEnum Element)>();
        var classes = _classes;
        var fields = _fields;

        // DLLインポート対象の関数
        var importFuncExacts = _configApp.DllImport.DllInfos.SelectMany(
            (dllInfo) => dllInfo.FunctionExact.Select(f => f)
        );
        var importFuncPrefixes = _configApp.DllImport.DllInfos.SelectMany(
            (dllInfo) => dllInfo.FunctionPrefixes.Select(f => f)
        );
        var importFuncs = _functions.Where(
            fnc =>
                importFuncExacts.Any(fncExact => fnc.Name.Equals(fncExact, StringComparison.Ordinal) ||
                importFuncPrefixes.Any(fncPrefix => fnc.Name.StartsWith(fncPrefix, StringComparison.Ordinal))
            )
        );

        // 関数の型抽出
        var dicElements = new Dictionary<string, CppElement>();
        foreach (var fnc in importFuncs)
        {
            DeepSearchType(dicElements, _compilation.System, fnc.Name);
            DeepSearchType(dicElements, _compilation, fnc.Name);
        }

        // COMインターフェースの型抽出
        foreach (var comif in _configApp.ComInterfaces)
        {
            DeepSearchType(dicElements, _compilation.System, comif);
            DeepSearchType(dicElements, _compilation, comif);
        }

        // DeepSearchTypeで抽出された型からenumと構造体を抽出
        enums.AddRange(
            dicElements.Where(x => x.Value is CppEnum)
                .Select(x => (x.Key, (CppEnum)x.Value))
        );
        classes = classes.Where(x => dicElements.Keys.Contains(x.FullName)).ToArray();

        var interfaceBuilder = new StringBuilder();
        var structBuilder = new StringBuilder();
        var constBuilder = new StringBuilder();
        var dllImportBuilder = new StringBuilder();

        // enum の処理
        foreach (var cppEnum in enums.OrderBy(x => x.Name))
        {
            GenerateEnum(constBuilder, cppEnum);
        }

        // GUID群出力
        GenerateGuids(constBuilder, fields);

        // COMインターフェース作成
        foreach (var cppClass in classes.Where(x => ComHelper.IsComInterface(x)).OrderBy(x => x.Name))
        {
            GenerateComInterface(interfaceBuilder, cppClass, fields);
        }

        // DLLインポート作成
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
        foreach (var cppClass in classes.Where(x => !ComHelper.IsComInterface(x)).OrderBy(x => GetDefinedStructName(x)))
        {
            GenerateStruct(structBuilder, cppClass);
        }

        var sb = new StringBuilder(constBuilder.Length + interfaceBuilder.Length + structBuilder.Length + 1000);
        sb.Append("""
            using System;
            using System.Runtime.InteropServices;
            using System.Runtime.CompilerServices;
            """);

        sb.AppendLine();
        sb.AppendLine("// --- Constants ---");
        sb.Append(constBuilder);
        sb.AppendLine("// --- DllImport ---");
        sb.Append(dllImportBuilder);
        sb.AppendLine("// --- COM Interfaces ---");
        sb.Append(interfaceBuilder);
        sb.AppendLine("// --- Structs ---");
        sb.Append(structBuilder);
        return sb;
    }

    /// <summary>
    /// 指定された名前の型、その関連する型の要素を検索して elements に抽出する。
    /// </summary>
    /// <param name="elements">見つかった型名とCppElementのペアを格納するDictionary。（プリミティブ型は格納されない）</param>
    /// <param name="container">検索対象のCppGlobalDeclarationContainer</param>
    /// <param name="searchName">検索する型名</param>
    private void DeepSearchType(Dictionary<string, CppElement> elements, CppGlobalDeclarationContainer container, string searchName)
    {
        var elm = container.FindByFullName(searchName);

        // クラス（構造体）
        if (elm is CppClass cls)
        {
            if (elements.ContainsKey(cls.Name))
                return;

            elements[searchName] = elm;

            // 基底クラス型
            foreach (var btype in cls.BaseTypes)
            {
                var typeName = btype.Type.FullName;
                if (!elements.ContainsKey(typeName))
                    DeepSearchType(elements, container, typeName);
            }

            // メンバ関数
            foreach (var func in cls.Functions)
            {
                foreach (var para in func.Parameters)
                {
                    var typeName = GetCppTypeName(para.Type);
                    if (!elements.ContainsKey(typeName))
                        DeepSearchType(elements, container, typeName);
                }

                var retTypeName = GetCppTypeName(func.ReturnType);
                if (!elements.ContainsKey(retTypeName))
                    DeepSearchType(elements, container, retTypeName);
            }

            // フィールド
            foreach (var fld in cls.Fields)
            {
                DeepSearchTypeClassField(elements, container, fld);
            }
        }

        // 関数
        if (elm is CppFunction fnc)
        {
            if (elements.ContainsKey(fnc.Name))
                return;

            elements[searchName] = elm;

            foreach (var para in fnc.Parameters)
            {
                var typeName = GetCppTypeName(para.Type);
                if (!elements.ContainsKey(typeName))
                    DeepSearchType(elements, container, typeName);
            }

            var retTypeName = GetCppTypeName(fnc.ReturnType);
            if (!elements.ContainsKey(retTypeName))
                DeepSearchType(elements, container, retTypeName);
        }

        // 列挙体        
        if (elm is CppEnum enm)
        {
            elements.TryAdd(searchName, enm);
            return;
        }

        // typedef定義
        if (elm is CppTypedef tdef)
        {
            // 元名称がenumにある場合はenum名で追加
            if (_mapEnumNames.TryGetValue(tdef.FullName, out var enumName))
            {
                elements.Add(tdef.FullName, enumName.Element);
                return;
            }

            var typeName = tdef.GetCanonicalType().FullName;
            elements.TryAdd(typeName, tdef);
        }
    }

    /// <summary>
    /// クラス内のフィールドの型を elements に抽出する。
    /// </summary>
    /// <param name="elements">見つかった型名とCppElementのペアを格納するDictionary。（プリミティブ型は格納されない）</param>
    /// <param name="container">検索対象のCppGlobalDeclarationContainer</param>
    /// <param name="searchName">検索する型名</param>
    private void DeepSearchTypeClassField(Dictionary<string, CppElement> elements, CppGlobalDeclarationContainer container, CppField fld)
    {
        var typeName = GetCppTypeName(fld.Type);
        if (!string.IsNullOrEmpty(typeName) && !elements.ContainsKey(typeName))
            DeepSearchType(elements, container, typeName);

        // 更に内部に構造体がある場合は再帰でフィールド検索
        if (fld.Type is CppClass innerCls)
        {
            foreach (var innerFld in innerCls.Fields)
            {
                DeepSearchTypeClassField(elements, container, innerFld);
            }
        }
    }

    /// <summary>
    /// 列挙型の出力
    /// </summary>
    void GenerateEnum(StringBuilder sb, (string Name, CppEnum Element) enm)
    {
        // typedef 名前解決
        var cppEnum = enm.Element;
        var dicTypeDefs = _typeDefs;
        var displayName = enm.Name;
        if (string.IsNullOrEmpty(displayName))
            return; // 無名の enum はスキップ

        var csName = GetCSTypeName(cppEnum.IntegerType);

        // 除外対象は出力しない
        csName = _nameConverter.Convert(csName);
        if (csName == null)
            return;

        string typeSuffix = (csName == "int") ? "" : $" : {csName}";

        sb.AppendLine($"{_configApp.AccessModifier} enum {displayName}{typeSuffix}");
        sb.AppendLine("{");
        foreach (var item in cppEnum.Items)
        {
            sb.AppendLine($"    {item.Name} = {item.Value},");
        }
        sb.AppendLine("}");
        sb.AppendLine("");
    }

    void GenerateGuids(StringBuilder sb, CppField[] fields)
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

    void GenerateComInterface(StringBuilder sb, CppClass cls, CppField[] fields)
    {
        var name = cls.Name;

        // 除外対象は出力しない
        name = _nameConverter.Convert(name);
        if (name == null)
            return;

        // IID取得
        string? iid = ComHelper.GetIID(cls);
        if (string.IsNullOrEmpty(iid))
        {
            var iidName = $"IID_{name}";
            var iidField = fields.Where(f => f.Name == iidName).FirstOrDefault();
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

                private readonly void* ThisPtr
                    => Unsafe.AsPointer(ref Unsafe.AsRef(in this));

                public static Guid IID => {{iidValue}};
            """);

        var methods = new List<CppFunction>();
        ComHelper.GetFunctions(cls, methods);

        // --- ラッパーメソッドの出力 ---
        foreach (var (method, i) in methods.Select((f, i) => (f, i)))
        {
            // 引数名をチェックし、空なら argN を割り当てる
            var parameters = method.Parameters.Select((p, i) => new {
                Type = GetCSTypeName(p.Type),
                Name = string.IsNullOrWhiteSpace(p.Name) ? $"arg{i}" : p.Name
            }).ToList();

            var paramList = string.Join(", ", parameters.Select(p => $"{p.Type} {p.Name}"));
            var argList = string.Join(", ", parameters.Select(p => p.Name));
            string callArgs = string.IsNullOrEmpty(argList) ? "ThisPtr" : $"ThisPtr, {argList}";
            string returnType = GetCSTypeName(method.ReturnType);
            string returnPrefix = returnType == "void" ? "" : "return ";
            var funcPtrArgs = new List<string> { $"void*" }; // 第一引数は常に ThisPtr
            funcPtrArgs.AddRange(method.Parameters.Select(p => GetCSTypeName(p.Type)));
            funcPtrArgs.Add(GetCSTypeName(method.ReturnType)); // 最後は戻り値の型

            sb.AppendLine($$"""

                    public {{returnType}} {{method.Name}}({{paramList}})                    
                        => ((delegate* unmanaged[Stdcall]<{{string.Join(", ", funcPtrArgs)}}>)_pVTable[{{i}}])({{callArgs}});
                """);
        }

        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine();
    }

    private bool IsDllFunction(
        CppFunction func,
        Cpp2CSConfig.DllImportRule.DllInfo dll)
    {
        if (dll.FunctionExact.Contains(func.Name))
            return true;

        foreach (var prefix in dll.FunctionPrefixes)
        {
            if (func.Name.StartsWith(prefix))
                return true;
        }

        return false;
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
            if (rule.UnicodeOnly &&
                func.Name.EndsWith("A", StringComparison.Ordinal))
            {
                continue;
            }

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
        var name = _nameConverter.Convert(func.Name);
        if (name == null)
            return;

        string returnType = GetCSTypeName(func.ReturnType);
        var parameters = func.Parameters
            .Select((p, i) =>
            {
                var type = GetCSTypeName(p.Type);
                var paramName =
                    string.IsNullOrWhiteSpace(p.Name)
                    ? $"arg{i}"
                    : p.Name;

                return $"{type} {paramName}";
            })
            .ToArray();

        bool unsafeMethod =
            returnType.Contains("*") ||
            parameters.Any(x => x.Contains("*"));

        string unsafeText =
            unsafeMethod ? "unsafe " : "";

        if (rule.UseLibraryImport)
        {
            if (dll.CallConv == CallingConvention.Cdecl)
            {
                sb.AppendLine("    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]");
            }
            else if (dll.CallConv == CallingConvention.StdCall)
            {
                sb.AppendLine("    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvStdcall) })]");
            }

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
                    [DllImport("{dll.DllName}", CallingConvention = CallingConvention.{dll.CallConv}, CharSet = CharSet.{charset}, ExactSpelling = true)]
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
    /// 構造体の出力
    /// </summary>
    private void GenerateStruct(StringBuilder sb, CppClass cppClass)
    {
        var structName = GetDefinedStructName(cppClass);

        // 除外対象は出力しない
        structName = _nameConverter.Convert(structName);
        if (structName == null)
            return;

        // 型変換対象は出力しない
        if (_dicConvertTypes.ContainsKey(structName))
            return;

        // 共用体が含まれるかチェック
        bool hasUnion = cppClass.Fields.Any(f => f.Type is CppClass c && c.ClassKind == CppClassKind.Union);

        // 構造体本体を作成
        bool containsChar = false;
        StringBuilder sbBody = new();
        HashSet<(string name, int size)> nestedInlineArrays = new(); // この構造体専用のInlineArray定義
        sbBody.AppendLine("{");
        foreach (var field in cppClass.Fields)
        {
            GenerateField(
                sbBody,
                field,
                0,
                hasUnion,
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
        string layout = hasUnion ? "LayoutKind.Explicit" : "LayoutKind.Sequential";
        var pack = cppClass.AlignOf < 4 ? $", Pack = {cppClass.AlignOf}" : "";
        string charSet = containsChar ? ", CharSet = CharSet.Unicode" : "";

        //　構造体出力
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
        bool hasUnion,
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
                    hasUnion,
                    nestedCls.ClassKind == CppClassKind.Union,
                    ref containsChar, nestedInlineArrays);
            }
            return;
        }

        // --- ここから通常の出力処理 ---
        string offsetAttr = hasUnion ? $"[FieldOffset({currentOffset})] " : "";

        if (fieldType is CppArrayType arrayType)
        {
            string elementType = GetCSTypeName(arrayType.ElementType);
            if (elementType.Trim('*').Equals("char", StringComparison.Ordinal))
                containsChar = true;

            // fixed可能な型かチェックし、可能ならfixed配列を出力
            // fixed不可かつ長さ1なら、通常のフィールドとして出力
            // fixed不可かつ長さ2以上なら、内部に専用構造体を作成
            bool canFixed = _blittableTypes.Contains(elementType);
            if (canFixed)
            {
                sb.AppendLine($"    {offsetAttr}public unsafe fixed {elementType} {field.Name}[{arrayType.Size}];");
            }
            else if (arrayType.Size == 1)
            {
                sb.AppendLine($"    {offsetAttr}public {elementType} {field.Name};");
            }
            else
            {
                // --- 入れ子構造体としてInlineArrayを定義 ---
                nestedInlineArrays.Add((elementType, (int)arrayType.Size));
                string inlineTypeName = MakeArrayStructName(elementType, (int)arrayType.Size);

                // フィールドの型として使用
                sb.AppendLine($"    {offsetAttr}public {inlineTypeName} {field.Name};");
            }
        }
        else
        {
            string typeName = GetCSTypeName(fieldType);
            if (typeName.Trim('*').Equals("char", StringComparison.Ordinal))
                containsChar = true;

            // 無名フィールド対策
            string fieldName = string.IsNullOrEmpty(field.Name) ? $"Anonymous_{currentOffset}" : field.Name;
            string strUnsafe = typeName.Contains("*") ? "unsafe " : "";

            sb.AppendLine($"    {offsetAttr}public {strUnsafe}{typeName} {fieldName};");
        }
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
        var origTypeName = GetPureTypeName(cppType.FullName);
        if (_mapEnumNames.TryGetValue(origTypeName, out var enumName))
            return enumName.Name;

        // typedef定義の型名がある場合は取得
        string outTypeName = GetPureTypeName(cppType.GetCanonicalType().FullName);
        if (_typeDefs.TryGetValue(outTypeName, out var typedef))
            outTypeName = typedef.GetCanonicalType().FullName;

        // 最後の文字が : で終わる場合は無名構造体
        if (outTypeName.Last() == ':')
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
            var callConv = funcType.CallingConvention == CppCallingConvention.X86StdCall ? "Stdcall" : "Cdecl";
            return $"delegate* unmanaged[{callConv}]<{paramTypes}, {retType}>";
        }

        // ポインタ・参照・配列
        if (cppType is CppPointerType ptrType)
        {
            // ハンドル型の処理 (HWND__* -> HWND)
            if (ptrType.ElementType is CppClass cl && IsHandle(cl))
                return cl.Name.Substring(0, cl.Name.Length - 2);

            return GetCSTypeName(ptrType.ElementType.GetCanonicalType()) + "*";
        }
        if (cppType is CppReferenceType refType)
            return GetCSTypeName(refType.ElementType.GetCanonicalType()) + "*";
        if (cppType is CppArrayType arrayType)
            return GetCSTypeName(arrayType.ElementType.GetCanonicalType()) + "*";

        // enum名があればそれを返す
        if (_mapEnumNames.TryGetValue(cppType.FullName, out var enmName))
            return enmName.Name;

        // 元になる型で調べる
        cppType = cppType.GetCanonicalType();

        // 再帰的にポインタを剥がす（typedef 経由のポインタ対策）
        if (cppType is CppPointerType bPtr)
            return GetCSTypeName(bPtr);

        var typeName = GetPureTypeName(cppType.FullName);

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
}

public class ParseException : Exception
{
    public CppDiagnosticBag Diagnostics { get; }
    public string[] Errors { get; }
    public string[] Warnings { get; }

    internal ParseException(CppDiagnosticBag diagnostics, string message = "Parse CppText failed.") : base(message)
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
