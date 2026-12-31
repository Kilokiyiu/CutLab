namespace CutLab.Domain.Cuts;

using CutLab.Domain.Common;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;

public enum MountSource
{
    Automatic,
    Manual
}

public sealed class CutMount : Entity<Guid>
{
    internal CutMount(
        FilePath filePath,
        string? assetTypeLabel,
        VersionTag? versionTag,
        MountSource source,
        bool isAdopted)
    {
        Id = Guid.NewGuid();
        FilePath = filePath;
        AssetTypeLabel = NormalizeAssetTypeLabel(assetTypeLabel);
        VersionTag = versionTag;
        Source = source;
        IsAdopted = isAdopted;
    }

    private CutMount(
        Guid id,
        FilePath filePath,
        string? assetTypeLabel,
        VersionTag? versionTag,
        MountSource source,
        bool isAdopted,
        FilePath? archivedPath)
    {
        Id = id;
        FilePath = filePath;
        AssetTypeLabel = NormalizeAssetTypeLabel(assetTypeLabel);
        VersionTag = versionTag;
        Source = source;
        IsAdopted = isAdopted;
        ArchivedPath = archivedPath;
    }

    public FilePath FilePath { get; private set; }

    // 保存素材类型的原文（如「原画」），与项目类型表的对应在扫描时处理。
    public string? AssetTypeLabel { get; private set; }

    public VersionTag? VersionTag { get; private set; }

    public MountSource Source { get; }

    public bool IsAdopted { get; private set; }

    public FilePath? ArchivedPath { get; private set; }

    internal void Relocate(FilePath filePath) => FilePath = filePath;

    internal void SetAdopted(bool isAdopted) => IsAdopted = isAdopted;

    internal void SetArchivedPath(FilePath? archivedPath) => ArchivedPath = archivedPath;

    internal void SetAssetTypeLabel(string? assetTypeLabel) =>
        AssetTypeLabel = NormalizeAssetTypeLabel(assetTypeLabel);

    internal void SetVersionTag(VersionTag? versionTag) => VersionTag = versionTag;

    // 界面上的「—」只表示还没有类型，不能当成真实类型写入挂载。
    public static string? NormalizeAssetTypeLabel(string? assetTypeLabel)
    {
        if (string.IsNullOrWhiteSpace(assetTypeLabel))
        {
            return null;
        }

        var trimmed = assetTypeLabel.Trim();
        return trimmed == "—" ? null : trimmed;
    }

    public static CutMount Restore(
        Guid id,
        FilePath filePath,
        string? assetTypeLabel,
        VersionTag? versionTag,
        MountSource source,
        bool isAdopted,
        FilePath? archivedPath) =>
        new(id, filePath, assetTypeLabel, versionTag, source, isAdopted, archivedPath);
}

public sealed class CutCard : Entity<Guid>
{
    private readonly List<CutMount> _mounts = [];

    internal CutCard(CutNumber cutNumber, string note)
    {
        Id = Guid.NewGuid();
        CutNumber = cutNumber;
        Note = note;
        Status = CutProductionStatus.Pending;
    }

    private CutCard(
        Guid id,
        CutNumber cutNumber,
        string note,
        CutProductionStatus status,
        IEnumerable<CutMount> mounts)
    {
        Id = id;
        CutNumber = cutNumber;
        Note = note;
        Status = status;
        _mounts.AddRange(mounts);
    }

    public CutNumber CutNumber { get; private set; }

    public string Note { get; private set; }

    internal void SetNote(string note) => Note = note;

    internal void SetCutNumber(CutNumber cutNumber) => CutNumber = cutNumber;

    internal CutMount? RemoveMount(FilePath filePath)
    {
        var mount = _mounts.FirstOrDefault(item =>
            string.Equals(item.FilePath.Value, filePath.Value, StringComparison.OrdinalIgnoreCase));
        if (mount is null)
        {
            return null;
        }

        _mounts.Remove(mount);
        if (mount.IsAdopted)
        {
            var replacement = _mounts.FirstOrDefault(item =>
                string.Equals(item.AssetTypeLabel, mount.AssetTypeLabel, StringComparison.Ordinal));
            replacement?.SetAdopted(true);
        }

        return mount;
    }

    public CutProductionStatus Status { get; private set; }

    public IReadOnlyList<CutMount> Mounts => _mounts.AsReadOnly();

    public static CutCard Restore(
        Guid id,
        CutNumber cutNumber,
        string note,
        CutProductionStatus status,
        IEnumerable<CutMount> mounts) =>
        new(id, cutNumber, note, status, mounts);

    // 同一素材类型的第一个文件自动成为采用版本，之后挂上的版本需要用户另行指定。
    internal CutMount AddMount(
        FilePath filePath,
        string? assetTypeLabel,
        VersionTag? versionTag,
        MountSource source)
    {
        var normalizedType = CutMount.NormalizeAssetTypeLabel(assetTypeLabel);
        var isAdopted = !_mounts.Any(mount => string.Equals(mount.AssetTypeLabel, normalizedType, StringComparison.Ordinal));
        var mount = new CutMount(filePath, normalizedType, versionTag, source, isAdopted);
        _mounts.Add(mount);
        return mount;
    }

    internal Result AdoptMount(Guid mountId)
    {
        var mount = _mounts.FirstOrDefault(item => item.Id == mountId);
        if (mount is null)
        {
            return Result.Failure("找不到要采用的挂载。");
        }

        foreach (var item in _mounts.Where(item =>
                     string.Equals(item.AssetTypeLabel, mount.AssetTypeLabel, StringComparison.Ordinal)))
        {
            item.SetAdopted(item.Id == mount.Id);
        }

        return Result.Success();
    }
}

public sealed record UnmountedFile(FilePath FilePath, string Note);

public sealed record CutPlanScanItem(
    FilePath FilePath,
    CutNumber? CutNumber,
    string? AssetTypeLabel,
    VersionTag? VersionTag);

/// <summary>
/// 一个项目的全部镜头卡。卡号可以变化，卡的 Id 不变；素材文件通过挂载与卡关联。
/// </summary>
public sealed class CutPlan : AggregateRoot<Guid>
{
    private readonly List<CutCard> _cards = [];
    private readonly HashSet<string> _manuallyUnmountedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<UnmountedFile> _unmountedFiles = [];
    private readonly List<string> _scannedFolders = [];

    private CutPlan(Guid id, ProjectId projectId)
    {
        Id = id;
        ProjectId = projectId;
        SourcePath = string.Empty;
    }

    public ProjectId ProjectId { get; }

    // 最近一次成功扫描或迁移时记住的素材文件夹，重开项目时用来恢复路径。
    public string SourcePath { get; private set; }

    public IReadOnlyList<CutCard> Cards => _cards.AsReadOnly();

    // 用户手动取消过挂载的文件路径。扫描不再自动挂载，这份记录仍保留，便于以后核对。
    public IReadOnlyCollection<string> ManuallyUnmountedPaths => _manuallyUnmountedPaths;

    // 扫描看到、但还没有挂到任何卡上的文件。
    public IReadOnlyList<UnmountedFile> UnmountedFiles => _unmountedFiles.AsReadOnly();

    // 这个项目里已经扫描过的素材文件夹，含递归扫描时看到的子文件夹。文件归到路径最长的那一层。
    public IReadOnlyList<string> ScannedFolders => _scannedFolders.AsReadOnly();

    // 旧数据里的自动挂载只退回一次。完成后重开项目要保留用户后来手动挂上的文件。
    public bool ManualMountWorkflowReady { get; private set; }

    public static CutPlan Create(ProjectId projectId) => new(Guid.NewGuid(), projectId);

    public static CutPlan Restore(
        Guid id,
        ProjectId projectId,
        IEnumerable<CutCard> cards,
        IEnumerable<string> manuallyUnmountedPaths,
        IEnumerable<UnmountedFile> unmountedFiles,
        string? sourcePath = null,
        IEnumerable<string>? scannedFolders = null,
        bool manualMountWorkflowReady = false)
    {
        var plan = new CutPlan(id, projectId);
        plan._cards.AddRange(cards);
        plan._manuallyUnmountedPaths.UnionWith(manuallyUnmountedPaths);
        plan._unmountedFiles.AddRange(unmountedFiles);
        plan.SourcePath = sourcePath ?? string.Empty;
        plan.ManualMountWorkflowReady = manualMountWorkflowReady;
        if (scannedFolders is not null)
        {
            foreach (var folder in scannedFolders)
            {
                plan.RememberScannedFolder(folder);
            }
        }

        if (plan._scannedFolders.Count == 0 && !string.IsNullOrWhiteSpace(plan.SourcePath))
        {
            plan.RememberScannedFolder(plan.SourcePath);
        }

        return plan;
    }

    public void SetSourcePath(string? sourcePath) => SourcePath = sourcePath?.Trim() ?? string.Empty;

    public void RememberScannedFolder(string? folder)
    {
        var normalized = NormalizeFolder(folder);
        if (normalized.Length == 0)
        {
            return;
        }

        if (_scannedFolders.Any(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _scannedFolders.Add(normalized);
    }

    public string ResolveScanFolder(string filePath)
    {
        var match = _scannedFolders
            .Where(folder => IsUnderFolder(filePath, folder))
            .OrderByDescending(folder => folder.Length)
            .FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(match))
        {
            return match;
        }

        return Path.GetDirectoryName(filePath) ?? string.Empty;
    }

    public CutCard? FindCard(CutNumber cutNumber) =>
        _cards.FirstOrDefault(card => card.CutNumber == cutNumber);

    public Result<CutCard> AddCard(CutNumber cutNumber, string? note = null)
    {
        if (FindCard(cutNumber) is not null)
        {
            return Result.Failure<CutCard>($"卡号 {cutNumber} 已存在。");
        }

        var card = new CutCard(cutNumber, note ?? string.Empty);
        _cards.Add(card);
        return Result.Success(card);
    }

    public Result<CutMount> Mount(
        Guid cardId,
        FilePath filePath,
        string? assetTypeLabel,
        VersionTag? versionTag,
        MountSource source,
        bool allowAdditionalCards = false)
    {
        var card = _cards.FirstOrDefault(item => item.Id == cardId);
        if (card is null)
        {
            return Result.Failure<CutMount>("找不到要挂载的镜头卡。");
        }

        if (string.IsNullOrWhiteSpace(filePath.Value))
        {
            return Result.Failure<CutMount>("素材文件路径为空。");
        }

        var owners = FindMountOwners(filePath);
        if (owners.Any(owner => owner.Id == cardId))
        {
            return Result.Failure<CutMount>($"这张卡已经挂了该文件：{filePath.Value}");
        }

        if (owners.Count > 0 && !allowAdditionalCards)
        {
            return Result.Failure<CutMount>($"文件已挂在 {FormatMountOwners(owners)} 上：{filePath.Value}");
        }

        _unmountedFiles.RemoveAll(file => IsSamePath(file.FilePath, filePath));
        if (source == MountSource.Manual)
        {
            _manuallyUnmountedPaths.Remove(filePath.Value);
        }

        return Result.Success(card.AddMount(filePath, CutMount.NormalizeAssetTypeLabel(assetTypeLabel), versionTag, source));
    }

    public Result RepairMountAssetType(Guid mountId, string? assetTypeLabel)
    {
        var mount = _cards.SelectMany(card => card.Mounts).FirstOrDefault(item => item.Id == mountId);
        if (mount is null)
        {
            return Result.Failure("找不到要补类型的挂载。");
        }

        mount.SetAssetTypeLabel(assetTypeLabel);
        return Result.Success();
    }

    // 旧挂载没有记下版本时，按文件名补认。已经有版本的挂载保持原样，避免覆盖用户确认过的记录。
    public Result RepairMountVersionTag(Guid mountId, VersionTag? versionTag)
    {
        var mount = _cards.SelectMany(card => card.Mounts).FirstOrDefault(item => item.Id == mountId);
        if (mount is null)
        {
            return Result.Failure("找不到要补版本的挂载。");
        }

        if (mount.VersionTag is null && versionTag is not null)
        {
            mount.SetVersionTag(versionTag);
        }

        return Result.Success();
    }

    // 把已经挂在其他卡上的文件改挂到目标卡。目标卡保留这份文件，其他卡上的同一文件会卸下。
    public Result<CutMount> MoveMountToCard(
        Guid targetCardId,
        FilePath filePath,
        string? assetTypeLabel,
        VersionTag? versionTag,
        MountSource source)
    {
        var target = _cards.FirstOrDefault(item => item.Id == targetCardId);
        if (target is null)
        {
            return Result.Failure<CutMount>("找不到要挂载的镜头卡。");
        }

        if (string.IsNullOrWhiteSpace(filePath.Value))
        {
            return Result.Failure<CutMount>("素材文件路径为空。");
        }

        var owners = FindMountOwners(filePath);
        if (owners.Count == 0)
        {
            return Mount(targetCardId, filePath, assetTypeLabel, versionTag, source);
        }

        foreach (var owner in owners.Where(owner => owner.Id != targetCardId).ToList())
        {
            var unmounted = Unmount(owner.Id, filePath);
            if (unmounted.IsFailure)
            {
                return Result.Failure<CutMount>(unmounted.Error ?? "更换挂载失败。");
            }
        }

        var existing = target.Mounts.FirstOrDefault(mount => IsSamePath(mount.FilePath, filePath));
        if (existing is not null)
        {
            return Result.Success(existing);
        }

        return Mount(targetCardId, filePath, assetTypeLabel, versionTag, source);
    }

    public Result Unmount(Guid cardId, FilePath filePath)
    {
        var card = _cards.FirstOrDefault(item => item.Id == cardId);
        if (card is null)
        {
            return Result.Failure("找不到要取消挂载的镜头卡。");
        }

        var removed = card.RemoveMount(filePath);
        if (removed is null)
        {
            return Result.Failure("这张卡没有挂载该文件。");
        }

        if (FindMountOwners(removed.FilePath).Count == 0)
        {
            _manuallyUnmountedPaths.Add(removed.FilePath.Value);
            AddUnmountedFile(removed.FilePath);
        }

        return Result.Success();
    }

    public Result RelocateMount(Guid cardId, FilePath currentPath, FilePath newPath)
    {
        var card = _cards.FirstOrDefault(item => item.Id == cardId);
        if (card is null)
        {
            return Result.Failure("找不到要重新定位的镜头卡。");
        }

        if (string.IsNullOrWhiteSpace(newPath.Value))
        {
            return Result.Failure("素材文件路径为空。");
        }

        var mount = card.Mounts.FirstOrDefault(item => IsSamePath(item.FilePath, currentPath));
        if (mount is null)
        {
            return Result.Failure("这张卡没有挂载该文件。");
        }

        var owner = FindMountOwner(newPath);
        if (owner is not null && !IsSamePath(currentPath, newPath))
        {
            return Result.Failure($"文件已挂在 {owner.CutNumber} 上：{newPath.Value}");
        }

        mount.Relocate(newPath);
        _unmountedFiles.RemoveAll(file => IsSamePath(file.FilePath, newPath));
        _manuallyUnmountedPaths.Remove(currentPath.Value);
        return Result.Success();
    }

    public Result UpdateCardNote(Guid cardId, string? note)
    {
        var card = _cards.FirstOrDefault(item => item.Id == cardId);
        if (card is null)
        {
            return Result.Failure("找不到要修改的镜头卡。");
        }

        card.SetNote(note ?? string.Empty);
        return Result.Success();
    }

    public Result ChangeCutNumber(Guid cardId, CutNumber cutNumber)
    {
        var card = _cards.FirstOrDefault(item => item.Id == cardId);
        if (card is null)
        {
            return Result.Failure("找不到要改号的镜头卡。");
        }

        var movingCards = new List<CutCard> { card };
        if (card.CutNumber.InsertSuffix is null)
        {
            movingCards.AddRange(_cards.Where(item =>
                item.Id != card.Id
                && item.CutNumber.Episode == card.CutNumber.Episode
                && item.CutNumber.Scene == card.CutNumber.Scene
                && item.CutNumber.Cut == card.CutNumber.Cut
                && item.CutNumber.InsertSuffix is not null));
        }

        var targets = movingCards
            .Select(item => item.Id == card.Id
                ? cutNumber
                : new CutNumber(cutNumber.Episode, cutNumber.Scene, cutNumber.Cut, item.CutNumber.InsertSuffix))
            .ToList();
        foreach (var target in targets)
        {
            var occupied = FindCard(target);
            if (occupied is not null && movingCards.All(item => item.Id != occupied.Id))
            {
                return Result.Failure($"卡号 {target} 已存在。");
            }
        }

        for (var index = 0; index < movingCards.Count; index++)
        {
            movingCards[index].SetCutNumber(new CutNumber(
                movingCards[index].CutNumber.Episode,
                movingCards[index].CutNumber.Scene,
                movingCards[index].CutNumber.Cut + 100000,
                movingCards[index].CutNumber.InsertSuffix));
        }

        for (var index = 0; index < movingCards.Count; index++)
        {
            movingCards[index].SetCutNumber(targets[index]);
        }

        return Result.Success();
    }

    public Result RemoveCard(Guid cardId)
    {
        var card = _cards.FirstOrDefault(item => item.Id == cardId);
        if (card is null)
        {
            return Result.Failure("找不到要移除的镜头卡。");
        }

        foreach (var mount in card.Mounts.ToList())
        {
            card.RemoveMount(mount.FilePath);
            AddUnmountedFile(mount.FilePath);
        }

        _cards.Remove(card);
        return Result.Success();
    }

    public CutPlan Clone() =>
        Restore(
            Id,
            ProjectId,
            _cards.Select(card => CutCard.Restore(
                card.Id,
                card.CutNumber,
                card.Note,
                card.Status,
                card.Mounts.Select(mount => CutMount.Restore(
                    mount.Id,
                    mount.FilePath,
                    mount.AssetTypeLabel,
                    mount.VersionTag,
                    mount.Source,
                    mount.IsAdopted,
                    mount.ArchivedPath)))),
            _manuallyUnmountedPaths,
            _unmountedFiles,
            SourcePath,
            _scannedFolders,
            ManualMountWorkflowReady);

    public Result<CutCard> InsertCardAfter(int episode, int scene, int afterCut)
    {
        if (afterCut < 1)
        {
            return Result.Failure<CutCard>("插卡位置必须大于 0。");
        }

        var cardsToShift = _cards
            .Where(card => card.CutNumber.Episode == episode
                           && card.CutNumber.Scene == scene
                           && card.CutNumber.Cut > afterCut)
            .OrderByDescending(card => card.CutNumber.Cut)
            .ThenByDescending(card => card.CutNumber.InsertSuffix ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var card in cardsToShift)
        {
            card.SetCutNumber(new CutNumber(
                card.CutNumber.Episode,
                card.CutNumber.Scene,
                card.CutNumber.Cut + 1,
                card.CutNumber.InsertSuffix));
        }

        return AddCard(new CutNumber(episode, scene, afterCut + 1));
    }

    public Result ReorderScene(int episode, int scene, int movedCut, int targetIndex)
    {
        var orderedCuts = _cards
            .Where(card => card.CutNumber.Episode == episode && card.CutNumber.Scene == scene)
            .Select(card => card.CutNumber.Cut)
            .Distinct()
            .OrderBy(cut => cut)
            .ToList();
        if (orderedCuts.Count == 0)
        {
            return Result.Failure("这一场没有可排序的卡。");
        }

        var fromIndex = orderedCuts.IndexOf(movedCut);
        if (fromIndex < 0)
        {
            return Result.Failure($"卡号 C{movedCut:D3} 不在当前场中。");
        }

        orderedCuts.RemoveAt(fromIndex);
        targetIndex = Math.Clamp(targetIndex, 0, orderedCuts.Count);
        orderedCuts.Insert(targetIndex, movedCut);

        var startCut = _cards
            .Where(card => card.CutNumber.Episode == episode && card.CutNumber.Scene == scene)
            .Select(card => card.CutNumber.Cut)
            .Min();
        var mapping = new Dictionary<int, int>();
        for (var index = 0; index < orderedCuts.Count; index++)
        {
            mapping[orderedCuts[index]] = startCut + index;
        }

        if (mapping.All(pair => pair.Key == pair.Value))
        {
            return Result.Failure("卡号顺序未发生变化。");
        }

        var sceneCards = _cards
            .Where(card => card.CutNumber.Episode == episode && card.CutNumber.Scene == scene)
            .ToList();
        foreach (var card in sceneCards)
        {
            card.SetCutNumber(new CutNumber(
                card.CutNumber.Episode,
                card.CutNumber.Scene,
                card.CutNumber.Cut + 100000,
                card.CutNumber.InsertSuffix));
        }

        foreach (var card in sceneCards)
        {
            var originalCut = card.CutNumber.Cut - 100000;
            card.SetCutNumber(new CutNumber(
                card.CutNumber.Episode,
                card.CutNumber.Scene,
                mapping[originalCut],
                card.CutNumber.InsertSuffix));
        }

        return Result.Success();
    }

    public Result AdoptMount(Guid cardId, Guid mountId)
    {
        var card = _cards.FirstOrDefault(item => item.Id == cardId);
        if (card is null)
        {
            return Result.Failure("找不到要标记采用的镜头卡。");
        }

        return card.AdoptMount(mountId);
    }

    public Result RecordMountArchive(Guid mountId, FilePath archivedPath)
    {
        var mount = _cards.SelectMany(card => card.Mounts).FirstOrDefault(item => item.Id == mountId);
        if (mount is null)
        {
            return Result.Failure("找不到要记录归档位置的挂载。");
        }

        mount.SetArchivedPath(archivedPath);
        return Result.Success();
    }

    public void ClearMissingArchivePaths()
    {
        foreach (var mount in _cards.SelectMany(card => card.Mounts))
        {
            if (mount.ArchivedPath is { } archivedPath && !File.Exists(archivedPath.Value))
            {
                mount.SetArchivedPath(null);
            }
        }
    }

    // 即时改名仍会改文件名。扫描前先把挂载路径改到新位置，避免旧路径失联、新文件又被重新挂上。
    public void FollowMovedFiles(IEnumerable<(string From, string To)> moves)
    {
        foreach (var (from, to) in moves)
        {
            if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
            {
                continue;
            }

            var mount = _cards.SelectMany(card => card.Mounts)
                .FirstOrDefault(item => string.Equals(item.FilePath.Value, from, StringComparison.OrdinalIgnoreCase));
            if (mount is not null)
            {
                mount.Relocate(new FilePath(to));
            }

            if (_manuallyUnmountedPaths.Remove(from))
            {
                _manuallyUnmountedPaths.Add(to);
            }

            var unmounted = _unmountedFiles.FindIndex(file =>
                string.Equals(file.FilePath.Value, from, StringComparison.OrdinalIgnoreCase));
            if (unmounted >= 0)
            {
                var note = _unmountedFiles[unmounted].Note;
                _unmountedFiles[unmounted] = new UnmountedFile(new FilePath(to), note);
            }
        }
    }

    public void ApplyScan(string folder, IEnumerable<CutPlanScanItem> items)
    {
        RememberScannedFolder(folder);
        SetSourcePath(folder);

        var scannedPaths = items
            .Where(item => !string.IsNullOrWhiteSpace(item.FilePath.Value))
            .Select(item => item.FilePath.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        _unmountedFiles.RemoveAll(file =>
            IsUnderFolder(file.FilePath.Value, folder)
            && !scannedPaths.Contains(file.FilePath.Value)
            && FindMountOwner(file.FilePath) is null);

        foreach (var item in items
                     .Where(item => !string.IsNullOrWhiteSpace(item.FilePath.Value))
                     .OrderBy(item => item.FilePath.Value, StringComparer.OrdinalIgnoreCase))
        {
            RememberFoldersForFile(item.FilePath.Value, folder);
            if (FindMountOwner(item.FilePath) is not null)
            {
                continue;
            }

            AddUnmountedFile(item.FilePath);
        }

        foreach (var mountPath in _cards.SelectMany(card => card.Mounts.Select(mount => mount.FilePath.Value)))
        {
            if (IsUnderFolder(mountPath, folder))
            {
                RememberFoldersForFile(mountPath, folder);
            }
        }

        PruneEmptyDescendantFolders(folder);
    }

    private void RememberFoldersForFile(string filePath, string scanRoot)
    {
        var root = NormalizeFolder(scanRoot);
        var current = NormalizeFolder(Path.GetDirectoryName(filePath));
        while (current.Length > 0)
        {
            if (!string.Equals(current, root, StringComparison.OrdinalIgnoreCase)
                && !IsUnderFolder(current, root))
            {
                break;
            }

            RememberScannedFolder(current);
            if (string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = NormalizeFolder(Path.GetDirectoryName(current));
        }
    }

    private void PruneEmptyDescendantFolders(string scanRoot)
    {
        var root = NormalizeFolder(scanRoot);
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };
        foreach (var filePath in _unmountedFiles.Select(file => file.FilePath.Value)
                     .Concat(_cards.SelectMany(card => card.Mounts.Select(mount => mount.FilePath.Value))))
        {
            if (!IsUnderFolder(filePath, root))
            {
                continue;
            }

            var current = NormalizeFolder(Path.GetDirectoryName(filePath));
            while (current.Length > 0)
            {
                keep.Add(current);
                if (string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                current = NormalizeFolder(Path.GetDirectoryName(current));
            }
        }

        _scannedFolders.RemoveAll(folder =>
            IsUnderFolder(folder, root)
            && !keep.Contains(NormalizeFolder(folder)));
    }

    // 旧项目第一次进入手动挂载流程时，把现有挂载全部退回未挂载，卡和备注留下。
    public bool ReleaseAllMountsForManualWorkflow()
    {
        if (ManualMountWorkflowReady)
        {
            return false;
        }

        foreach (var card in _cards)
        {
            foreach (var mount in card.Mounts.ToList())
            {
                Unmount(card.Id, mount.FilePath);
            }
        }

        ManualMountWorkflowReady = true;
        return true;
    }

    public void AddUnmountedFile(FilePath filePath, string? note = null)
    {
        var alreadyKnown = _unmountedFiles.Any(file => IsSamePath(file.FilePath, filePath))
                           || _cards.Any(card => card.Mounts.Any(mount => IsSamePath(mount.FilePath, filePath)));
        if (alreadyKnown)
        {
            return;
        }

        _unmountedFiles.Add(new UnmountedFile(filePath, note ?? string.Empty));
    }

    public CutCard? FindMountOwner(FilePath filePath) =>
        FindMountOwners(filePath).FirstOrDefault();

    public IReadOnlyList<CutCard> FindMountOwners(FilePath filePath) =>
        _cards.Where(card => card.Mounts.Any(mount => IsSamePath(mount.FilePath, filePath))).ToList();

    private static string FormatMountOwners(IReadOnlyList<CutCard> owners) =>
        string.Join("、", owners.Select(owner => owner.CutNumber.ToString()));

    private static string? NormalizeLabel(string? label) =>
        string.IsNullOrWhiteSpace(label) || label.Trim() == "—" ? null : label.Trim();

    private static bool IsSamePath(FilePath left, FilePath right) =>
        string.Equals(left.Value, right.Value, StringComparison.OrdinalIgnoreCase);

    private static string NormalizeFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return string.Empty;
        }

        return folder.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static bool IsUnderFolder(string filePath, string folder)
    {
        var normalizedFolder = NormalizeFolder(folder);
        if (normalizedFolder.Length == 0 || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        var prefix = normalizedFolder + Path.DirectorySeparatorChar;
        var altPrefix = normalizedFolder + Path.AltDirectorySeparatorChar;
        return filePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
               || filePath.StartsWith(altPrefix, StringComparison.OrdinalIgnoreCase);
    }
}
