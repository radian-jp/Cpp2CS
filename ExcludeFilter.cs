using CppAst;
using System.Text.RegularExpressions;

namespace Cpp2CS;

public class ExcludeFilter
{
    private readonly Cpp2CSConfig _config;

    private readonly HashSet<string> _excludeExact;
    private readonly string[] _excludeContains;
    private readonly Regex[] _excludeRegexes;

    public ExcludeFilter()
    {
        _config = Cpp2CSConfig.Load();

        _excludeExact = _config.Exclude.ExactList.ToHashSet(StringComparer.Ordinal);
        _excludeContains = _config.Exclude.ContainsList.ToArray();
        _excludeRegexes = _config.Exclude.RegexList
            .Select(x => new Regex(x, RegexOptions.Compiled))
            .ToArray();
    }

    public IEnumerable<T> Execute<T>(IEnumerable<T> elements)
    {
        foreach (var element in elements)
        {
            string name = "";
            if (element is ICppMember cpp)
            {
                name = cpp.Name;
            }
            if (string.IsNullOrEmpty(name))
                continue;

            if (_excludeExact.Contains(name))
                continue;

            if (_excludeContains.Any(x => x.Contains(name)))
                continue;

            if (_excludeRegexes.Any(x => x.IsMatch(name)))
                continue;

            yield return element;
        }
    }
}