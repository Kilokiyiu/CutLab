namespace CutLab.Application.Common;

using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.Scanning;
using CutLab.Domain.Services;
using CutLab.Domain.ValueObjects;

public sealed record ArchivePlanItem(
    FilePath? SourcePath,
    FilePath TargetPath,
    FileName? FileName,
    ArchivePlanStatus Status,
    ArchiveOperationKind OperationKind,
    string? Message,
    string? CutId = null,
    Guid? CardId = null,
    Guid? MountId = null);

public enum ArchivePlanStatus
{
    Ready,
    AlreadyInPlace,
    Conflict,
    Skipped
}

public enum ArchiveOperationKind
{
    MoveFile,
    CreateDirectory,
    CopyFile
}

public enum ArchiveExecutionMode
{
    CreateDirectoriesOnly,
    MoveFiles,
    CopyFiles
}

public static class ArchivePlanBuilder
{
    public static IReadOnlyList<ArchivePlanItem> Build(
        AnimationProject project,
        ScanSession session,
        IArchivePathResolver pathResolver,
        ArchiveExecutionMode mode,
        ConflictResolutionStrategy conflictStrategy = ConflictResolutionStrategy.Fail)
    {
        return mode switch
        {
            ArchiveExecutionMode.CreateDirectoriesOnly => BuildDirectoryPlan(project, session, pathResolver),
            ArchiveExecutionMode.MoveFiles => BuildMovePlan(project, session, pathResolver, conflictStrategy),
            _ => []
        };
    }

    public static IReadOnlyList<ArchivePlanItem> BuildCopyPlan(
        AnimationProject project,
        CutPlan plan,
        IArchivePathResolver pathResolver,
        INamingService namingService,
        ConflictResolutionStrategy conflictStrategy = ConflictResolutionStrategy.Fail)
    {
        var items = new List<ArchivePlanItem>();
        var createdDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reservedTargets = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

        foreach (var card in plan.Cards
                     .OrderBy(card => card.CutNumber.Episode)
                     .ThenBy(card => card.CutNumber.Scene)
                     .ThenBy(card => card.CutNumber.Cut)
                     .ThenBy(card => card.CutNumber.InsertSuffix ?? string.Empty, StringComparer.OrdinalIgnoreCase))
        {
            var cutId = card.CutNumber.ToString();
            if (card.Mounts.Count == 0)
            {
                items.Add(new ArchivePlanItem(
                    null,
                    new FilePath(string.Empty),
                    null,
                    ArchivePlanStatus.Skipped,
                    ArchiveOperationKind.CopyFile,
                    "这张卡还没有挂素材。",
                    cutId,
                    card.Id));
                continue;
            }

            foreach (var mount in card.Mounts.Where(mount => !mount.IsAdopted))
            {
                items.Add(new ArchivePlanItem(
                    mount.FilePath,
                    mount.FilePath,
                    new FileName(Path.GetFileName(mount.FilePath.Value)),
                    ArchivePlanStatus.Skipped,
                    ArchiveOperationKind.CopyFile,
                    "未采用的版本不归档。",
                    cutId,
                    card.Id,
                    mount.Id));
            }

            foreach (var mount in card.Mounts.Where(mount => mount.IsAdopted))
            {
                items.AddRange(BuildAdoptedCopyItems(
                    project,
                    card,
                    mount,
                    pathResolver,
                    namingService,
                    conflictStrategy,
                    createdDirectories,
                    reservedTargets));
            }
        }

        return items;
    }

    public static string ComputeFingerprint(IReadOnlyList<ArchivePlanItem> items)
    {
        var parts = items
            .Where(item => item.Status == ArchivePlanStatus.Ready)
            .Select(item =>
            {
                var source = item.SourcePath?.Value ?? string.Empty;
                var stamp = string.Empty;
                if (!string.IsNullOrWhiteSpace(source) && File.Exists(source))
                {
                    var info = new FileInfo(source);
                    stamp = $"{info.Length}:{info.LastWriteTimeUtc.Ticks}";
                }

                return $"{item.OperationKind}|{source}|{item.TargetPath.Value}|{stamp}|{item.MountId}";
            });
        return string.Join(";", parts);
    }

    private static IEnumerable<ArchivePlanItem> BuildAdoptedCopyItems(
        AnimationProject project,
        CutCard card,
        CutMount mount,
        IArchivePathResolver pathResolver,
        INamingService namingService,
        ConflictResolutionStrategy conflictStrategy,
        HashSet<string> createdDirectories,
        Dictionary<string, Guid> reservedTargets)
    {
        var cutId = card.CutNumber.ToString();
        if (!File.Exists(mount.FilePath.Value))
        {
            yield return new ArchivePlanItem(
                mount.FilePath,
                mount.FilePath,
                new FileName(Path.GetFileName(mount.FilePath.Value)),
                ArchivePlanStatus.Skipped,
                ArchiveOperationKind.CopyFile,
                "素材失联，不能归档。",
                cutId,
                card.Id,
                mount.Id);
            yield break;
        }

        if (!TryResolveAssetType(project.NamingConvention, mount.AssetTypeLabel, out var assetType))
        {
            yield return new ArchivePlanItem(
                mount.FilePath,
                mount.FilePath,
                new FileName(Path.GetFileName(mount.FilePath.Value)),
                ArchivePlanStatus.Skipped,
                ArchiveOperationKind.CopyFile,
                "挂载没有可归档的素材类型。",
                cutId,
                card.Id,
                mount.Id);
            yield break;
        }

        var generatedName = namingService.GenerateFileName(
            project.NamingConvention,
            card.CutNumber,
            assetType,
            Path.GetExtension(mount.FilePath.Value),
            mount.VersionTag);
        if (generatedName.IsFailure)
        {
            yield return new ArchivePlanItem(
                mount.FilePath,
                mount.FilePath,
                new FileName(Path.GetFileName(mount.FilePath.Value)),
                ArchivePlanStatus.Skipped,
                ArchiveOperationKind.CopyFile,
                generatedName.Error ?? "无法生成归档文件名。",
                cutId,
                card.Id,
                mount.Id);
            yield break;
        }

        var resolved = pathResolver.ResolveDirectory(
            project.ArchiveTemplate,
            project.NamingConvention,
            project.RootPath,
            card.CutNumber,
            assetType);
        if (resolved.IsFailure)
        {
            yield return new ArchivePlanItem(
                mount.FilePath,
                mount.FilePath,
                generatedName.Value,
                ArchivePlanStatus.Skipped,
                ArchiveOperationKind.CopyFile,
                resolved.Error ?? "无法解析归档路径。",
                cutId,
                card.Id,
                mount.Id);
            yield break;
        }

        var directoryPath = resolved.Value.Value;
        if (createdDirectories.Add(directoryPath))
        {
            yield return new ArchivePlanItem(
                null,
                resolved.Value,
                null,
                Directory.Exists(directoryPath) ? ArchivePlanStatus.AlreadyInPlace : ArchivePlanStatus.Ready,
                ArchiveOperationKind.CreateDirectory,
                Directory.Exists(directoryPath) ? "目录已存在。" : null,
                cutId,
                card.Id);
        }

        var targetFilePath = Path.Combine(directoryPath, generatedName.Value.Value);
        if (mount.ArchivedPath is { } archivedPath
            && string.Equals(archivedPath.Value, targetFilePath, StringComparison.OrdinalIgnoreCase)
            && File.Exists(targetFilePath))
        {
            yield return new ArchivePlanItem(
                mount.FilePath,
                new FilePath(targetFilePath),
                generatedName.Value,
                ArchivePlanStatus.AlreadyInPlace,
                ArchiveOperationKind.CopyFile,
                "这张卡已经归档到同一位置。",
                cutId,
                card.Id,
                mount.Id);
            yield break;
        }

        var resolution = TargetPathConflictResolver.ResolveArchiveMove(
            targetFilePath,
            generatedName.Value,
            mount.Id,
            reservedTargets,
            conflictStrategy);

        yield return new ArchivePlanItem(
            mount.FilePath,
            resolution.TargetPath,
            resolution.FileName,
            resolution.Status,
            ArchiveOperationKind.CopyFile,
            resolution.Message,
            cutId,
            card.Id,
            mount.Id);
    }

    private static bool TryResolveAssetType(
        NamingConvention namingConvention,
        string? assetTypeLabel,
        out AssetType assetType)
    {
        assetType = default;
        if (string.IsNullOrWhiteSpace(assetTypeLabel))
        {
            return false;
        }

        foreach (var pair in namingConvention.TypeSuffixes)
        {
            if (string.Equals(pair.Value, assetTypeLabel, StringComparison.Ordinal))
            {
                assetType = pair.Key;
                return true;
            }
        }

        foreach (AssetType candidate in Enum.GetValues<AssetType>())
        {
            if (string.Equals(AssetTypeDisplay.ToLabel(candidate), assetTypeLabel, StringComparison.Ordinal))
            {
                assetType = candidate;
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<ArchivePlanItem> BuildDirectoryPlan(
        AnimationProject project,
        ScanSession session,
        IArchivePathResolver pathResolver)
    {
        var items = new List<ArchivePlanItem>();
        var created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var asset in session.GetRecognized())
        {
            if (asset.ParsedCut is null || asset.AssetType is null)
            {
                continue;
            }

            foreach (var folder in project.ArchiveTemplate.FolderNames)
            {
                if (!TryMapFolderToAssetType(folder, out var assetType))
                {
                    continue;
                }

                var resolved = pathResolver.ResolveDirectory(
                    project.ArchiveTemplate,
                    project.NamingConvention,
                    project.RootPath,
                    asset.ParsedCut.Value,
                    assetType);

                if (resolved.IsFailure)
                {
                    continue;
                }

                var directoryPath = resolved.Value!.Value;
                if (!created.Add(directoryPath))
                {
                    continue;
                }

                FilePath targetDirectory = resolved.Value!;
                items.Add(new ArchivePlanItem(
                    default,
                    targetDirectory,
                    default,
                    Directory.Exists(directoryPath) ? ArchivePlanStatus.AlreadyInPlace : ArchivePlanStatus.Ready,
                    ArchiveOperationKind.CreateDirectory,
                    Directory.Exists(directoryPath) ? "目录已存在。" : null));
            }
        }

        return items;
    }

    private static IReadOnlyList<ArchivePlanItem> BuildMovePlan(
        AnimationProject project,
        ScanSession session,
        IArchivePathResolver pathResolver,
        ConflictResolutionStrategy conflictStrategy)
    {
        var items = new List<ArchivePlanItem>();
        var targetPaths = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

        foreach (var asset in session.GetRecognized())
        {
            if (asset.ParsedCut is null || asset.AssetType is null)
            {
                continue;
            }

            var fileName = asset.ProposedFileName?.Value
                ?? Path.GetFileName(asset.OriginalPath.Value);

            var resolved = pathResolver.ResolveDirectory(
                project.ArchiveTemplate,
                project.NamingConvention,
                project.RootPath,
                asset.ParsedCut.Value,
                asset.AssetType.Value);

            if (resolved.IsFailure)
            {
                items.Add(new ArchivePlanItem(
                    asset.OriginalPath,
                    asset.OriginalPath,
                    new FileName(fileName),
                    ArchivePlanStatus.Skipped,
                    ArchiveOperationKind.MoveFile,
                    resolved.Error ?? "无法解析归档路径。"));
                continue;
            }

            var resolvedPath = resolved.Value!;
            var targetFilePath = Path.Combine(resolvedPath.Value, fileName);
            var proposedFileName = new FileName(fileName);

            if (string.Equals(asset.OriginalPath.Value, targetFilePath, StringComparison.OrdinalIgnoreCase))
            {
                items.Add(new ArchivePlanItem(
                    asset.OriginalPath,
                    new FilePath(targetFilePath),
                    proposedFileName,
                    ArchivePlanStatus.AlreadyInPlace,
                    ArchiveOperationKind.MoveFile,
                    "文件已在目标位置。"));
                continue;
            }

            var resolution = TargetPathConflictResolver.ResolveArchiveMove(
                targetFilePath,
                proposedFileName,
                asset.Id,
                targetPaths,
                conflictStrategy);

            items.Add(new ArchivePlanItem(
                asset.OriginalPath,
                resolution.TargetPath,
                resolution.FileName,
                resolution.Status,
                ArchiveOperationKind.MoveFile,
                resolution.Message));
        }

        return items;
    }

    private static bool TryMapFolderToAssetType(string folder, out AssetType assetType)
    {
        assetType = folder switch
        {
            "分镜" => AssetType.Storyboard,
            "原画" => AssetType.Keyframe,
            "动画" => AssetType.Inbetween,
            "背景" => AssetType.Background,
            "渲染" => AssetType.Render,
            _ => default
        };

        return folder is "分镜" or "原画" or "动画" or "背景" or "渲染";
    }
}
