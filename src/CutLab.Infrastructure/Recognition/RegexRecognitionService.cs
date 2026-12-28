namespace CutLab.Infrastructure.Recognition;

using System.Text.RegularExpressions;
using CutLab.Domain.Services;
using CutLab.Domain.ValueObjects;

public sealed partial class RegexRecognitionService : IRecognitionService
{
    public RecognitionResult TryParse(
        string fileName,
        IReadOnlyList<RecognitionPattern> patterns,
        NamingConvention defaultConvention,
        int? fallbackEpisode = null,
        int? fallbackScene = null)
    {
        // 资源管理器改名时容易误带首尾空格，肉眼不可见；只影响匹配，不改磁盘文件名。
        var nameWithoutExtension = Path.GetFileNameWithoutExtension(fileName).Trim();
        var suffixes = MergeTypeSuffixes(defaultConvention.TypeSuffixes);
        var episodeFallback = fallbackEpisode is > 0 ? fallbackEpisode.Value : 1;
        var sceneFallback = fallbackScene is > 0 ? fallbackScene.Value : 1;
        var separator = string.IsNullOrEmpty(defaultConvention.Separator) ? "_" : defaultConvention.Separator;

        if (BuildStandardPattern(suffixes, separator).Match(nameWithoutExtension) is { Success: true } standardMatch)
        {
            return ParseStandardMatch(standardMatch, suffixes);
        }

        if (BuildSimplePattern(suffixes, separator).Match(nameWithoutExtension) is { Success: true } simpleMatch)
        {
            return ParseSimpleMatch(simpleMatch, episodeFallback, sceneFallback, suffixes);
        }

        if (BuildChineseCardPattern(suffixes).Match(nameWithoutExtension) is { Success: true } chineseMatch)
        {
            return ParseChineseMatch(chineseMatch, episodeFallback, sceneFallback, suffixes);
        }

        if (OrdinalCardPattern().Match(nameWithoutExtension) is { Success: true } ordinalMatch)
        {
            return ParseOrdinalMatch(ordinalMatch, episodeFallback, sceneFallback);
        }

        foreach (var pattern in patterns)
        {
            if (string.IsNullOrWhiteSpace(pattern.Pattern))
            {
                continue;
            }

            var regex = RecognitionPatternCompiler.TryCompile(pattern.Pattern, suffixes);
            if (regex?.Match(nameWithoutExtension) is not { Success: true } customMatch)
            {
                continue;
            }

            return ParseCustomMatch(customMatch, episodeFallback, sceneFallback, suffixes);
        }

        return new RecognitionResult(null, null, RecognitionStatus.Unrecognized, "未匹配任何识别规则。");
    }

    private static RecognitionResult ParseStandardMatch(Match match, IReadOnlyDictionary<AssetType, string> suffixes)
    {
        var episode = int.Parse(match.Groups["ep"].Value);
        var scene = int.Parse(match.Groups["sc"].Value);
        var cut = int.Parse(match.Groups["cut"].Value);
        var insert = string.IsNullOrEmpty(match.Groups["insert"].Value)
            ? null
            : match.Groups["insert"].Value;
        var typeText = match.Groups["type"].Value;
        var versionTag = ParseVersionGroup(match);
        return BuildResult(episode, scene, cut, insert, typeText, versionTag, suffixes);
    }

    private static RecognitionResult ParseSimpleMatch(
        Match match,
        int episode,
        int scene,
        IReadOnlyDictionary<AssetType, string> suffixes)
    {
        var cut = int.Parse(match.Groups["cut"].Value);
        var insert = string.IsNullOrEmpty(match.Groups["insert"].Value)
            ? null
            : match.Groups["insert"].Value;
        var typeText = match.Groups["type"].Value;
        var versionTag = ParseVersionGroup(match);
        return BuildResult(episode, scene, cut, insert, typeText, versionTag, suffixes);
    }

    private static RecognitionResult ParseChineseMatch(
        Match match,
        int episode,
        int scene,
        IReadOnlyDictionary<AssetType, string> suffixes)
    {
        var cut = int.Parse(match.Groups["cut"].Value);
        var typeText = match.Groups["type"].Value;
        return BuildResult(episode, scene, cut, null, typeText, null, suffixes);
    }

    private static RecognitionResult ParseOrdinalMatch(Match match, int episode, int scene)
    {
        var cut = int.Parse(match.Groups["cut"].Value);
        return new RecognitionResult(
            new CutNumber(episode, scene, cut),
            null,
            RecognitionStatus.Unrecognized,
            "已识别卡号，但缺少资产类型。",
            null);
    }

    private static RecognitionResult ParseCustomMatch(
        Match match,
        int episodeFallback,
        int sceneFallback,
        IReadOnlyDictionary<AssetType, string> suffixes)
    {
        if (!match.Groups["cut"].Success)
        {
            return new RecognitionResult(null, null, RecognitionStatus.Unrecognized, "自定义规则未识别卡号。");
        }

        var episode = match.Groups["ep"].Success
            ? int.Parse(match.Groups["ep"].Value)
            : episodeFallback;
        var scene = match.Groups["sc"].Success
            ? int.Parse(match.Groups["sc"].Value)
            : sceneFallback;
        var cut = int.Parse(match.Groups["cut"].Value);
        var insert = match.Groups["insert"].Success && !string.IsNullOrEmpty(match.Groups["insert"].Value)
            ? match.Groups["insert"].Value
            : null;
        var versionTag = ParseVersionGroup(match);

        if (!match.Groups["type"].Success)
        {
            return new RecognitionResult(
                new CutNumber(episode, scene, cut, insert),
                null,
                RecognitionStatus.Unrecognized,
                "已识别卡号，但缺少资产类型。",
                versionTag);
        }

        return BuildResult(episode, scene, cut, insert, match.Groups["type"].Value, versionTag, suffixes);
    }

    private static VersionTag? ParseVersionGroup(Match match) =>
        match.Groups["version"].Success
            ? VersionTagParser.TryParse(match.Groups["version"].Value)
            : null;

    private static RecognitionResult BuildResult(
        int episode,
        int scene,
        int cut,
        string? insertSuffix,
        string typeText,
        VersionTag? versionTag,
        IReadOnlyDictionary<AssetType, string> suffixes)
    {
        var assetType = MapAssetType(typeText, suffixes);
        if (assetType is null)
        {
            return new RecognitionResult(
                new CutNumber(episode, scene, cut, insertSuffix),
                null,
                RecognitionStatus.Unrecognized,
                $"无法识别资产类型：{typeText}",
                versionTag);
        }

        return new RecognitionResult(
            new CutNumber(episode, scene, cut, insertSuffix),
            assetType,
            RecognitionStatus.Recognized,
            null,
            versionTag);
    }

    private static AssetType? MapAssetType(string typeText, IReadOnlyDictionary<AssetType, string> suffixes)
    {
        foreach (var pair in MergeTypeSuffixes(suffixes))
        {
            if (string.Equals(pair.Value, typeText, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Key;
            }
        }

        return null;
    }

    private static IReadOnlyDictionary<AssetType, string> MergeTypeSuffixes(
        IReadOnlyDictionary<AssetType, string> typeSuffixes)
    {
        var merged = new Dictionary<AssetType, string>
        {
            [AssetType.Storyboard] = "分镜",
            [AssetType.Keyframe] = "原画",
            [AssetType.Inbetween] = "动画",
            [AssetType.Background] = "背景",
            [AssetType.Render] = "渲染"
        };

        foreach (var pair in typeSuffixes)
        {
            merged[pair.Key] = pair.Value;
        }

        return merged;
    }

    private static Regex BuildStandardPattern(IReadOnlyDictionary<AssetType, string> suffixes, string separator)
    {
        var typeGroup = RecognitionPatternCompiler.BuildTypeGroup(suffixes);
        var sep = Regex.Escape(separator);
        return new Regex(
            $"^EP(?<ep>\\d+){sep}S(?<sc>\\d+){sep}C(?<cut>\\d+)(?<insert>[a-z]?){sep}{typeGroup}(?:{sep}(?<version>v\\d+|draft|s))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static Regex BuildSimplePattern(IReadOnlyDictionary<AssetType, string> suffixes, string separator)
    {
        var typeGroup = RecognitionPatternCompiler.BuildTypeGroup(suffixes);
        var sep = Regex.Escape(separator);
        return new Regex(
            $"^C(?<cut>\\d+)(?<insert>[a-z]?){sep}{typeGroup}(?:{sep}(?<version>v\\d+|draft|s))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static Regex BuildChineseCardPattern(IReadOnlyDictionary<AssetType, string> suffixes)
    {
        var typeGroup = RecognitionPatternCompiler.BuildTypeGroup(suffixes);
        return new Regex($"^(?<cut>\\d+)卡{typeGroup}$", RegexOptions.CultureInvariant);
    }

    [GeneratedRegex(@"^第(?<cut>\d+)卡$")]
    private static partial Regex OrdinalCardPattern();
}
