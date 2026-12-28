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
        AssetTypeLabel = assetTypeLabel;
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
        AssetTypeLabel = assetTypeLabel;
        VersionTag = versionTag;
        Source = source;
        IsAdopted = isAdopted;
        ArchivedPath = archivedPath;
    }

    public FilePath FilePath { get; private set; }

    // 保存素材类型的原文（如「原画」），与项目类型表的对应在扫描时处理。
    public string? AssetTypeLabel { get; }

    public VersionTag? VersionTag { get; }

    public MountSource Source { get; }

    public bool IsAdopted { get; private set; }

    public FilePath? ArchivedPath { get; private set; }

    internal void Relocate(FilePath filePath) => FilePath = filePath;

    internal void SetAdopted(bool isAdopted) => IsAdopted = isAdopted;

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
        var isAdopted = !_mounts.Any(mount => string.Equals(mount.AssetTypeLabel, assetTypeLabel, StringComparison.Ordinal));
        var mount = new CutMount(filePath, assetTypeLabel, versionTag, source, isAdopted);
        _mounts.Add(mount);
        return mount;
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

    // 用户手动取消过挂载的文件路径，扫描时不再自动挂到任何卡上。
    public IReadOnlyCollection<string> ManuallyUnmountedPaths => _manuallyUnmountedPaths;

    // 最近一次扫描看到、但没有挂到任何卡上的文件。
    public IReadOnlyList<UnmountedFile> UnmountedFiles => _unmountedFiles.AsReadOnly();

    public static CutPlan Create(ProjectId projectId) => new(Guid.NewGuid(), projectId);

    public static CutPlan Restore(
        Guid id,
        ProjectId projectId,
        IEnumerable<CutCard> cards,
        IEnumerable<string> manuallyUnmountedPaths,
        IEnumerable<UnmountedFile> unmountedFiles,
        string? sourcePath = null)
    {
        var plan = new CutPlan(id, projectId);
        plan._cards.AddRange(cards);
        plan._manuallyUnmountedPaths.UnionWith(manuallyUnmountedPaths);
        plan._unmountedFiles.AddRange(unmountedFiles);
        plan.SourcePath = sourcePath ?? string.Empty;
        return plan;
    }

    public void SetSourcePath(string? sourcePath) => SourcePath = sourcePath?.Trim() ?? string.Empty;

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
        MountSource source)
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

        var owner = _cards.FirstOrDefault(item => item.Mounts.Any(mount => IsSamePath(mount.FilePath, filePath)));
        if (owner is not null)
        {
            return Result.Failure<CutMount>($"文件已挂在 {owner.CutNumber} 上：{filePath.Value}");
        }

        _unmountedFiles.RemoveAll(file => IsSamePath(file.FilePath, filePath));
        if (source == MountSource.Manual)
        {
            _manuallyUnmountedPaths.Remove(filePath.Value);
        }

        return Result.Success(card.AddMount(filePath, assetTypeLabel, versionTag, source));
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

        _manuallyUnmountedPaths.Add(removed.FilePath.Value);
        AddUnmountedFile(removed.FilePath);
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

        var occupied = FindCard(cutNumber);
        if (occupied is not null && occupied.Id != cardId)
        {
            return Result.Failure($"卡号 {cutNumber} 已存在。");
        }

        card.SetCutNumber(cutNumber);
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

    // 插卡、重排和撤销仍会改文件名。扫描前先把挂载路径改到新位置，避免旧路径失联、新文件又被重新挂上。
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

    public void ApplyScan(IEnumerable<CutPlanScanItem> items)
    {
        _unmountedFiles.Clear();
        foreach (var item in items
                     .Where(item => !string.IsNullOrWhiteSpace(item.FilePath.Value))
                     .OrderBy(item => item.FilePath.Value, StringComparer.OrdinalIgnoreCase))
        {
            if (FindMountOwner(item.FilePath) is not null)
            {
                continue;
            }

            if (_manuallyUnmountedPaths.Contains(item.FilePath.Value))
            {
                AddUnmountedFile(item.FilePath);
                continue;
            }

            if (item.CutNumber is { } cutNumber)
            {
                var card = FindCard(cutNumber) ?? AddCard(cutNumber).Value!;
                Mount(card.Id, item.FilePath, NormalizeLabel(item.AssetTypeLabel), item.VersionTag, MountSource.Automatic);
                continue;
            }

            AddUnmountedFile(item.FilePath);
        }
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

    private CutCard? FindMountOwner(FilePath filePath) =>
        _cards.FirstOrDefault(card => card.Mounts.Any(mount => IsSamePath(mount.FilePath, filePath)));

    private static string? NormalizeLabel(string? label) =>
        string.IsNullOrWhiteSpace(label) || label.Trim() == "—" ? null : label.Trim();

    private static bool IsSamePath(FilePath left, FilePath right) =>
        string.Equals(left.Value, right.Value, StringComparison.OrdinalIgnoreCase);
}
