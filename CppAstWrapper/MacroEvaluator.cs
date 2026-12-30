using ClangSharp.Interop;
using CppAst;
using System.Text;

namespace Cpp2CS.CppAstWrapper;

/// <summary>
/// マクロの値を clang に計算させる。
/// </summary>
/// <remarks>
/// マクロを自分で展開すると、引数の置き換えや型変換など、C++ の処理を作り直すことになる。
/// マクロを値に使った enum をヘッダーの後ろに加え、もう一度解析して、計算済みの値を受け取る。
/// CppAst は、警告やエラーが数千件になると、読み取りが終わらないため、clang を直接呼び出す。
/// </remarks>
internal static unsafe class MacroEvaluator
{
    /// <param name="Bits">値。浮動小数点数の場合は、double にしたときのビット列</param>
    /// <param name="Size">C++ での型の大きさ（バイト）</param>
    /// <param name="Kind">C++ での型の種類</param>
    public readonly record struct Result(long Bits, int Size, NumberKind Kind);

    public enum NumberKind
    {
        Unsigned,
        Signed,
        Float,

        /// <summary>数値をポインターに変えたもの（MAKEINTRESOURCE など）</summary>
        Pointer
    }

    private const string FileName = "Cpp2CS.Macros.cpp";
    private const string ValuePrefix = "Cpp2CS_Value_";
    private const string TypePrefix = "Cpp2CS_Type_";

    /// <summary>
    /// 値と、型の大きさと種類を求めるマクロ。種類は <see cref="NumberKind"/> の値を 256 倍して、大きさに加える。
    /// </summary>
    /// <remarks>
    /// 浮動小数点数は、整数に変えると値が変わるため、double のビット列で受け取る。
    /// ポインターは double に変換するとエラーになるため、Cpp2CS_Number で整数にしておく。
    /// ポインターへの変換は、C++ の定数式では使えないが、__builtin_constant_p を条件にすると、clang が計算する。
    /// </remarks>
    private const string HelperMacros = """

        template<class T, bool> struct Cpp2CS_Number { typedef long long type; };
        template<class T> struct Cpp2CS_Number<T, true> { typedef T type; };
        #define CPP2CS_BITS(x) __builtin_bit_cast(long long, (double)(Cpp2CS_Number<decltype(x), __is_floating_point(decltype(x))>::type)(x))
        #define CPP2CS_RAW(x) (__is_floating_point(decltype(x)) ? CPP2CS_BITS(x) : (long long)(x))
        #define CPP2CS_VALUE(x) __builtin_constant_p(CPP2CS_RAW(x)) ? CPP2CS_RAW(x) : CPP2CS_RAW(x)
        #define CPP2CS_TYPE(x) sizeof(x) | (__is_floating_point(decltype(x)) ? 0x200 : __is_pointer(decltype(x)) ? 0x300 : (decltype(x))-1 < (decltype(x))0 ? 0x100 : 0)

        """;

    /// <summary>やり直す回数の上限。計算できないものを除くと、ほかのエラーが見つかることがある</summary>
    private const int MaxRetryCount = 10;

    /// <summary>
    /// マクロの値を計算する。
    /// </summary>
    /// <param name="cppText">マクロを定義しているヘッダーを読み込むソース</param>
    /// <param name="options"><paramref name="cppText"/> の解析に使った設定</param>
    /// <param name="names">引数のないマクロの名前</param>
    /// <returns>数値の定数にならないもの（文字列、型、文など）は含まない</returns>
    /// <exception cref="InvalidOperationException">計算できないマクロを除いても、解析できない場合</exception>
    public static Dictionary<string, Result> Evaluate(string cppText, CppParserOptions options, IEnumerable<string> names)
    {
        var targets = names.ToList();
        var arguments = CreateArguments(options);
        List<string> messages = [];

        for (var i = 0; i <= MaxRetryCount; i++)
        {
            if (targets.Count == 0)
                return [];

            var (text, lines) = CreateSource(cppText + HelperMacros, targets);
            var values = Parse(text, arguments, out var errors);
            if (errors.Count == 0)
                return targets.ToDictionary(x => x, x => CreateResult(values[ValuePrefix + x], values[TypePrefix + x]));

            messages = [.. errors.Select(x => x.Message)];
            var invalid = errors.Where(x => lines.ContainsKey(x.Line)).Select(x => lines[x.Line]).ToHashSet();
            if (invalid.Count == 0)
                break;
            targets.RemoveAll(invalid.Contains);
        }

        throw new InvalidOperationException(
            "マクロの値を計算できませんでした。" + Environment.NewLine + string.Join(Environment.NewLine, messages.Take(5)));
    }

    private static Result CreateResult(long value, long type) => new(value, (int)(type & 0xFF), (NumberKind)(type >> 8));

    /// <summary>
    /// CppAst と同じ条件で解析するための、clang の引数を作る。
    /// </summary>
    private static string[] CreateArguments(CppParserOptions options)
    {
        var cpu = options.TargetCpu == CppTargetCpu.X86_64 ? "x86_64" : throw new NotSupportedException($"{options.TargetCpu}");
        return
        [
            "-xc++",
            $"--target={cpu}-{options.TargetVendor}-{options.TargetSystem}-{options.TargetAbi}",
            .. options.IncludeFolders.Select(x => $"-I{x}"),
            .. options.SystemIncludeFolders.Select(x => $"-isystem{x}"),
            .. options.Defines.Select(x => $"-D{x}"),
            .. options.AdditionalArguments,
            // 1回で、計算できないものをすべて見つける
            "-ferror-limit=0",
            // ヘッダーの警告は、CppAst での解析で表示している
            "-w"
        ];
    }

    /// <returns>ソースと、行番号からマクロの名前を調べる辞書</returns>
    private static (string Text, Dictionary<int, string> Lines) CreateSource(string header, List<string> names)
    {
        var builder = new StringBuilder(header);
        var line = header.Count(x => x == '\n');
        var lines = new Dictionary<int, string>();
        foreach (var name in names)
        {
            builder.Append(
                $"enum : long long {{ {ValuePrefix}{name} = CPP2CS_VALUE({name}), {TypePrefix}{name} = CPP2CS_TYPE({name}) }};\n");
            lines[++line] = name;
        }
        return (builder.ToString(), lines);
    }

    /// <summary>
    /// ソースを解析して、<see cref="CreateSource"/> で加えた enum の値を取り出す。
    /// </summary>
    /// <param name="errors">エラーと、その行番号。ヘッダーの中のエラーの行番号は 0</param>
    private static Dictionary<string, long> Parse(string text, string[] arguments, out List<(int Line, string Message)> errors)
    {
        errors = [];
        var values = new Dictionary<string, long>();

        using var index = CXIndex.Create();
        using var file = CXUnsavedFile.Create(FileName, text);
        var code = CXTranslationUnit.TryParse(
            index, FileName, arguments, [file], CXTranslationUnit_Flags.CXTranslationUnit_SkipFunctionBodies, out var unit);
        if (code != CXErrorCode.CXError_Success)
            throw new InvalidOperationException($"clang で解析できませんでした: {code}");

        using (unit)
        {
            // unit.GetDiagnostic は、1件ごとに全件の一覧を作り直すことがあり、件数が多いと終わらない
            using var diagnostics = unit.DiagnosticSet;
            for (uint i = 0; i < diagnostics.NumDiagnostics; i++)
            {
                using var diagnostic = diagnostics.GetDiagnostic(i);
                if (diagnostic.Severity < CXDiagnosticSeverity.CXDiagnostic_Error)
                    continue;

                // マクロの定義ではなく、使った場所の行番号を調べる
                diagnostic.Location.GetExpansionLocation(out var errorFile, out var line, out _, out _);
                errors.Add((errorFile.Name.ToString() == FileName ? (int)line : 0, diagnostic.Format(CXDiagnostic.DefaultDisplayOptions).ToString()));
            }
            if (errors.Count > 0)
                return values;

            unit.Cursor.VisitChildren((cursor, _, _) =>
            {
                if (cursor.Kind == CXCursorKind.CXCursor_EnumDecl && cursor.Location.IsFromMainFile)
                    return CXChildVisitResult.CXChildVisit_Recurse;
                if (cursor.Kind == CXCursorKind.CXCursor_EnumConstantDecl)
                    values[cursor.Spelling.ToString()] = cursor.EnumConstantDeclValue;
                return CXChildVisitResult.CXChildVisit_Continue;
            }, default);
        }
        return values;
    }
}
