namespace CutLab.Application.Reporting.CutPlanReport;

using CutLab.Application.Common;
using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Cuts;
using CutLab.Domain.ValueObjects;

public static class CutPlanCardStatus
{
    public const string MissingCard = "没有这张卡";
    public const string Unmounted = "有卡但没挂素材";
    public const string MissingFile = "素材失联";
    public const string Mounted = "已挂载素材";
}

public sealed record CutPlanIssue(
    string IssueType,
    CutNumber CutNumber,
    string Reason);

public sealed record CutPlanReport(
    CutScope Scope,
    IReadOnlyList<CutPlanIssue> Issues,
    IReadOnlyList<CutListExportRow> CutListRows,
    IReadOnlyList<CutProgressRow> ProgressRows,
    int RegisteredCount,
    int TotalExpected);

public static class CutPlanReportAnalyzer
{
    public static CutPlanReport Analyze(
        CutPlan plan,
        int preferredEpisode,
        int? scopeFromCut = null,
        int? scopeToCut = null,
        string? versionTagFilter = null,
        Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;

        if (plan.Cards.Count == 0)
        {
            throw new InvalidOperationException("镜头卡清单为空，无法按卡统计。");
        }

        var groups = plan.Cards
            .GroupBy(card => (card.CutNumber.Episode, card.CutNumber.Scene))
            .OrderByDescending(group => group.Key.Episode == preferredEpisode)
            .ThenBy(group => group.Key.Episode)
            .ThenBy(group => group.Key.Scene)
            .ToList();

        var issues = new List<CutPlanIssue>();
        var cutListRows = new List<CutListExportRow>();
        var progressRows = new List<CutProgressRow>();
        var registeredCount = 0;
        var totalExpected = 0;
        CutScope? primaryScope = null;

        foreach (var group in groups)
        {
            var sceneCards = group
                .OrderBy(card => card.CutNumber.Cut)
                .ThenBy(card => card.CutNumber.InsertSuffix ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var minCut = scopeFromCut ?? sceneCards.Min(card => card.CutNumber.Cut);
            var maxCut = scopeToCut ?? sceneCards.Max(card => card.CutNumber.Cut);
            if (minCut > maxCut)
            {
                throw new InvalidOperationException("缺卡检测范围无效：起始镜号不能大于结束镜号。");
            }

            var scope = new CutScope(
                new EpisodeNumber(group.Key.Episode),
                group.Key.Scene,
                new CutNumber(group.Key.Episode, group.Key.Scene, minCut),
                new CutNumber(group.Key.Episode, group.Key.Scene, maxCut));
            primaryScope ??= scope;

            var cardsInScope = sceneCards
                .Where(card => card.CutNumber.IsWithin(scope))
                .ToList();
            registeredCount += cardsInScope.Count;
            totalExpected += Math.Max(0, maxCut - minCut + 1);

            var occupiedCuts = cardsInScope
                .Select(card => card.CutNumber.Cut)
                .ToHashSet();

            for (var cut = minCut; cut <= maxCut; cut++)
            {
                if (!occupiedCuts.Contains(cut))
                {
                    var missingNumber = new CutNumber(group.Key.Episode, group.Key.Scene, cut);
                    issues.Add(new CutPlanIssue(
                        CutPlanCardStatus.MissingCard,
                        missingNumber,
                        "范围内没有这张卡。"));
                }
            }

            issues.AddRange(DetectInsertSuffixGaps(cardsInScope));

            foreach (var card in cardsInScope)
            {
                var mounts = FilterMounts(card.Mounts, versionTagFilter);
                var cardStatus = ResolveCardStatus(mounts, fileExists);
                cutListRows.AddRange(BuildCutListRows(card, mounts, cardStatus, fileExists));
                progressRows.Add(BuildProgressRow(card, mounts, cardStatus, fileExists));

                if (cardStatus == CutPlanCardStatus.Unmounted)
                {
                    issues.Add(new CutPlanIssue(
                        CutPlanCardStatus.Unmounted,
                        card.CutNumber,
                        "这张卡还没有挂素材。"));
                }
                else if (cardStatus == CutPlanCardStatus.MissingFile)
                {
                    var missingPaths = mounts
                        .Where(mount => !fileExists(mount.FilePath.Value))
                        .Select(mount => mount.FilePath.Value);
                    issues.Add(new CutPlanIssue(
                        CutPlanCardStatus.MissingFile,
                        card.CutNumber,
                        $"挂载的文件不在原位置：{string.Join("、", missingPaths)}"));
                }
            }
        }

        return new CutPlanReport(
            primaryScope!.Value,
            issues,
            cutListRows,
            progressRows,
            registeredCount,
            totalExpected);
    }

    private static IReadOnlyList<CutMount> FilterMounts(
        IReadOnlyList<CutMount> mounts,
        string? versionTagFilter) =>
        mounts
            .Where(mount => VersionTagParser.MatchesFilter(mount.VersionTag, versionTagFilter))
            .ToList();

    private static string ResolveCardStatus(
        IReadOnlyList<CutMount> mounts,
        Func<string, bool> fileExists)
    {
        if (mounts.Count == 0)
        {
            return CutPlanCardStatus.Unmounted;
        }

        return mounts.Any(mount => !fileExists(mount.FilePath.Value))
            ? CutPlanCardStatus.MissingFile
            : CutPlanCardStatus.Mounted;
    }

    private static IEnumerable<CutListExportRow> BuildCutListRows(
        CutCard card,
        IReadOnlyList<CutMount> mounts,
        string cardStatus,
        Func<string, bool> fileExists)
    {
        if (mounts.Count == 0)
        {
            yield return new CutListExportRow(
                card.CutNumber.ToString(),
                card.CutNumber.Episode,
                card.CutNumber.Scene,
                card.CutNumber.Cut,
                string.Empty,
                string.Empty,
                string.Empty,
                cardStatus,
                string.Empty,
                string.Empty,
                card.Note,
                string.Empty);
            yield break;
        }

        foreach (var mount in mounts)
        {
            var mountStatus = fileExists(mount.FilePath.Value)
                ? CutPlanCardStatus.Mounted
                : CutPlanCardStatus.MissingFile;
            yield return new CutListExportRow(
                card.CutNumber.ToString(),
                card.CutNumber.Episode,
                card.CutNumber.Scene,
                card.CutNumber.Cut,
                mount.AssetTypeLabel ?? string.Empty,
                Path.GetFileName(mount.FilePath.Value),
                mount.FilePath.Value,
                mountStatus,
                string.Empty,
                mount.IsAdopted ? "采用" : string.Empty,
                card.Note,
                mount.VersionTag?.Value ?? string.Empty);
        }
    }

    private static CutProgressRow BuildProgressRow(
        CutCard card,
        IReadOnlyList<CutMount> mounts,
        string cardStatus,
        Func<string, bool> fileExists)
    {
        var presentMounts = mounts
            .Where(mount => fileExists(mount.FilePath.Value))
            .ToList();
        var types = presentMounts
            .Select(mount => mount.AssetTypeLabel)
            .Where(label => !string.IsNullOrWhiteSpace(label))
            .ToHashSet(StringComparer.Ordinal);

        var hasStoryboard = types.Contains(AssetTypeDisplay.ToLabel(AssetType.Storyboard));
        var hasKeyframe = types.Contains(AssetTypeDisplay.ToLabel(AssetType.Keyframe));
        var hasInbetween = types.Contains(AssetTypeDisplay.ToLabel(AssetType.Inbetween));
        var hasBackground = types.Contains(AssetTypeDisplay.ToLabel(AssetType.Background));
        var hasRender = types.Contains(AssetTypeDisplay.ToLabel(AssetType.Render));

        var progressStatus = cardStatus is CutPlanCardStatus.Unmounted or CutPlanCardStatus.MissingFile
            ? cardStatus
            : ResolveTypeStatus(hasStoryboard, hasKeyframe, hasInbetween, hasBackground, hasRender);

        return new CutProgressRow(
            card.CutNumber.ToString(),
            card.CutNumber.Episode,
            card.CutNumber.Scene,
            card.CutNumber.Cut,
            card.CutNumber.InsertSuffix,
            hasStoryboard,
            hasKeyframe,
            hasInbetween,
            hasBackground,
            hasRender,
            presentMounts.Count,
            progressStatus);
    }

    private static IEnumerable<CutPlanIssue> DetectInsertSuffixGaps(IReadOnlyList<CutCard> cards)
    {
        var groups = cards.GroupBy(card => (card.CutNumber.Episode, card.CutNumber.Scene, card.CutNumber.Cut));
        foreach (var group in groups)
        {
            var usedSuffixes = group
                .Select(card => card.CutNumber.InsertSuffix)
                .Where(suffix => !string.IsNullOrWhiteSpace(suffix))
                .Select(suffix => suffix![0])
                .ToHashSet();

            if (usedSuffixes.Count == 0)
            {
                continue;
            }

            var maxSuffix = usedSuffixes.Max();
            for (var letter = 'b'; letter <= maxSuffix; letter++)
            {
                if (usedSuffixes.Contains(letter))
                {
                    continue;
                }

                yield return new CutPlanIssue(
                    "缺插卡后缀",
                    new CutNumber(group.Key.Episode, group.Key.Scene, group.Key.Cut, letter.ToString()),
                    $"C{group.Key.Cut:D3} 缺少插卡后缀 {letter}。");
            }
        }
    }

    private static string ResolveTypeStatus(
        bool hasStoryboard,
        bool hasKeyframe,
        bool hasInbetween,
        bool hasBackground,
        bool hasRender)
    {
        if (hasRender)
        {
            return "已渲染";
        }

        if (hasKeyframe && hasInbetween)
        {
            return "动画完成";
        }

        if (hasKeyframe)
        {
            return "有原画";
        }

        if (hasStoryboard)
        {
            return "有分镜";
        }

        if (hasBackground)
        {
            return "有背景";
        }

        return "待开始";
    }
}
