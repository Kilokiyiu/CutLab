namespace CutLab.App.ViewModels;

using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CutLab.App.Services;
using CutLab.Application.Common;
using CutLab.Application.CutPlans;
using CutLab.Domain.Common;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;

public sealed class CardMountItemViewModel
{
    public CardMountItemViewModel(Guid mountId, string fileName, string assetTypeLabel, string versionText, bool isAdopted)
    {
        MountId = mountId;
        FileName = fileName;
        AssetTypeLabel = assetTypeLabel;
        VersionText = versionText;
        IsAdopted = isAdopted;
        DisplayText = isAdopted
            ? $"{fileName}  ·  {assetTypeLabel}  ·  采用"
            : $"{fileName}  ·  {assetTypeLabel}";
        CanAdopt = !isAdopted;
    }

    public Guid MountId { get; }

    public string FileName { get; }

    public string AssetTypeLabel { get; }

    public string VersionText { get; }

    public bool IsAdopted { get; }

    public string DisplayText { get; }

    public bool CanAdopt { get; }
}

public sealed class UnmountedFileViewModel
{
    public UnmountedFileViewModel(string fullPath, string note)
    {
        FullPath = fullPath;
        Note = note;
        FileName = Path.GetFileName(fullPath);
    }

    public string FullPath { get; }

    public string FileName { get; }

    public string Note { get; }
}

public sealed partial class ScannedFileViewModel : ObservableObject
{
    public ScannedFileViewModel(string fullPath, string folderPath, string statusText, bool isMounted)
    {
        FullPath = fullPath;
        FolderPath = folderPath;
        FileName = Path.GetFileName(fullPath);
        StatusText = statusText;
        IsMounted = isMounted;
        FolderLabel = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        DisplayText = $"{FolderLabel}  ·  {FileName}  ·  {statusText}";
        DetailText = $"{FolderLabel}  ·  {statusText}";
    }

    public string FullPath { get; }

    public string FolderPath { get; }

    public string FileName { get; }

    public string FolderLabel { get; }

    public string StatusText { get; }

    public bool IsMounted { get; }

    public string DisplayText { get; }

    public string DetailText { get; }

    [ObservableProperty]
    private Bitmap? _thumbnail;

    [ObservableProperty]
    private bool _isLinkHighlighted;

    [ObservableProperty]
    private bool _isSelected;

    public IBrush RowBackgroundBrush =>
        IsLinkHighlighted ? new SolidColorBrush(Color.Parse("#C8E6C9"))
        : IsSelected ? new SolidColorBrush(Color.Parse("#90CAF9"))
        : IsMounted ? new SolidColorBrush(Color.Parse("#E0E0E0"))
        : Brushes.White;

    partial void OnIsLinkHighlightedChanged(bool value) =>
        OnPropertyChanged(nameof(RowBackgroundBrush));

    partial void OnIsSelectedChanged(bool value) =>
        OnPropertyChanged(nameof(RowBackgroundBrush));
}

public sealed class ScannedFolderGroupViewModel
{
    public ScannedFolderGroupViewModel(string folderPath, IEnumerable<ScannedFileViewModel> files)
    {
        FolderPath = folderPath;
        FolderName = string.IsNullOrWhiteSpace(folderPath) ? "未分组" : folderPath;
        FolderLabel = string.IsNullOrWhiteSpace(folderPath)
            ? "未分组"
            : Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        Files = new ObservableCollection<ScannedFileViewModel>(files);
        FolderSummary = $"{Files.Count} 个文件  ·  {FolderName}";
    }

    public string FolderPath { get; }

    public string FolderName { get; }

    public string FolderLabel { get; }

    public string FolderSummary { get; }

    public ObservableCollection<ScannedFileViewModel> Files { get; }
}

public sealed partial class ScanFolderNodeViewModel : ObservableObject
{
    private ScanFolderNodeViewModel(
        ScannedFolderGroupViewModel? group,
        ScannedFileViewModel? file)
    {
        Group = group;
        File = file;
        IsFolder = group is not null;
        DisplayTitle = IsFolder ? group!.FolderLabel : file!.FileName;
        DetailText = IsFolder ? group!.FolderSummary : file!.DetailText;
        Children = [];
    }

    public static ScanFolderNodeViewModel ForFolder(ScannedFolderGroupViewModel group) =>
        new(group, null);

    public static ScanFolderNodeViewModel ForFile(ScannedFileViewModel file) =>
        new(null, file);

    public bool IsFolder { get; }

    public bool IsFile => !IsFolder;

    public ScannedFolderGroupViewModel? Group { get; }

    public ScannedFileViewModel? File { get; }

    public string DisplayTitle { get; }

    public string DetailText { get; }

    public ObservableCollection<ScanFolderNodeViewModel> Children { get; }

    public bool HasFolderChildren => Children.Any(child => child.IsFolder);

    [ObservableProperty]
    private bool _isExpanded;

    public IBrush RowBackgroundBrush =>
        File?.RowBackgroundBrush ?? Brushes.Transparent;

    public void RefreshHighlightBrush() =>
        OnPropertyChanged(nameof(RowBackgroundBrush));
}

public partial class MainWindowViewModel
{
    private readonly LoadCutPlanHandler? _loadCutPlanHandler;
    private readonly MigrateCutPlanHandler? _migrateCutPlanHandler;
    private readonly SaveCutPlanHandler? _saveCutPlanHandler;
    private readonly ApplyScanToCutPlanHandler? _applyScanToCutPlanHandler;
    private readonly FollowMovedFilesHandler? _followMovedFilesHandler;
    private CutPlan? _currentCutPlan;
    private bool _usingCutPlan;
    private int _scannedPreviewVersion;
    private bool _highlightFromFile;

    public ObservableCollection<UnmountedFileViewModel> UnmountedFiles { get; } = [];

    public ObservableCollection<ScannedFolderGroupViewModel> ScannedFolderGroups { get; } = [];

    public ObservableCollection<ScanFolderNodeViewModel> ScanFolderRoots { get; } = [];

    public ObservableCollection<ScanFolderNodeViewModel> ScanFullscreenFolders { get; } = [];

    public ObservableCollection<ScannedFileViewModel> ScannedFiles { get; } = [];

    public ObservableCollection<ScannedFileViewModel> CurrentFolderFiles { get; } = [];

    public ObservableCollection<CardMountItemViewModel> SelectedCardMounts { get; } = [];

    [ObservableProperty]
    private bool _isShowingScanFolders = true;

    [ObservableProperty]
    private bool _isShowingScanFolderFiles;

    [ObservableProperty]
    private bool _isShowingScanFullscreenFolders;

    [ObservableProperty]
    private bool _isShowingScanBack;

    [ObservableProperty]
    private string _scanBrowserTitle = "扫描到的文件夹";

    [ObservableProperty]
    private ScanFolderNodeViewModel? _selectedScanFolderNode;

    [ObservableProperty]
    private ScanFolderNodeViewModel? _selectedScanFullscreenFolder;

    [ObservableProperty]
    private bool _isScanBrowserFullscreen;

    [ObservableProperty]
    private string _scanBrowserFullscreenLabel = "全屏";

    private ScanFolderNodeViewModel? _currentScanFolder;
    private bool _suppressScanFolderSelection;
    private bool _suppressScanFullscreenSelection;

    [ObservableProperty]
    private UnmountedFileViewModel? _selectedUnmountedFile;

    [ObservableProperty]
    private ScannedFileViewModel? _selectedScannedFile;

    private bool CanUseCutPlan =>
        _loadCutPlanHandler is not null
        && _migrateCutPlanHandler is not null
        && _saveCutPlanHandler is not null
        && _applyScanToCutPlanHandler is not null;

    private async Task LoadCutPlanForCurrentProjectAsync()
    {
        if (_currentProjectId is null || !CanUseCutPlan)
        {
            LoadCatalogForCurrentProject();
            return;
        }

        var loaded = await _loadCutPlanHandler!.HandleAsync(new LoadCutPlanQuery(_currentProjectId.Value));
        if (loaded.IsFailure)
        {
            StatusMessage = loaded.Error ?? "镜头卡数据无法读取。";
            return;
        }

        if (loaded.Value is not null)
        {
            await PrepareManualMountWorkflowAsync(loaded.Value);
            await MigrateLegacyDrawingsAsync(loaded.Value);
            await RepairLoadedCutPlanAsync(loaded.Value);
            ShowCutPlan(loaded.Value);
            return;
        }

        if (_loadCutPlanHandler.LegacyCatalogExists(_currentProjectId.Value))
        {
            var confirmed = await _windowService.ConfirmAsync(
                "迁移旧卡目录",
                "这个项目还在使用旧的卡目录。确认后会转换成镜头卡和挂载，并写到单独的数据文件。\n旧卡目录会原样保留，作为迁移前的备份。旧版本 CutLab 仍能打开它，但只能看到迁移那一刻的内容，之后在新版本里做的修改不会写回去。");
            if (!confirmed)
            {
                _usingCutPlan = false;
                LoadCatalogForCurrentProject();
                StatusMessage = "未迁移。当前仍按旧卡目录显示，旧文件不会被改写。";
                return;
            }

            var migrated = await _migrateCutPlanHandler!.HandleAsync(new MigrateCutPlanCommand(_currentProjectId.Value));
            if (migrated.IsFailure || migrated.Value is null)
            {
                _usingCutPlan = false;
                LoadCatalogForCurrentProject();
                StatusMessage = migrated.Error ?? "迁移失败，旧卡目录没有改动。";
                return;
            }

            await PrepareManualMountWorkflowAsync(migrated.Value.Plan);
            await MigrateLegacyDrawingsAsync(migrated.Value.Plan);
            ShowCutPlan(migrated.Value.Plan);
            StatusMessage = $"已迁移镜头卡：{migrated.Value.CardCount} 张。挂载已退回未挂载列表，请按卡重新挂载。旧卡目录已保留。";
            return;
        }

        var created = CutPlan.Create(_currentProjectId.Value);
        created.SetSourcePath(_catalogSourcePath);
        created.ReleaseAllMountsForManualWorkflow();
        await _saveCutPlanHandler!.HandleAsync(created);
        await MigrateLegacyDrawingsAsync(created);
        ShowCutPlan(created);
    }

    private async Task PrepareManualMountWorkflowAsync(CutPlan plan)
    {
        if (!plan.ReleaseAllMountsForManualWorkflow() || _saveCutPlanHandler is null)
        {
            return;
        }

        await _saveCutPlanHandler.HandleAsync(plan);
        StatusMessage = "已把原来挂上的文件退回未挂载列表。卡和备注都还在，请重新挂载。";
    }

    private async Task ApplyCurrentScanToCutPlanAsync()
    {
        if (!_usingCutPlan || _currentProjectId is null || _currentSessionId is null || _applyScanToCutPlanHandler is null)
        {
            return;
        }

        var applied = await _applyScanToCutPlanHandler.HandleAsync(
            new ApplyScanToCutPlanCommand(_currentProjectId.Value, _currentSessionId.Value));
        if (applied.IsFailure || applied.Value is null)
        {
            StatusMessage = applied.Error ?? "扫描结果未能写入文件列表。";
            return;
        }

        ShowCutPlan(applied.Value);
    }

    private async Task FollowLatestFileMovesAsync(bool reverse)
    {
        if (!_usingCutPlan || _currentProjectId is null || _followMovedFilesHandler is null)
        {
            return;
        }

        var moves = await _followMovedFilesHandler.ReadLatestMovesAsync(_currentProjectId.Value, reverse);
        var followed = await _followMovedFilesHandler.HandleAsync(new FollowMovedFilesCommand(_currentProjectId.Value, moves));
        if (followed.IsSuccess && followed.Value is not null)
        {
            _currentCutPlan = followed.Value;
        }
    }

    private void ShowCutPlan(CutPlan plan)
    {
        _currentCutPlan = plan;
        _usingCutPlan = true;
        _catalogSourcePath = plan.SourcePath;
        if (!string.IsNullOrWhiteSpace(plan.SourcePath))
        {
            SourcePath = plan.SourcePath;
        }

        _loadingCatalog = true;
        try
        {
            PreviewItems.Clear();
            foreach (var card in plan.Cards
                         .OrderBy(card => card.CutNumber.Episode)
                         .ThenBy(card => card.CutNumber.Scene)
                         .ThenBy(card => card.CutNumber.Cut)
                         .ThenBy(card => card.CutNumber.InsertSuffix ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            {
                var mount = card.Mounts.FirstOrDefault(item => item.IsAdopted) ?? card.Mounts.FirstOrDefault();
                PreviewItems.Add(CreateCardRow(card, mount));
            }

            RefreshUnmountedFiles();
            RefreshScannedFiles();
            _ = WarmMountedClipCacheAsync();
        }
        finally
        {
            _loadingCatalog = false;
        }

        RebuildHierarchyTree();
        RebuildVisiblePreviewItems();
        RebuildCutGallery();
        var restored = FindPreviewRowToRestore();
        SelectedPreviewRow = restored is not null && VisiblePreviewItems.Contains(restored)
            ? restored
            : VisiblePreviewItems.FirstOrDefault();
        StatusMessage = $"已恢复镜头卡：{plan.Cards.Count} 张，未挂载文件 {plan.UnmountedFiles.Count} 个。";
        RefreshSelectedCardMounts();
        RefreshLinkHighlights();
        NotifyMountCommandsChanged();
        InsertCutCommand.NotifyCanExecuteChanged();
        ArchiveCutPlanCommand.NotifyCanExecuteChanged();
        CreateArchiveDirectoriesCommand.NotifyCanExecuteChanged();
        MoveToArchiveCommand.NotifyCanExecuteChanged();
        UpdateEditUndoState();
        OnPropertyChanged(nameof(UsesCutPlanWorkflow));
        OnPropertyChanged(nameof(UsesLegacyArchiveButtons));
    }

    private static PreviewRowViewModel CreateCardRow(CutCard card, CutMount? mount)
    {
        var path = mount?.FilePath.Value ?? string.Empty;
        var missing = mount is not null && !File.Exists(path);
        var placeholder = mount is null;
        var archived = !placeholder
            && !missing
            && card.Mounts.Where(item => item.IsAdopted).All(item =>
                item.ArchivedPath is { } archivedPath && File.Exists(archivedPath.Value))
            && card.Mounts.Any(item => item.IsAdopted);
        return new PreviewRowViewModel(
            card.CutNumber.ToString(),
            card.CutNumber,
            path,
            placeholder ? "（待添加素材）" : Path.GetFileName(path),
            card.CutNumber.ToString(),
            missing ? "Missing" : placeholder ? "PendingInsert" : "Pending",
            missing ? "素材失联。" : placeholder ? "尚未挂载素材。" : archived ? "已归档。" : "已挂载素材。",
            card.CutNumber.Episode,
            card.CutNumber.Scene,
            mount?.AssetTypeLabel,
            isPlaceholder: placeholder,
            note: card.Note,
            assetId: mount?.Id ?? card.Id,
            isManuallyEdited: true,
            cardId: card.Id);
    }

    private async Task PersistCutPlanAsync()
    {
        if (!_usingCutPlan || _currentCutPlan is null || _saveCutPlanHandler is null)
        {
            return;
        }

        _currentCutPlan.SetSourcePath(_catalogSourcePath);
        await _saveCutPlanHandler.HandleAsync(_currentCutPlan);
    }

    private async Task RepairLoadedCutPlanAsync(CutPlan plan)
    {
        var changed = false;
        foreach (var mount in plan.Cards.SelectMany(card => card.Mounts).ToList())
        {
            var needsType = CutMount.NormalizeAssetTypeLabel(mount.AssetTypeLabel) is null;
            var needsVersion = mount.VersionTag is null;
            if (!needsType && !needsVersion)
            {
                continue;
            }

            var identity = await ResolveMountFileIdentityAsync(mount.FilePath.Value);
            if (needsType
                && !string.Equals(mount.AssetTypeLabel, identity.AssetTypeLabel, StringComparison.Ordinal)
                && plan.RepairMountAssetType(mount.Id, identity.AssetTypeLabel).IsSuccess)
            {
                changed = true;
            }

            if (needsVersion
                && identity.VersionTag is not null
                && plan.RepairMountVersionTag(mount.Id, identity.VersionTag).IsSuccess
                && mount.VersionTag is not null)
            {
                changed = true;
            }
        }

        var missingArchive = plan.Cards
            .SelectMany(card => card.Mounts)
            .Any(mount => mount.ArchivedPath is { } archivedPath && !File.Exists(archivedPath.Value));
        if (missingArchive)
        {
            plan.ClearMissingArchivePaths();
            changed = true;
        }

        if (!changed || _saveCutPlanHandler is null)
        {
            return;
        }

        await _saveCutPlanHandler.HandleAsync(plan);
    }

    private async Task<MountFileIdentity> ResolveMountFileIdentityAsync(string filePath)
    {
        if (_recognitionService is null
            || _animationProjectRepository is null
            || _currentProjectId is null)
        {
            return new MountFileIdentity(null, null);
        }

        var project = await _animationProjectRepository.GetByIdAsync(_currentProjectId.Value);
        if (project is null)
        {
            return new MountFileIdentity(null, null);
        }

        return MountAssetTypeResolver.Recognize(_recognitionService, project, filePath);
    }

    private void SyncCutPlanFromRows()
    {
        if (_currentCutPlan is null)
        {
            return;
        }

        foreach (var row in PreviewItems.Where(row => row.ParsedCut is not null))
        {
            var card = _currentCutPlan.FindCard(row.ParsedCut!.Value);
            if (card is null)
            {
                var added = _currentCutPlan.AddCard(row.ParsedCut.Value, row.Note);
                if (added.IsFailure)
                {
                    continue;
                }

                card = added.Value;
            }

            if (card is null)
            {
                continue;
            }

            _currentCutPlan.UpdateCardNote(card.Id, row.Note);
            if (card.CutNumber != row.ParsedCut.Value)
            {
                _currentCutPlan.ChangeCutNumber(card.Id, row.ParsedCut.Value);
            }
        }
    }

    private void RefreshUnmountedFiles()
    {
        UnmountedFiles.Clear();
        if (_currentCutPlan is null)
        {
            return;
        }

        foreach (var file in _currentCutPlan.UnmountedFiles)
        {
            UnmountedFiles.Add(new UnmountedFileViewModel(file.FilePath.Value, file.Note));
        }
    }

    private void ClearCutPlanViewState()
    {
        _currentCutPlan = null;
        _usingCutPlan = false;
        UnmountedFiles.Clear();
        SelectedCardMounts.Clear();
        RefreshScannedFiles();
        OnPropertyChanged(nameof(UsesCutPlanWorkflow));
        OnPropertyChanged(nameof(UsesLegacyArchiveButtons));
    }

    private void RefreshScannedFiles()
    {
        var expandedFolders = CaptureExpandedScanFolders();
        ScannedFolderGroups.Clear();
        ScanFolderRoots.Clear();
        ScanFullscreenFolders.Clear();
        ScannedFiles.Clear();
        CurrentFolderFiles.Clear();
        if (_currentCutPlan is null)
        {
            ShowScanFolderList();
            ToggleScanBrowserFullscreenCommand.NotifyCanExecuteChanged();
            return;
        }

        var files = _currentCutPlan.UnmountedFiles
            .Select(file => file.FilePath.Value)
            .Concat(_currentCutPlan.Cards.SelectMany(card => card.Mounts.Select(mount => mount.FilePath.Value)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path =>
            {
                var owners = _currentCutPlan.FindMountOwners(new FilePath(path));
                var mounted = owners.Count > 0;
                var ownerText = string.Join("、", owners.Select(owner => owner.CutNumber.ToString()));
                var missing = !File.Exists(path);
                var status = mounted
                    ? missing ? $"已挂到 {ownerText}，素材失联" : $"已挂到 {ownerText}"
                    : missing ? "未挂载，文件不在原位置" : "未挂载";
                return new ScannedFileViewModel(path, _currentCutPlan.ResolveScanFolder(path), status, mounted);
            })
            .ToList();

        var folders = _currentCutPlan.ScannedFolders
            .Concat(files.Select(file => file.FolderPath))
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(folder => folder, StringComparer.OrdinalIgnoreCase);

        foreach (var folder in folders)
        {
            var groupFiles = files
                .Where(file => string.Equals(file.FolderPath, folder, StringComparison.OrdinalIgnoreCase))
                .OrderBy(file => file.FileName, StringComparer.OrdinalIgnoreCase);
            var group = new ScannedFolderGroupViewModel(folder, groupFiles);
            ScannedFolderGroups.Add(group);
            foreach (var file in group.Files)
            {
                ScannedFiles.Add(file);
            }
        }

        RebuildScanFolderTree();
        RestoreExpandedScanFolders(expandedFolders);
        RestoreScanBrowserLocation();
        ToggleScanBrowserFullscreenCommand.NotifyCanExecuteChanged();
        RefreshLinkHighlights();
        _ = LoadScannedFileThumbnailsAsync(++_scannedPreviewVersion);
    }

    private void RebuildScanFolderTree()
    {
        ScanFolderRoots.Clear();
        var nodes = new Dictionary<string, ScanFolderNodeViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in ScannedFolderGroups)
        {
            if (string.IsNullOrWhiteSpace(group.FolderPath))
            {
                var ungrouped = ScanFolderNodeViewModel.ForFolder(group);
                foreach (var file in group.Files)
                {
                    ungrouped.Children.Add(ScanFolderNodeViewModel.ForFile(file));
                }

                ScanFolderRoots.Add(ungrouped);
                continue;
            }

            nodes[NormalizeScanFolder(group.FolderPath)] = ScanFolderNodeViewModel.ForFolder(group);
        }

        foreach (var pair in nodes.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
        {
            var parentPath = FindScannedParentFolder(pair.Key, nodes.Keys);
            if (parentPath is null)
            {
                ScanFolderRoots.Add(pair.Value);
            }
            else
            {
                nodes[parentPath].Children.Add(pair.Value);
            }
        }

        foreach (var pair in nodes)
        {
            foreach (var file in pair.Value.Group!.Files)
            {
                pair.Value.Children.Add(ScanFolderNodeViewModel.ForFile(file));
            }
        }
    }

    private HashSet<string> CaptureExpandedScanFolders()
    {
        var expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in ScanFolderRoots)
        {
            CollectExpandedScanFolders(root, expanded);
        }

        return expanded;
    }

    private static void CollectExpandedScanFolders(ScanFolderNodeViewModel node, HashSet<string> expanded)
    {
        if (node.IsFolder && node.IsExpanded && node.Group is not null)
        {
            expanded.Add(node.Group.FolderPath);
        }

        foreach (var child in node.Children)
        {
            CollectExpandedScanFolders(child, expanded);
        }
    }

    private void RestoreExpandedScanFolders(HashSet<string> expanded)
    {
        foreach (var root in ScanFolderRoots)
        {
            RestoreExpandedScanFolders(root, expanded);
        }
    }

    private static void RestoreExpandedScanFolders(ScanFolderNodeViewModel node, HashSet<string> expanded)
    {
        if (node.IsFolder
            && node.Group is not null
            && expanded.Contains(node.Group.FolderPath))
        {
            node.IsExpanded = true;
        }

        foreach (var child in node.Children)
        {
            RestoreExpandedScanFolders(child, expanded);
        }
    }

    private PreviewRowViewModel? FindPreviewRowToRestore()
    {
        var cardId = SelectedPreviewRow?.CardId ?? Guid.Empty;
        if (cardId != Guid.Empty)
        {
            var byCard = PreviewItems.FirstOrDefault(row => row.CardId == cardId);
            if (byCard is not null)
            {
                return byCard;
            }
        }

        var cutId = SelectedPreviewRow?.CutId;
        if (string.IsNullOrWhiteSpace(cutId))
        {
            return null;
        }

        return PreviewItems.FirstOrDefault(row =>
            string.Equals(row.CutId, cutId, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeScanFolder(string folderPath) =>
        folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static string? FindScannedParentFolder(string folderPath, IEnumerable<string> scannedFolders)
    {
        string? parent = null;
        foreach (var candidate in scannedFolders)
        {
            if (string.Equals(candidate, folderPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!IsNestedScanFolder(folderPath, candidate))
            {
                continue;
            }

            if (parent is null || candidate.Length > parent.Length)
            {
                parent = candidate;
            }
        }

        return parent;
    }

    private static bool IsNestedScanFolder(string folderPath, string parentPath)
    {
        var parent = NormalizeScanFolder(parentPath);
        var child = NormalizeScanFolder(folderPath);
        return child.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || child.StartsWith(parent + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private ScanFolderNodeViewModel? FindScanFolderNode(string folderPath)
    {
        foreach (var root in ScanFolderRoots)
        {
            var match = FindScanFolderNode(root, folderPath);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private static ScanFolderNodeViewModel? FindScanFolderNode(ScanFolderNodeViewModel node, string folderPath)
    {
        if (node.IsFolder
            && node.Group is not null
            && string.Equals(node.Group.FolderPath, folderPath, StringComparison.OrdinalIgnoreCase))
        {
            return node;
        }

        foreach (var child in node.Children)
        {
            var match = FindScanFolderNode(child, folderPath);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private ScanFolderNodeViewModel? FirstScanFolderNode() =>
        ScanFolderRoots.FirstOrDefault(node => node.IsFolder);

    private ScanFolderNodeViewModel? FindParentScanFolder(ScanFolderNodeViewModel node)
    {
        foreach (var root in ScanFolderRoots)
        {
            var parent = FindParentScanFolder(root, node);
            if (parent is not null)
            {
                return parent;
            }
        }

        return null;
    }

    private static ScanFolderNodeViewModel? FindParentScanFolder(
        ScanFolderNodeViewModel current,
        ScanFolderNodeViewModel target)
    {
        foreach (var child in current.Children)
        {
            if (ReferenceEquals(child, target))
            {
                return current.IsFolder ? current : null;
            }

            var nested = FindParentScanFolder(child, target);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private ScanFolderNodeViewModel? ResolveFullscreenFolder()
    {
        if (SelectedScanFolderNode is { IsFolder: true } selectedFolder)
        {
            return selectedFolder;
        }

        if (SelectedScanFolderNode is { IsFile: true } selectedFile)
        {
            return FindParentScanFolder(selectedFile) ?? _currentScanFolder;
        }

        return _currentScanFolder ?? FirstScanFolderNode();
    }

    partial void OnSelectedScanFolderNodeChanged(ScanFolderNodeViewModel? value)
    {
        if (_suppressScanFolderSelection || value is null)
        {
            return;
        }

        if (value.IsFolder)
        {
            _currentScanFolder = value;
            return;
        }

        SelectedScannedFile = value.File;
        _currentScanFolder = FindParentScanFolder(value) ?? _currentScanFolder;
        RefreshLinkHighlights();
    }

    partial void OnSelectedScanFullscreenFolderChanged(ScanFolderNodeViewModel? value)
    {
        if (_suppressScanFullscreenSelection || value is null || !value.IsFolder)
        {
            return;
        }

        // 列表还在处理这次选中时不能清空集合，否则 Avalonia 会按下标越界退出。
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsScanBrowserFullscreen || !ReferenceEquals(SelectedScanFullscreenFolder, value))
            {
                return;
            }

            ShowScanFullscreenFolder(value);
        });
    }

    partial void OnIsScanBrowserFullscreenChanged(bool value) =>
        ScanBrowserFullscreenLabel = value ? "退出全屏" : "全屏";

    private void RestoreScanBrowserLocation()
    {
        if (_currentScanFolder?.Group is { } currentGroup)
        {
            _currentScanFolder = FindScanFolderNode(currentGroup.FolderPath);
        }

        if (IsScanBrowserFullscreen)
        {
            var folder = _currentScanFolder ?? FirstScanFolderNode();
            if (folder is not null)
            {
                ShowScanFullscreenFolder(folder);
                return;
            }
        }

        ShowScanFolderTree();
    }

    [RelayCommand]
    private void OpenScanFolder(ScannedFolderGroupViewModel? group)
    {
        if (group is null)
        {
            return;
        }

        var node = FindScanFolderNode(group.FolderPath);
        if (node is null)
        {
            return;
        }

        _currentScanFolder = node;
        _suppressScanFolderSelection = true;
        SelectedScanFolderNode = node;
        _suppressScanFolderSelection = false;
        if (IsScanBrowserFullscreen)
        {
            ShowScanFullscreenFolder(node);
        }
    }

    [RelayCommand]
    private void CloseScanFolder()
    {
        if (!IsScanBrowserFullscreen)
        {
            return;
        }

        var parent = _currentScanFolder is null ? null : FindParentScanFolder(_currentScanFolder);
        if (parent is null)
        {
            return;
        }

        ShowScanFullscreenFolder(parent);
    }

    [RelayCommand(CanExecute = nameof(CanToggleScanBrowserFullscreen))]
    private void ToggleScanBrowserFullscreen()
    {
        if (IsScanBrowserFullscreen)
        {
            IsScanBrowserFullscreen = false;
            ShowScanFolderTree();
            return;
        }

        var folder = ResolveFullscreenFolder();
        if (folder is null)
        {
            return;
        }

        ShowScanFullscreenFolder(folder);
        IsScanBrowserFullscreen = true;
    }

    private bool CanToggleScanBrowserFullscreen() => ScannedFolderGroups.Count > 0;

    private void ShowScanFullscreenFolder(ScanFolderNodeViewModel folder)
    {
        if (!folder.IsFolder)
        {
            return;
        }

        _currentScanFolder = folder;
        CurrentFolderFiles.Clear();
        ScanFullscreenFolders.Clear();
        SelectedScannedFile = null;
        IsShowingScanFolders = false;
        ScanBrowserTitle = folder.Group?.FolderName ?? folder.DisplayTitle;
        IsShowingScanBack = FindParentScanFolder(folder) is not null;

        if (folder.HasFolderChildren)
        {
            foreach (var child in folder.Children.Where(item => item.IsFolder))
            {
                ScanFullscreenFolders.Add(child);
            }

            IsShowingScanFullscreenFolders = true;
            IsShowingScanFolderFiles = false;
        }
        else
        {
            foreach (var child in folder.Children.Where(item => item.IsFile && item.File is not null))
            {
                CurrentFolderFiles.Add(child.File!);
            }

            IsShowingScanFullscreenFolders = false;
            IsShowingScanFolderFiles = true;
        }

        _suppressScanFolderSelection = true;
        SelectedScanFolderNode = folder;
        _suppressScanFolderSelection = false;
        _suppressScanFullscreenSelection = true;
        SelectedScanFullscreenFolder = null;
        _suppressScanFullscreenSelection = false;
    }

    private void ShowScanFolderTree()
    {
        CurrentFolderFiles.Clear();
        ScanFullscreenFolders.Clear();
        SelectedScannedFile = null;
        IsShowingScanFolders = true;
        IsShowingScanFolderFiles = false;
        IsShowingScanFullscreenFolders = false;
        IsShowingScanBack = false;
        ScanBrowserTitle = "扫描到的文件夹";
        IsScanBrowserFullscreen = false;
    }

    private void ShowScanFolderList() => ShowScanFolderTree();

    private async Task WarmMountedClipCacheAsync()
    {
        var clipPaths = PreviewItems
            .Select(row => row.FullPath)
            .Where(path => ImagePreviewSupport.IsClipFile(path) && File.Exists(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (clipPaths.Count == 0)
        {
            return;
        }

        try
        {
            await Task.Run(() =>
            {
                foreach (var path in clipPaths)
                {
                    _clipPreviewService.EnsureAnimationPlayback(path);
                }
            });
        }
        catch
        {
            // 预热失败不影响挂载和预览，第一次播放时仍会再解码。
        }
    }

    private async Task LoadScannedFileThumbnailsAsync(int version)
    {
        var files = ScannedFiles.ToList();
        foreach (var file in files)
        {
            if (version != _scannedPreviewVersion)
            {
                return;
            }

            string? previewPath;
            try
            {
                previewPath = await Task.Run(() => ResolveScannedFilePreviewPath(file.FullPath));
            }
            catch
            {
                continue;
            }

            if (version != _scannedPreviewVersion)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(previewPath) || !File.Exists(previewPath))
            {
                continue;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (version != _scannedPreviewVersion)
                {
                    return;
                }

                try
                {
                    file.Thumbnail = new Bitmap(previewPath);
                }
                catch
                {
                    file.Thumbnail = null;
                }
            });
        }
    }

    private string? ResolveScannedFilePreviewPath(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
        {
            return null;
        }

        if (ImagePreviewSupport.IsImageFile(fullPath))
        {
            return fullPath;
        }

        if (ImagePreviewSupport.IsClipFile(fullPath))
        {
            return _clipPreviewService.TryRead(fullPath)?.PreviewImagePath;
        }

        return null;
    }

    private void NotifyMountCommandsChanged()
    {
        AddCutCommand.NotifyCanExecuteChanged();
        RemoveSelectedCutCommand.NotifyCanExecuteChanged();
        UnmountSelectedCommand.NotifyCanExecuteChanged();
        MountSelectedUnmountedFileCommand.NotifyCanExecuteChanged();
        RelocateSelectedMountCommand.NotifyCanExecuteChanged();
        SaveSelectedCutEditsCommand.NotifyCanExecuteChanged();
        PickCutSourceFileCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedUnmountedFileChanged(UnmountedFileViewModel? value) =>
        MountSelectedUnmountedFileCommand.NotifyCanExecuteChanged();

    partial void OnSelectedScannedFileChanged(ScannedFileViewModel? value)
    {
        if (value is not null && !value.IsMounted)
        {
            SelectedUnmountedFile = UnmountedFiles.FirstOrDefault(file =>
                string.Equals(file.FullPath, value.FullPath, StringComparison.OrdinalIgnoreCase));
        }

        MountSelectedUnmountedFileCommand.NotifyCanExecuteChanged();
        UnmountSelectedCommand.NotifyCanExecuteChanged();
        _highlightFromFile = value is not null;
        RefreshLinkHighlights();
        if (value is not null)
        {
            _ = PreviewLooseFileAsync(value);
        }
        else
        {
            IsPreviewingScannedFile = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanUnmountSelected))]
    private async Task UnmountSelectedAsync()
    {
        if (_currentCutPlan is null)
        {
            return;
        }

        var path = SelectedScannedFile is { IsMounted: true }
            ? SelectedScannedFile.FullPath
            : SelectedPreviewRow?.FullPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var owners = _currentCutPlan.FindMountOwners(new FilePath(path));
        var selectedCard = SelectedPreviewRow is null ? null : FindCardForRow(SelectedPreviewRow);
        CutCard? card = null;
        if (selectedCard is not null && owners.Any(owner => owner.Id == selectedCard.Id))
        {
            card = selectedCard;
        }
        else if (owners.Count == 1)
        {
            card = owners[0];
        }
        else if (owners.Count > 1)
        {
            StatusMessage = "这份素材挂在多张卡上，请先选中要取消挂载的那张卡。";
            return;
        }

        if (card is null)
        {
            StatusMessage = "找不到这张卡。";
            return;
        }

        var result = _currentCutPlan.Unmount(card.Id, new FilePath(path));
        if (result.IsFailure)
        {
            StatusMessage = result.Error ?? "取消挂载失败。";
            return;
        }

        await PersistCutPlanKeepingPlanAsync();
        ShowCutPlan(_currentCutPlan);
        StatusMessage = _currentCutPlan.FindMountOwners(new FilePath(path)).Count == 0
            ? "已取消挂载。文件仍在磁盘上，并回到未挂载列表。"
            : "已从这张卡取消挂载。文件仍挂在其他卡上。";
    }

    private bool CanUnmountSelected() =>
        _usingCutPlan
        && !IsBusy
        && ((SelectedPreviewRow is not null && !string.IsNullOrWhiteSpace(SelectedPreviewRow.FullPath))
            || SelectedScannedFile is { IsMounted: true });

    [RelayCommand(CanExecute = nameof(CanMountSelectedUnmountedFile))]
    private async Task MountSelectedUnmountedFileAsync()
    {
        var filePath = SelectedScannedFile?.FullPath ?? SelectedUnmountedFile?.FullPath;
        if (_currentCutPlan is null || SelectedPreviewRow is null || string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        var card = FindCardForRow(SelectedPreviewRow);
        if (card is null)
        {
            StatusMessage = "请先选中要挂载的镜头卡。";
            return;
        }

        await TryMountFileOntoCardAsync(card, filePath);
    }

    public async Task MountFileOntoCardAsync(PreviewRowViewModel cardRow, string filePath)
    {
        if (_currentCutPlan is null || string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        var card = FindCardForRow(cardRow);
        if (card is null)
        {
            StatusMessage = "请把文件拖到要挂载的镜头卡上。";
            return;
        }

        await TryMountFileOntoCardAsync(card, filePath);
    }

    private async Task<bool> TryMountFileOntoCardAsync(CutCard card, string filePath)
    {
        if (_currentCutPlan is null || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        var path = new FilePath(filePath);
        if (card.Mounts.Any(mount => string.Equals(mount.FilePath.Value, filePath, StringComparison.OrdinalIgnoreCase)))
        {
            StatusMessage = $"「{Path.GetFileName(filePath)}」已经挂在 {card.CutNumber} 上。";
            return false;
        }

        var identity = await ResolveMountFileIdentityAsync(filePath);
        var assetTypeLabel = identity.AssetTypeLabel;
        var versionTag = identity.VersionTag;
        var owners = _currentCutPlan.FindMountOwners(path);
        Result<CutMount> mounted;
        if (owners.Count == 0)
        {
            mounted = _currentCutPlan.Mount(card.Id, path, assetTypeLabel, versionTag, MountSource.Manual);
        }
        else
        {
            var ownerText = string.Join("、", owners.Select(owner => owner.CutNumber.ToString()));
            var choice = await _windowService.ChooseMountConflictAsync(
                "这份素材已经挂在其他卡上",
                $"「{Path.GetFileName(filePath)}」已经挂在 {ownerText} 上。\n更换挂载会把它从原来的卡上卸下，再挂到 {card.CutNumber}。\n挂到多张卡会让原来的卡继续保留这份素材。");
            if (choice == MountConflictChoice.Cancel)
            {
                StatusMessage = "已取消挂载。";
                return false;
            }

            mounted = choice == MountConflictChoice.Replace
                ? _currentCutPlan.MoveMountToCard(card.Id, path, assetTypeLabel, versionTag, MountSource.Manual)
                : _currentCutPlan.Mount(card.Id, path, assetTypeLabel, versionTag, MountSource.Manual, allowAdditionalCards: true);
        }

        if (mounted.IsFailure)
        {
            StatusMessage = mounted.Error ?? "挂载失败。";
            return false;
        }

        await PersistCutPlanKeepingPlanAsync();
        ShowCutPlan(_currentCutPlan);
        StatusMessage = owners.Count == 0
            ? $"已把「{Path.GetFileName(filePath)}」挂到 {card.CutNumber}。"
            : $"已更新「{Path.GetFileName(filePath)}」的挂载，当前在 {card.CutNumber}。";
        return true;
    }

    private bool CanMountSelectedUnmountedFile() =>
        _usingCutPlan
        && !IsBusy
        && SelectedPreviewRow?.ParsedCut is not null
        && (SelectedUnmountedFile is not null || SelectedScannedFile is not null);

    [RelayCommand(CanExecute = nameof(CanRelocateSelectedMount))]
    private async Task RelocateSelectedMountAsync()
    {
        if (_currentCutPlan is null || SelectedPreviewRow is null || string.IsNullOrWhiteSpace(SelectedPreviewRow.FullPath))
        {
            return;
        }

        var path = await _fileDialogService.OpenAnyFileAsync(
            "重新定位素材文件",
            ["*.clip", "*.png", "*.jpg", "*.jpeg", "*.psd", "*.*"]);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var card = FindCardForRow(SelectedPreviewRow);
        if (card is null)
        {
            StatusMessage = "找不到这张卡。";
            return;
        }

        var relocated = _currentCutPlan.RelocateMount(card.Id, new FilePath(SelectedPreviewRow.FullPath), new FilePath(path));
        if (relocated.IsFailure)
        {
            StatusMessage = relocated.Error ?? "重新定位失败。";
            return;
        }

        await PersistCutPlanKeepingPlanAsync();
        ShowCutPlan(_currentCutPlan);
        StatusMessage = "已重新定位素材。";
    }

    private bool CanRelocateSelectedMount() =>
        _usingCutPlan && !IsBusy && SelectedPreviewRow is not null && !string.IsNullOrWhiteSpace(SelectedPreviewRow.FullPath);

    private CutCard? FindCardForRow(PreviewRowViewModel row)
    {
        if (_currentCutPlan is null)
        {
            return null;
        }

        if (row.CardId != Guid.Empty)
        {
            var byId = _currentCutPlan.Cards.FirstOrDefault(card => card.Id == row.CardId);
            if (byId is not null)
            {
                return byId;
            }
        }

        if (row.ParsedCut is { } cutNumber)
        {
            return _currentCutPlan.FindCard(cutNumber);
        }

        return _currentCutPlan.Cards.FirstOrDefault(card =>
            card.Id == row.AssetId || card.Mounts.Any(mount => mount.Id == row.AssetId));
    }

    private async Task PersistCutPlanKeepingPlanAsync()
    {
        if (_currentCutPlan is null || _saveCutPlanHandler is null)
        {
            return;
        }

        await _saveCutPlanHandler.HandleAsync(_currentCutPlan);
    }

    public bool UsesCutPlanWorkflow => _usingCutPlan;

    public bool UsesLegacyArchiveButtons => !_usingCutPlan;

    private async Task InsertCutPlanAsync()
    {
        if (_currentCutPlan is null || _currentProjectId is null)
        {
            return;
        }

        var operationScene = ResolveOperationScene();
        if (operationScene is null)
        {
            StatusMessage = SceneRequiredMessage;
            return;
        }

        var (episode, scene) = operationScene.Value;
        var sceneLabel = FormatSceneLabel(episode, scene);
        var confirmed = await _windowService.ConfirmAsync(
            "确认插卡",
            $"将在{sceneLabel}的 C{InsertAfterCut:D3} 后新建一张卡，并把本场后面的卡号依次加 1。磁盘上的文件不会改名。是否继续？");
        if (!confirmed)
        {
            StatusMessage = "已取消插卡。";
            return;
        }

        PushEditUndoSnapshot();
        var inserted = _currentCutPlan.InsertCardAfter(episode, scene, InsertAfterCut);
        if (inserted.IsFailure || inserted.Value is null)
        {
            DiscardLatestEditUndoSnapshot();
            StatusMessage = inserted.Error ?? "插卡失败。";
            return;
        }

        await PersistCutPlanKeepingPlanAsync();
        ShowCutPlan(_currentCutPlan);
        SelectHierarchyFor(episode, scene, unrecognized: false);
        RebuildVisiblePreviewItems();
        NotifyShotListScopeChanged();
        SelectedPreviewRow = VisiblePreviewItems.FirstOrDefault(row => row.CardId == inserted.Value.Id)
                             ?? VisiblePreviewItems.FirstOrDefault();
        StatusMessage = $"{sceneLabel}已插入 {inserted.Value.CutNumber}。磁盘文件没有改名。";
    }

    private async Task ReorderCutPlanAsync(int movedCut, int targetIndexInOriginal)
    {
        if (_currentCutPlan is null)
        {
            return;
        }

        var operationScene = ResolveOperationScene();
        if (operationScene is null)
        {
            StatusMessage = SceneRequiredMessage;
            return;
        }

        if (!WouldReorderChange(movedCut, targetIndexInOriginal))
        {
            return;
        }

        var (episode, scene) = operationScene.Value;
        var targetIndex = AdjustReorderTargetIndex(movedCut, targetIndexInOriginal);
        PushEditUndoSnapshot();
        var reordered = _currentCutPlan.ReorderScene(episode, scene, movedCut, targetIndex);
        if (reordered.IsFailure)
        {
            DiscardLatestEditUndoSnapshot();
            StatusMessage = reordered.Error ?? "卡号排序失败。";
            return;
        }

        await PersistCutPlanKeepingPlanAsync();
        ShowCutPlan(_currentCutPlan);
        StatusMessage = $"{FormatSceneLabel(episode, scene)}已按新顺序改卡号。磁盘文件没有改名。";
    }

    private async Task MigrateLegacyDrawingsAsync(CutPlan plan)
    {
        if (_currentProjectId is null)
        {
            return;
        }

        var owner = _currentProjectId.Value.ToString();
        try
        {
            foreach (var card in plan.Cards)
            {
                var newKey = card.Id.ToString();
                var oldKey = card.CutNumber.ToString();
                var existingNew = await _cutDrawingStore.LoadAsync(owner, newKey);
                var existingOld = await _cutDrawingStore.LoadAsync(owner, oldKey);
                if (existingNew is null && existingOld is not null)
                {
                    existingOld.CutKey = newKey;
                    await _cutDrawingStore.SaveAsync(owner, existingOld);
                    await _cutDrawingStore.DeleteAsync(owner, oldKey);
                }
                else if (existingNew is not null && existingOld is not null)
                {
                    await _cutDrawingStore.DeleteAsync(owner, oldKey);
                }
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"旧卡号标注迁移失败：{ex.Message}";
        }
    }

    private void RefreshLinkHighlights()
    {
        var selectedCard = SelectedPreviewRow is null || _currentCutPlan is null
            ? null
            : FindCardForRow(SelectedPreviewRow);
        var selectedFilePath = SelectedScannedFile?.FullPath;
        var linkedFilePaths = selectedCard?.Mounts
            .Select(mount => mount.FilePath.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase)
            ?? [];
        var linkedCardIds = string.IsNullOrWhiteSpace(selectedFilePath) || _currentCutPlan is null
            ? []
            : _currentCutPlan.FindMountOwners(new FilePath(selectedFilePath))
                .Select(card => card.Id)
                .ToHashSet();

        foreach (var row in PreviewItems)
        {
            row.SetVisualState(
                isSelected: ReferenceEquals(row, SelectedPreviewRow),
                isLinked: _highlightFromFile && linkedCardIds.Contains(row.CardId),
                isDropTarget: row.IsDropTarget);
        }

        foreach (var file in ScannedFiles)
        {
            file.IsSelected = !string.IsNullOrWhiteSpace(selectedFilePath)
                && string.Equals(file.FullPath, selectedFilePath, StringComparison.OrdinalIgnoreCase);
            file.IsLinkHighlighted = _highlightFromFile
                ? file.IsSelected && file.IsMounted
                : linkedFilePaths.Contains(file.FullPath);
        }

        foreach (var node in EnumerateScanFolderNodes(ScanFolderRoots))
        {
            node.RefreshHighlightBrush();
        }
    }

    private static IEnumerable<ScanFolderNodeViewModel> EnumerateScanFolderNodes(
        IEnumerable<ScanFolderNodeViewModel> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in EnumerateScanFolderNodes(node.Children))
            {
                yield return child;
            }
        }
    }

    private void RefreshSelectedCardMounts()
    {
        SelectedCardMounts.Clear();
        if (!_usingCutPlan || _currentCutPlan is null || SelectedPreviewRow is null)
        {
            return;
        }

        var card = FindCardForRow(SelectedPreviewRow);
        if (card is null)
        {
            return;
        }

        foreach (var mount in card.Mounts)
        {
            SelectedCardMounts.Add(new CardMountItemViewModel(
                mount.Id,
                Path.GetFileName(mount.FilePath.Value),
                string.IsNullOrWhiteSpace(mount.AssetTypeLabel) ? "未分类" : mount.AssetTypeLabel,
                mount.VersionTag?.Value ?? "—",
                mount.IsAdopted));
        }
    }

    [RelayCommand(CanExecute = nameof(CanAdoptSelectedMount))]
    private async Task AdoptSelectedMountAsync(CardMountItemViewModel? item)
    {
        if (_currentCutPlan is null || SelectedPreviewRow is null || item is null)
        {
            return;
        }

        var card = FindCardForRow(SelectedPreviewRow);
        if (card is null)
        {
            StatusMessage = "请先选中要标记采用的镜头卡。";
            return;
        }

        PushEditUndoSnapshot();
        var adopted = _currentCutPlan.AdoptMount(card.Id, item.MountId);
        if (adopted.IsFailure)
        {
            DiscardLatestEditUndoSnapshot();
            StatusMessage = adopted.Error ?? "标记采用失败。";
            return;
        }

        await PersistCutPlanKeepingPlanAsync();
        ShowCutPlan(_currentCutPlan);
        StatusMessage = $"已把「{item.FileName}」标为 {card.CutNumber} 的采用版本。";
    }

    private bool CanAdoptSelectedMount(CardMountItemViewModel? item) =>
        _usingCutPlan && !IsBusy && SelectedPreviewRow is not null && item is { CanAdopt: true };
}
