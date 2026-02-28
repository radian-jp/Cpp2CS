using HexaGen.CppAst.Collections;
using HexaGen.CppAst.Diagnostics;
using HexaGen.CppAst.Model;
using HexaGen.CppAst.Model.Declarations;
using HexaGen.CppAst.Model.Metadata;
using HexaGen.CppAst.Model.Types;
using HexaGen.CppAst.Parsing;
using System.Text;

namespace CppAstWrapper;

public class CSGenerator : IDisposable
{
    public string[] Messages
        => _compilation.Diagnostics.Messages.Select(x => x.ToString()).ToArray();

    private CppCompilation _compilation;
    private CppFunction[] _functions;
    private CppClass[] _classes;
    private CppField[] _fields;
    private CppEnum[] _enums;

    private Dictionary<string, CppTypedef> _typeDefs;
    private bool _disposedValue;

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
        { "HWND", "IntPtr" },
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

        var targetTypeKinds = new[] { CppTypeKind.StructOrClass, CppTypeKind.Enum };            
        _typeDefs = sys.Typedefs.Union(compilation.Typedefs)
            .Where(x => targetTypeKinds.Contains(x.ElementType.TypeKind))
            .GroupBy(x => x.ElementType.FullName)
            .ToDictionary(g => g.Key, g => g.Last());
    }

    public static CppParserOptions OptionsForWinDesktop(CppTargetCpu cpu = CppTargetCpu.X86_64, int winver = 0x0A00)
    {
        var opts = new CppParserOptions();
        opts.ConfigureForWindowsMsvc(cpu);
        opts.ParserKind = CppParserKind.Cpp;
        // opt.AutoSquashTypedef = true;

        // パーティション設定
        opts.Defines.Add("WINAPI_PARTITION_DESKTOP");
        //opt.Defines.Add("WINAPI_PARTITION_APP");
        opts.Defines.Add("WINAPI_PARTITION_PC_APP");
        //opt.Defines.Add("WINAPI_PARTITION_GAMES");

        opts.Defines.Add($"WINVER=0x{winver:X4}");
        opts.Defines.Add($"_WIN32_WINNT=0x{winver:X4}");
        opts.Defines.Add($"NTDDI_VERSION=0x{winver:X4}0000");

        // 不要なヘッダを読み込まない
        opts.Defines.Add("WIN32_LEAN_AND_MEAN");

        // Unicode使用
        opts.Defines.Add("UNICODE");

        return opts;
    }

    public StringBuilder GenerateSource(IReadOnlyList<string> searchNames)
    {
        var enums = _enums;
        var functions = _functions;
        var classes = _classes;
        var fields = _fields;

        if ( searchNames.Count > 0)
        {
            // 検索対象の型名を抽出
            var dicElements = new Dictionary<string, CppElement>();
            foreach (var name in searchNames)
            {
                DeepSearchType(dicElements, _compilation.System, name);
                DeepSearchType(dicElements, _compilation, name);
            }

            enums = enums.Where(x => dicElements.Keys.Contains(x.FullName)).ToArray();
            classes = classes.Where(x => dicElements.Keys.Contains(x.FullName)).ToArray();
        }

        var interfaceBuilder = new StringBuilder();
        var structBuilder = new StringBuilder();
        var constBuilder = new StringBuilder();

        // enum の処理
        foreach (var cppEnum in enums)
        {
            GenerateEnum(constBuilder, cppEnum);
        }

        // 構造体・COMインターフェース作成
        foreach (var cppClass in classes)
        {
            if (ComHelper.IsComInterface(cppClass))
            {
                GenerateComInterface(interfaceBuilder, cppClass, fields);
            }
            else if (cppClass.Fields.Count > 0)
            {
                GenerateStruct(structBuilder, cppClass);
            }
        }

        // CLSID取得
        var dicClsid = ComHelper.GetCLSID(fields);

        var sb = new StringBuilder(constBuilder.Length + interfaceBuilder.Length + structBuilder.Length + 1000);
        sb.Append("""
            using System;
            using System.Runtime.InteropServices;
            using System.Runtime.CompilerServices;
            """);

        sb.AppendLine();
        sb.AppendLine("/* --- Constants --- */");
        sb.Append(constBuilder);
        sb.AppendLine("""
            /* --- COM Interfaces --- */
            internal static class ComFactory
            {
                [DllImport("ole32.dll")]
                private static extern unsafe HRESULT CoCreateInstance(
                        in Guid rclsid,      
                        IntPtr pUnkOuter,     
                        uint dwClsContext,   
                        in Guid riid,        
                        out IntPtr ppv        
                );

                const int CLSCTX_INPROC_SERVER = 1;

                public static unsafe T* Create<T>(in Guid clsid) where T : unmanaged, IComObj<T>
                {
                    var iid = T.IID;
                    var hr = CoCreateInstance(in clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, in iid, out var pv);
                    hr.ThrowIfFailed();
                    return (T*)pv;
                }

                public static unsafe bool TryCreate<T>(in Guid clsid, out T* ptr, out HRESULT hr) where T : unmanaged, IComObj<T>
                {
                    var iid = T.IID;
                    hr = CoCreateInstance(in clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, in iid, out var pv);
                    if (hr.IsFailed)
                    {
                        ptr = null;
                        return false;
                    }

                    unsafe
                    {
                        ptr = (T*)pv;
                        return true;
                    }
                }
            }

            public unsafe interface IComObj<T> where T : unmanaged
            {
                static abstract Guid IID { get; }
                HRESULT QueryInterface(Guid* riid, void** ppvObject);
                uint AddRef();
                uint Release();
            }

            public ref struct ComDisposer<T> where T : unmanaged, IComObj<T>
            {
                private unsafe T* _ptr;

                internal unsafe ComDisposer(T* ptr)
                    => _ptr = ptr;

                public void Dispose()
                {
                    unsafe
                    {
                        if (_ptr != null)
                        {
                            _ptr->Release();
                            _ptr = null;
                        }
                    }
                }
            }

            public struct ComPtr<T> : IDisposable where T : unmanaged, IComObj<T>
            {
                private unsafe T* _ptr;

                public unsafe T* ComObj => _ptr;
            
                internal unsafe ComPtr(T* ptr)
                    => _ptr = ptr;
            
                public void Dispose()
                {
                    unsafe
                    {
                        if (_ptr != null)
                        {
                            _ptr->Release();
                            _ptr = null;
                        }
                    }
                }
            }
            
            public static class IComObjExtentions
            {
                public unsafe static ComDisposer<T> GetDisposer<T>(this ref T comPtr) where T : unmanaged, IComObj<T>
                    => new ComDisposer<T>((T*)Unsafe.AsPointer(ref comPtr));

                public unsafe static HRESULT As<TFrom, TTo>(
                    this ref TFrom source, 
                    out TTo* result)
                    where TFrom : unmanaged, IComObj<TFrom>
                    where TTo : unmanaged, IComObj<TTo>
                {
                    Guid iid = TTo.IID; 
                    void* ppv = null;

                    HRESULT hr = source.QueryInterface(&iid, &ppv);
                    if (hr.IsSucceeded)
                        result = (TTo*)ppv;
                    else
                        result = null;

                    return hr;
                }
            }

            """);
        if( dicClsid.Count > 0 )
        {
            sb.AppendLine("""
                public static class CLSID
                {
                """);
            foreach(var entry in dicClsid.OrderBy(x=>x.Key))
            {
                sb.AppendLine($"    public static Guid {entry.Key} = new (\"{entry.Value}\");");
            }
            sb.AppendLine("}");
            sb.AppendLine();
        }

        sb.Append(interfaceBuilder);
        sb.AppendLine();
        sb.AppendLine("/* --- Structs --- */");
        sb.AppendLine("""
            public struct HRESULT
            {
                public readonly int Value;
                public bool IsSucceeded => Value >= 0;
                public bool IsFailed => Value < 0;
                public void ThrowIfFailed() => Marshal.ThrowExceptionForHR(Value);
                public override readonly string ToString() => $"0x{Value:X8}";
            }
            """);

        sb.Append(structBuilder);

        return sb;
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposedValue)
        {
            if (disposing)
                _compilation?.Dispose();

            _disposedValue = true;
        }
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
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
            elements.TryAdd(enm.GetCanonicalType().FullName, enm);

        // typedef定義
        if (elm is CppTypedef tdef)
        {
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
    void GenerateEnum(StringBuilder sb, CppEnum cppEnum)
    {
        // typedef 名前解決
        var dicTypeDefs = _typeDefs;
        var displayName = dicTypeDefs.ContainsKey(cppEnum.Name) ? dicTypeDefs[cppEnum.Name].FullName : cppEnum.Name;
        if (string.IsNullOrEmpty(displayName))
            return; // 無名の enum はスキップ

        string csName = GetCSTypeName(cppEnum.IntegerType);
        string typeSuffix = (csName == "int") ? "" : $" : {csName}";

        sb.AppendLine($"public enum {displayName}{typeSuffix}");
        sb.AppendLine("{");
        foreach (var item in cppEnum.Items)
        {
            sb.AppendLine($"    {item.Name} = {item.Value},");
        }
        sb.AppendLine("}");
        sb.AppendLine("");
    }

    void GenerateComInterface(StringBuilder sb, CppClass cls, CppField[] fields)
    {
        string name = cls.Name;

        // IID取得
        string? iid = ComHelper.GetIID(cls);
        if( string.IsNullOrEmpty(iid) )
        {
            var iidName = $"IID_{name}";
            var iidField = fields.Where(f => f.Name == iidName).FirstOrDefault();
            iid = iidField !=null ? ComHelper.FormatGuid(Convert.ToString(iidField.InitExpression)) : null;
        }

        string iidValue;
        if (!string.IsNullOrEmpty(iid))
            iidValue = $"new Guid(\"{iid}\")";
        else
            iidValue = "throw new NotImplementedException()";

        sb.AppendLine($$"""
            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]                
            public unsafe struct {{name}} : IComObj<{{name}}>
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
    }

    private static bool IsHandle(CppClass cppClass)
    {
        return cppClass.Name.EndsWith("__")
            && cppClass.Fields.Count == 1
            && cppClass.Fields[0].Name == "unused";
    }

    /// <summary>
    /// 構造体の出力
    /// </summary>
    private void GenerateStruct(StringBuilder sb, CppClass cppClass)
    {
        var dicTypeDefs = _typeDefs;
        var structName = dicTypeDefs.ContainsKey(cppClass.Name) ? dicTypeDefs[cppClass.Name].FullName : cppClass.Name;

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
            GenerateField(sbBody, field, 0, hasUnion, ref containsChar, nestedInlineArrays);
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
        sb.AppendLine($"public struct {structName}");
        sb.Append(sbBody.ToString());
    }

    private static string MakeArrayStructName(string baseName, int size)
        => $"_Array_{baseName}_{size}";

    private void GenerateField(StringBuilder sb, CppField field, int baseOffset, bool hasUnion, ref bool containsChar, HashSet<(string name, int size)> nestedInlineArrays)
    {
        var fieldType = field.Type;
        int currentOffset = baseOffset + (int)field.Offset;

        // フィールドが無名構造体/共用である場合、再帰的に展開する
        if (fieldType is CppClass nestedCls && string.IsNullOrEmpty(nestedCls.Name))
        {
            foreach (var nestedField in nestedCls.Fields)
            {
                GenerateField(sb, nestedField, currentOffset, hasUnion, ref containsChar, nestedInlineArrays);
            }
            return;
        }

        // --- ここから通常の出力処理 ---
        string offsetAttr = hasUnion ? $"[FieldOffset({currentOffset})] " : "";

        if (fieldType is CppArrayType arrayType)
        {
            string elementType = GetCSTypeName(arrayType.ElementType);
            if (elementType == "char")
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
            if (typeName == "char") 
                containsChar = true;

            // 無名フィールド対策
            string fieldName = string.IsNullOrEmpty(field.Name) ? $"Anonymous_{currentOffset}" : field.Name;
            string strUnsafe = typeName.Contains("*") ? "unsafe " : "";

            sb.AppendLine($"    {offsetAttr}public {strUnsafe}{typeName} {fieldName};");
        }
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

        cppType = cppType.GetCanonicalType();
        var typeName = cppType.FullName
            .Replace(" const", "")
            .Replace(" &", "")
            .Replace(" *", "")
            .Replace("&", "")
            .Replace("*", "");

        // typedef定義の型名がある場合は取得
        if (_typeDefs.TryGetValue(typeName, out var typedef))
            typeName = typedef.GetCanonicalType().FullName;

        // 最後の文字が : で終わる場合は無名構造体
        if (typeName.Last() == ':')
            typeName = "";

        return typeName;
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

        // 元になる型で調べる
        cppType = cppType.GetCanonicalType();

        // 再帰的にポインタを剥がす（typedef 経由のポインタ対策）
        if (cppType is CppPointerType bPtr)
            return GetCSTypeName(bPtr);

        var typeName = cppType.FullName
            .Replace("const", "")
            .TrimEnd(['*', '&', ' ']);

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
