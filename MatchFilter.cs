using CppAst;
using System.Text.RegularExpressions;
using MacroInfo = CppAstWrapper.CSGenerator.MacroInfo;
using MatchRule = Cpp2CS.Cpp2CSConfig.MatchRule;

namespace Cpp2CS;

public class MatchFilter
{
    private readonly MatchRule _matchRule;
    private readonly Func<string, bool>? _isMatch;

    public MatchFilter(MatchRule rule)
    {
        _matchRule = rule;
        var terms = (rule.SearchList ?? [])
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        // フィルタ未設定なら何も処理しない
        if (terms.Length == 0)
        {
            _isMatch = null;
            return;
        }

        _isMatch = rule.RuleType switch
        {
            MatchRule.MatchRuleType.Exact =>
                CreateExactMatcher(terms),

            MatchRule.MatchRuleType.Constains =>
                CreateContainsMatcher(terms),

            MatchRule.MatchRuleType.StartsWith =>
                CreateStartsWithMatcher(terms),

            MatchRule.MatchRuleType.Regex =>
                CreateRegexMatcher(terms),

            _ => null
        };
    }

    /// <summary>
    /// マッチした要素を除外する。
    /// </summary>
    public IEnumerable<T> ExecuteDeny<T>(IEnumerable<T> elements)
    {
        var isMatch = _isMatch;
        if (isMatch is null)
            return elements;

        return ExecuteCore(elements, isMatch, allow: false);
    }

    /// <summary>
    /// マッチした要素だけを抽出する。
    /// </summary>
    public IEnumerable<T> ExecuteAllow<T>(IEnumerable<T> elements)
    {
        var isMatch = _isMatch;
        if (isMatch is null)
            return elements;

        return ExecuteCore(elements, isMatch, allow: true);
    }

    private static IEnumerable<T> ExecuteCore<T>(
        IEnumerable<T> elements,
        Func<string, bool> isMatch,
        bool allow)
    {
        foreach (var element in elements)
        {
            var name = GetCppElementName(element);
            var matched =
                !string.IsNullOrEmpty(name) &&
                isMatch(name);

            if (matched == allow)
                yield return element;
        }
    }

    private static string GetCppElementName<T>(T element)
    {
        dynamic d = element!;
        return d.Name;
        //if (element is CppEnum enm)
        //    return enm.Name;
        //if (element is CppClass cls)
        //    return cls.Name;
        //if (element is CppFunction fnc)
        //    return fnc.Name;
        //if (element is CppMacro mac)
        //    return mac.Name;
        //if (element is CppField fld)
        //    return fld.Name;
        //if (element is MacroInfo mci)
        //    return mci.Name;

        //return "";
    }

    private static Func<string, bool> CreateExactMatcher(string[] terms)
    {
        var set = new HashSet<string>(terms, StringComparer.Ordinal);

        return name => set.Contains(name);
    }

    private static Func<string, bool> CreateContainsMatcher(
        string[] terms)
    {
        return name => terms.Any(
            term => name.Contains(
                term, StringComparison.Ordinal));
    }

    private static Func<string, bool> CreateStartsWithMatcher(
        string[] terms)
    {
        return name => terms.Any(
            term => name.StartsWith(
                term, StringComparison.Ordinal));
    }

    private static Func<string, bool> CreateRegexMatcher(
        string[] patterns)
    {
        var regexes = patterns
            .Select(pattern => new Regex(
                pattern,
                RegexOptions.Compiled |
                RegexOptions.CultureInvariant,
                TimeSpan.FromSeconds(1)))
            .ToArray();

        return name => regexes.Any(
            regex => regex.IsMatch(name));
    }
}
