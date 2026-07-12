using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using static Cpp2CS.Cpp2CSConfig;
using static Cpp2CS.Cpp2CSConfig.NameConverterRule;

namespace Cpp2CS;

public class NameConverter
{
    public static NameConverter Shared { get; } = new NameConverter();

    private readonly Cpp2CSConfig _config;

    private readonly HashSet<string> _excludeExact;
    private readonly string[] _excludeContains;
    private readonly Regex[] _excludeRegexes;
    private readonly Dictionary<string, string> _replaceExact;
    private readonly ReplaceInfo[] _replaceContains;
    private readonly (Regex regex, string after)[] _replaceRegexes;

    public NameConverter()
    {
        _config = Cpp2CSConfig.Load();

        _excludeExact = _config.NameConverter.ExcludeExact.ToHashSet(StringComparer.Ordinal);
        _excludeContains = _config.NameConverter.ExcludeContains.ToArray();
        _excludeRegexes = _config.NameConverter.ExcludeRegex
            .Select(x => new Regex(x, RegexOptions.Compiled))
            .ToArray();

        _replaceExact = _config.NameConverter.ReplaceExact
            .ToDictionary(
                x => x.Before,
                x => x.After,
                StringComparer.Ordinal);

        _replaceContains = _config.NameConverter.ReplaceContains
            .ToArray();

        _replaceRegexes = _config.NameConverter.ReplaceRegex
            .Select(x => (
                new Regex(x.Before, RegexOptions.Compiled),
                x.After))
            .ToArray();
    }

    public string? Convert(string? name)
    {
        if(IsExcluded(name))
            return null;

        // 完全一致置換
        if (_replaceExact.TryGetValue(name!, out var replaced))
            return replaced;

        // 部分一致置換
        foreach (var rule in _replaceContains)
        {
            if (name!.Contains(rule.Before))
                return name.Replace(rule.Before, rule.After);
        }

        // 正規表現置換
        foreach (var (regex, after) in _replaceRegexes)
        {
            if (regex.IsMatch(name!))
                return regex.Replace(name!, after);
        }

        return name;
    }

    public bool IsExcluded(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return false;

        if (_excludeExact.Contains(name))
            return true;

        foreach (var s in _excludeContains)
        {
            if (name.Contains(s))
                return true;
        }

        foreach (var regex in _excludeRegexes)
        {
            if (regex.IsMatch(name))
                return true;
        }

        return false;
    }
}