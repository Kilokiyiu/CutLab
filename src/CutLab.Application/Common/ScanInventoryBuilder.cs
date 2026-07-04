namespace CutLab.Application.Common;

using CutLab.Domain.Scanning;
using CutLab.Domain.ValueObjects;

public sealed record ScanInventoryItem(
    Guid AssetId,
    string CutId,
    CutNumber? ParsedCut,
    int? Episode,
    int? Scene,
    string? AssetTypeLabel,
    FilePath SourcePath,
    string TargetDisplay,
    string Status,
    string Message,
    bool IsPlaceholder = false,
    bool IsMissingCut = false);

public static class ScanInventoryBuilder
{
    public static IReadOnlyList<ScanInventoryItem> Build(
        ScanSession session,
        ISet<int>? missingCutNumbers = null)
    {
        var renameItems = RenamePlanBuilder.Build(session).ToDictionary(item => item.AssetId);
        var inventory = new List<ScanInventoryItem>();

        foreach (var asset in session.Assets
                     .OrderBy(a => a.ParsedCut?.Cut ?? int.MaxValue)
                     .ThenBy(a => a.ParsedCut?.InsertSuffix ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(a => a.OriginalPath.Value, StringComparer.OrdinalIgnoreCase))
        {
            var cutId = asset.ParsedCut?.ToString() ?? string.Empty;
            var isMissing = asset.ParsedCut is { } cut
                            && missingCutNumbers is not null
                            && missingCutNumbers.Contains(cut.Cut);

            if (renameItems.TryGetValue(asset.Id, out var renameItem))
            {
                inventory.Add(new ScanInventoryItem(
                    asset.Id,
                    cutId,
                    asset.ParsedCut,
                    asset.ParsedCut?.Episode,
                    asset.ParsedCut?.Scene,
                    AssetTypeDisplay.ToLabel(asset.AssetType),
                    asset.OriginalPath,
                    renameItem.ProposedFileName.Value,
                    renameItem.Status.ToString(),
                    renameItem.Message ?? string.Empty,
                    IsMissingCut: isMissing));
                continue;
            }

            if (asset.RecognitionStatus == RecognitionStatus.Unrecognized)
            {
                inventory.Add(new ScanInventoryItem(
                    asset.Id,
                    cutId,
                    asset.ParsedCut,
                    asset.ParsedCut?.Episode,
                    asset.ParsedCut?.Scene,
                    AssetTypeDisplay.ToLabel(asset.AssetType),
                    asset.OriginalPath,
                    "—",
                    "Unrecognized",
                    "未匹配命名规则。",
                    IsMissingCut: isMissing));
                continue;
            }

            inventory.Add(new ScanInventoryItem(
                asset.Id,
                cutId,
                asset.ParsedCut,
                asset.ParsedCut?.Episode,
                asset.ParsedCut?.Scene,
                AssetTypeDisplay.ToLabel(asset.AssetType),
                asset.OriginalPath,
                asset.ProposedFileName?.Value ?? "—",
                "Skipped",
                asset.ProposedFileName is null ? "无法生成目标文件名。" : "跳过重命名预览。",
                IsMissingCut: isMissing));
        }

        if (missingCutNumbers is not null)
        {
            var representedCuts = inventory
                .Where(item => item.ParsedCut is not null)
                .Select(item => item.ParsedCut!.Value.Cut)
                .ToHashSet();

            foreach (var missingCut in missingCutNumbers.OrderBy(cut => cut))
            {
                if (representedCuts.Contains(missingCut))
                {
                    continue;
                }

                var sample = session.GetRecognized()
                    .Select(asset => asset.ParsedCut)
                    .FirstOrDefault(cut => cut is not null);

                var episode = sample?.Episode ?? 1;
                var scene = sample?.Scene ?? 1;
                var cutNumber = new CutNumber(episode, scene, missingCut);

                inventory.Add(new ScanInventoryItem(
                    Guid.Empty,
                    cutNumber.ToString(),
                    cutNumber,
                    episode,
                    scene,
                    "—",
                    new FilePath(string.Empty),
                    "—",
                    "MissingCut",
                    "范围内缺少该镜号的素材文件。",
                    IsPlaceholder: true,
                    IsMissingCut: true));
            }

            inventory.Sort(CompareInventory);
        }

        return inventory;
    }

    private static int CompareInventory(ScanInventoryItem left, ScanInventoryItem right)
    {
        var leftCut = left.ParsedCut?.Cut ?? int.MaxValue;
        var rightCut = right.ParsedCut?.Cut ?? int.MaxValue;
        var cutCompare = leftCut.CompareTo(rightCut);
        if (cutCompare != 0)
        {
            return cutCompare;
        }

        return string.Compare(
            left.SourcePath.Value,
            right.SourcePath.Value,
            StringComparison.OrdinalIgnoreCase);
    }
}
