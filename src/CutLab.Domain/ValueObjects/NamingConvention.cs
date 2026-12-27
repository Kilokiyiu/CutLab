namespace CutLab.Domain.ValueObjects;

using System.Text.RegularExpressions;
using CutLab.Domain.Common;

public sealed record NamingConvention(
    string Template,
    string Separator,
    IReadOnlyDictionary<AssetType, string> TypeSuffixes)
{
    private static readonly Regex CutTokenRegex = new(
        @"\{CUT(?::0*[1-9]\d*)?\}",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static Result<NamingConvention> Create(
        string template,
        string separator,
        IReadOnlyDictionary<AssetType, string> typeSuffixes)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return Result.Failure<NamingConvention>("命名模板不能为空。");
        }

        if (!CutTokenRegex.IsMatch(template))
        {
            return Result.Failure<NamingConvention>("命名模板必须包含 {CUT} 或 {CUT:03} 这类卡号占位符。");
        }

        if (!template.Contains("{CUT:03}", StringComparison.Ordinal)
            && !template.Contains("{CUT}", StringComparison.Ordinal))
        {
            return Result.Failure<NamingConvention>("当前生成器仅支持 {CUT} 或 {CUT:03} 占位符，请改用其中之一。");
        }

        if (string.IsNullOrEmpty(separator))
        {
            return Result.Failure<NamingConvention>("命名分隔符不能为空。");
        }

        if (separator.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || separator.Contains('/')
            || separator.Contains('\\'))
        {
            return Result.Failure<NamingConvention>("命名分隔符包含非法字符。");
        }

        if (ContainsPathRisk(template))
        {
            return Result.Failure<NamingConvention>("命名模板不能包含路径穿越或非法文件名字符。");
        }

        foreach (var suffix in typeSuffixes.Values)
        {
            if (string.IsNullOrWhiteSpace(suffix)
                || ContainsPathRisk(suffix)
                || suffix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return Result.Failure<NamingConvention>($"类型后缀非法：{suffix}");
            }
        }

        var normalizedTemplate = ApplySeparatorToTemplate(template.Trim(), separator);
        return Result.Success(new NamingConvention(normalizedTemplate, separator, typeSuffixes));
    }

    public static string ApplySeparatorToTemplate(string template, string separator)
    {
        var withToken = template.Replace("{SEP}", separator, StringComparison.Ordinal);
        // EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE} -> honor separator before S/C and before {TYPE}
        withToken = Regex.Replace(withToken, @"\}[_\-]+(?=S\{)", "}" + separator);
        withToken = Regex.Replace(withToken, @"\}[_\-]+(?=C\{)", "}" + separator);
        withToken = Regex.Replace(withToken, @"\}[_\-]+\{", "}" + separator + "{");
        return withToken;
    }

    private static bool ContainsPathRisk(string value)
    {
        if (value.Contains("..", StringComparison.Ordinal)
            || value.Contains('/')
            || value.Contains('\\'))
        {
            return true;
        }

        foreach (var ch in value)
        {
            if (ch is '{' or '}' or ':')
            {
                continue;
            }

            if (Path.GetInvalidFileNameChars().Contains(ch))
            {
                return true;
            }
        }

        return false;
    }
}
