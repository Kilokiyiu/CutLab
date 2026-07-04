namespace CutLab.Application.Common;

using CutLab.Domain.Projects;
using CutLab.Domain.Scanning;
using CutLab.Domain.Services;
using CutLab.Domain.ValueObjects;

public static class InsertCutPreviewBuilder
{
    public static IReadOnlyList<ScanInventoryItem> Build(
        ScanSession session,
        InsertShiftPlan plan,
        IReadOnlyList<RenamePlanItem> renameItems,
        AnimationProject project,
        INamingService namingService,
        AssetType defaultAssetType,
        VersionTag? versionTag)
    {
        var renameByAsset = renameItems.ToDictionary(item => item.AssetId);
        var items = new List<ScanInventoryItem>();

        foreach (var asset in session.Assets
                     .OrderBy(a => a.ParsedCut?.Cut ?? int.MaxValue)
                     .ThenBy(a => a.ParsedCut?.InsertSuffix ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(a => a.OriginalPath.Value, StringComparer.OrdinalIgnoreCase))
        {
            if (renameByAsset.TryGetValue(asset.Id, out var renameItem))
            {
                items.Add(CreateFromRename(asset, renameItem));
                continue;
            }

            items.Add(CreateFromAsset(asset));
        }

        var hasInsertAssignment = items.Any(item =>
            item.ParsedCut == plan.InsertCut && !item.IsPlaceholder);

        if (!hasInsertAssignment)
        {
            var sampleName = namingService.GenerateFileName(
                project.NamingConvention,
                plan.InsertCut,
                defaultAssetType,
                ".png",
                versionTag);

            items.Add(new ScanInventoryItem(
                Guid.Empty,
                plan.InsertCut.ToString(),
                plan.InsertCut,
                plan.InsertCut.Episode,
                plan.InsertCut.Scene,
                AssetTypeDisplay.ToLabel(defaultAssetType),
                new FilePath(string.Empty),
                sampleName.IsSuccess ? sampleName.Value.Value : "（待添加素材）",
                "PendingInsert",
                "新建镜位：后续卡号已后移，请将素材放入源文件夹后重新扫描。",
                IsPlaceholder: true));
        }

        return items
            .OrderBy(item => item.ParsedCut?.Cut ?? int.MaxValue)
            .ThenBy(item => item.ParsedCut?.InsertSuffix ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.IsPlaceholder ? 0 : 1)
            .ThenBy(item => item.SourcePath.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static ScanInventoryItem CreateFromRename(ProductionAsset asset, RenamePlanItem renameItem)
    {
        var parsedCut = ResolveTargetCut(asset.ParsedCut, renameItem);
        return new ScanInventoryItem(
            asset.Id,
            parsedCut?.ToString() ?? asset.ParsedCut?.ToString() ?? string.Empty,
            parsedCut ?? asset.ParsedCut,
            parsedCut?.Episode ?? asset.ParsedCut?.Episode,
            parsedCut?.Scene ?? asset.ParsedCut?.Scene,
            AssetTypeDisplay.ToLabel(asset.AssetType),
            asset.OriginalPath,
            renameItem.ProposedFileName.Value,
            renameItem.Status.ToString(),
            renameItem.Message ?? string.Empty);
    }

    private static ScanInventoryItem CreateFromAsset(ProductionAsset asset)
    {
        var cutId = asset.ParsedCut?.ToString() ?? string.Empty;
        if (asset.RecognitionStatus == RecognitionStatus.Unrecognized)
        {
            return new ScanInventoryItem(
                asset.Id,
                cutId,
                asset.ParsedCut,
                asset.ParsedCut?.Episode,
                asset.ParsedCut?.Scene,
                AssetTypeDisplay.ToLabel(asset.AssetType),
                asset.OriginalPath,
                "—",
                "Unrecognized",
                "未匹配命名规则。");
        }

        return new ScanInventoryItem(
            asset.Id,
            cutId,
            asset.ParsedCut,
            asset.ParsedCut?.Episode,
            asset.ParsedCut?.Scene,
            AssetTypeDisplay.ToLabel(asset.AssetType),
            asset.OriginalPath,
            asset.ProposedFileName?.Value ?? "—",
            "AlreadyNamed",
            asset.ProposedFileName is null ? "无法生成目标文件名。" : "无需变更。");
    }

    private static CutNumber? ResolveTargetCut(CutNumber? sourceCut, RenamePlanItem renameItem)
    {
        if (sourceCut is null)
        {
            return null;
        }

        var fileName = renameItem.ProposedFileName.Value;
        var match = System.Text.RegularExpressions.Regex.Match(
            Path.GetFileNameWithoutExtension(fileName),
            @"C(?<cut>\d{3})");

        if (!match.Success)
        {
            return sourceCut;
        }

        var cut = int.Parse(match.Groups["cut"].Value);
        return new CutNumber(sourceCut.Value.Episode, sourceCut.Value.Scene, cut, sourceCut.Value.InsertSuffix);
    }
}
