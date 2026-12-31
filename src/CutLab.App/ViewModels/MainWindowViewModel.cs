namespace CutLab.App.ViewModels;

using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CutLab.App.Services;
using CutLab.Application.Common;
using CutLab.Application.Common.Interfaces;
using CutLab.Application.Operations.BatchAutoNumberUnrecognized;
using CutLab.Application.Operations.ExecuteArchive;
using CutLab.Application.Operations.ExecuteRename;
using CutLab.Application.Operations.InsertCut;
using CutLab.Application.Operations.ReorderCuts;
using CutLab.Application.Operations.UndoLastOperation;
using CutLab.Application.Operations.IncompleteBatch;
using CutLab.Application.Operations.ListOperationHistory;
using CutLab.Application.Projects.GetProject;
using CutLab.Application.Projects.ProjectConfig;
using CutLab.Application.Projects.CreateProject;
using CutLab.Application.Projects.ListRecentProjects;
using CutLab.Application.Projects.ProjectFolder;
using CutLab.Application.Reporting.ExportCutList;
using CutLab.Application.Reporting.ExportProgressReport;
using CutLab.Application.Reporting.GeneratePreviewVideo;
using CutLab.Application.Reporting.ExportMissingCuts;
using CutLab.Application.Reporting.AnalyzeFrameSequences;
using CutLab.Application.Reporting.ExportFrameSequenceIssues;
using CutLab.Application.Reporting.CutPlanReport;
using CutLab.Application.Reporting.GetMissingCutsFromSession;
using CutLab.Application.Projects.DeleteProject;
using CutLab.Application.CutPlans;
using CutLab.Application.Scanning.GetScanPreview;
using CutLab.Application.Scanning.ScanFolder;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.Operations;
using CutLab.Domain.Services;
using CutLab.Domain.ValueObjects;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Controls;
using Avalonia.Threading;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly IFileDialogService _fileDialogService;
    private readonly IWindowService _windowService;
    private readonly ListRecentProjectsHandler _listRecentProjectsHandler;
    private readonly CreateProjectHandler _createProjectHandler;
    private readonly CreateProjectFolderHandler? _createProjectFolderHandler;
    private readonly ImportProjectAssetsHandler? _importProjectAssetsHandler;
    private readonly IProjectFolderStore? _projectFolderStore;
    private readonly ScanFolderHandler _scanFolderHandler;
    private readonly GetScanPreviewHandler _getScanPreviewHandler;
    private readonly ExecuteRenameHandler _executeRenameHandler;
    private readonly ExecuteArchiveHandler _executeArchiveHandler;
    private readonly ExportCutListHandler _exportCutListHandler;
    private readonly GetMissingCutsFromSessionHandler _getMissingCutsFromSessionHandler;
    private readonly GetMissingCutsFromCutPlanHandler? _getMissingCutsFromCutPlanHandler;
    private readonly UndoLastOperationHandler _undoLastOperationHandler;
    private readonly InspectIncompleteBatchesHandler? _inspectIncompleteBatchesHandler;
    private readonly RecoverIncompleteBatchHandler? _recoverIncompleteBatchHandler;
    private readonly InsertCutHandler _insertCutHandler;
    private readonly BatchAutoNumberUnrecognizedHandler _batchAutoNumberHandler;
    private readonly ReorderCutsHandler _reorderCutsHandler;
    private readonly GeneratePreviewVideoHandler _generatePreviewVideoHandler;
    private readonly ExportProgressReportHandler _exportProgressReportHandler;
    private readonly GetProjectHandler _getProjectHandler;
    private readonly ExportProjectConfigHandler _exportProjectConfigHandler;
    private readonly ImportProjectConfigHandler _importProjectConfigHandler;
    private readonly ExportMissingCutsHandler _exportMissingCutsHandler;
    private readonly AnalyzeFrameSequencesFromSessionHandler _analyzeFrameSequencesHandler;
    private readonly ExportFrameSequenceIssuesHandler _exportFrameSequenceIssuesHandler;
    private readonly DeleteProjectHandler _deleteProjectHandler;
    private readonly ListOperationHistoryHandler _listOperationHistoryHandler;
    private readonly IPreviewVideoGenerator _previewVideoGenerator;
    private readonly IClipPreviewService _clipPreviewService;
    private readonly ICutDrawingStore _cutDrawingStore;
    private readonly IUserPreferencesStore _userPreferencesStore;
    private readonly ICutCatalogStore _cutCatalogStore;
    private readonly IRecognitionService? _recognitionService;
    private readonly IAnimationProjectRepository? _animationProjectRepository;

    private ProjectId? _currentProjectId;
    private Guid? _currentSessionId;
    private string? _sessionSourcePath;
    private bool _sessionRecursive;
    private long _projectSelectionVersion;
    private int _previewLoadVersion;
    private bool _suppressProjectSelectionChange;
    private readonly HashSet<int> _missingCutNumbers = [];

    public MainWindowViewModel(
        IFileDialogService fileDialogService,
        IWindowService windowService,
        ListRecentProjectsHandler listRecentProjectsHandler,
        CreateProjectHandler createProjectHandler,
        ScanFolderHandler scanFolderHandler,
        GetScanPreviewHandler getScanPreviewHandler,
        ExecuteRenameHandler executeRenameHandler,
        ExecuteArchiveHandler executeArchiveHandler,
        ExportCutListHandler exportCutListHandler,
        GetMissingCutsFromSessionHandler getMissingCutsFromSessionHandler,
        UndoLastOperationHandler undoLastOperationHandler,
        InsertCutHandler insertCutHandler,
        BatchAutoNumberUnrecognizedHandler batchAutoNumberHandler,
        ReorderCutsHandler reorderCutsHandler,
        GeneratePreviewVideoHandler generatePreviewVideoHandler,
        ExportProgressReportHandler exportProgressReportHandler,
        GetProjectHandler getProjectHandler,
        ExportProjectConfigHandler exportProjectConfigHandler,
        ImportProjectConfigHandler importProjectConfigHandler,
        ExportMissingCutsHandler exportMissingCutsHandler,
        AnalyzeFrameSequencesFromSessionHandler analyzeFrameSequencesHandler,
        ExportFrameSequenceIssuesHandler exportFrameSequenceIssuesHandler,
        DeleteProjectHandler deleteProjectHandler,
        ListOperationHistoryHandler listOperationHistoryHandler,
        IPreviewVideoGenerator previewVideoGenerator,
        IClipPreviewService clipPreviewService,
        ICutDrawingStore cutDrawingStore,
        IUserPreferencesStore userPreferencesStore,
        ICutCatalogStore cutCatalogStore,
        LoadCutPlanHandler? loadCutPlanHandler = null,
        MigrateCutPlanHandler? migrateCutPlanHandler = null,
        SaveCutPlanHandler? saveCutPlanHandler = null,
        ApplyScanToCutPlanHandler? applyScanToCutPlanHandler = null,
        FollowMovedFilesHandler? followMovedFilesHandler = null,
        GetMissingCutsFromCutPlanHandler? getMissingCutsFromCutPlanHandler = null,
        CreateProjectFolderHandler? createProjectFolderHandler = null,
        ImportProjectAssetsHandler? importProjectAssetsHandler = null,
        IProjectFolderStore? projectFolderStore = null,
        InspectIncompleteBatchesHandler? inspectIncompleteBatchesHandler = null,
        RecoverIncompleteBatchHandler? recoverIncompleteBatchHandler = null,
        IRecognitionService? recognitionService = null,
        IAnimationProjectRepository? animationProjectRepository = null)
    {
        _fileDialogService = fileDialogService;
        _windowService = windowService;
        _listRecentProjectsHandler = listRecentProjectsHandler;
        _createProjectHandler = createProjectHandler;
        _createProjectFolderHandler = createProjectFolderHandler;
        _importProjectAssetsHandler = importProjectAssetsHandler;
        _projectFolderStore = projectFolderStore;
        _scanFolderHandler = scanFolderHandler;
        _getScanPreviewHandler = getScanPreviewHandler;
        _executeRenameHandler = executeRenameHandler;
        _executeArchiveHandler = executeArchiveHandler;
        _exportCutListHandler = exportCutListHandler;
        _getMissingCutsFromSessionHandler = getMissingCutsFromSessionHandler;
        _undoLastOperationHandler = undoLastOperationHandler;
        _insertCutHandler = insertCutHandler;
        _batchAutoNumberHandler = batchAutoNumberHandler;
        _reorderCutsHandler = reorderCutsHandler;
        _generatePreviewVideoHandler = generatePreviewVideoHandler;
        _exportProgressReportHandler = exportProgressReportHandler;
        _getProjectHandler = getProjectHandler;
        _exportProjectConfigHandler = exportProjectConfigHandler;
        _importProjectConfigHandler = importProjectConfigHandler;
        _exportMissingCutsHandler = exportMissingCutsHandler;
        _analyzeFrameSequencesHandler = analyzeFrameSequencesHandler;
        _exportFrameSequenceIssuesHandler = exportFrameSequenceIssuesHandler;
        _deleteProjectHandler = deleteProjectHandler;
        _listOperationHistoryHandler = listOperationHistoryHandler;
        _previewVideoGenerator = previewVideoGenerator;
        _clipPreviewService = clipPreviewService;
        _cutDrawingStore = cutDrawingStore;
        _userPreferencesStore = userPreferencesStore;
        _cutCatalogStore = cutCatalogStore;
        _loadCutPlanHandler = loadCutPlanHandler;
        _migrateCutPlanHandler = migrateCutPlanHandler;
        _saveCutPlanHandler = saveCutPlanHandler;
        _applyScanToCutPlanHandler = applyScanToCutPlanHandler;
        _followMovedFilesHandler = followMovedFilesHandler;
        _getMissingCutsFromCutPlanHandler = getMissingCutsFromCutPlanHandler;
        _inspectIncompleteBatchesHandler = inspectIncompleteBatchesHandler;
        _recoverIncompleteBatchHandler = recoverIncompleteBatchHandler;
        _recognitionService = recognitionService;
        _animationProjectRepository = animationProjectRepository;

        var columnPreferences = _userPreferencesStore.Load();
        _shotColCutWidth = new GridLength(Math.Max(48, columnPreferences.ShotColCutWidth));
        _shotColSourceWidth = new GridLength(Math.Max(64, columnPreferences.ShotColSourceWidth));
        _shotColTargetWidth = new GridLength(Math.Max(64, columnPreferences.ShotColTargetWidth));
        _shotColStatusWidth = new GridLength(Math.Max(48, columnPreferences.ShotColStatusWidth));
        SelectedConflictStrategy = ConflictStrategyOption.All
            .FirstOrDefault(option => (int)option.Strategy == columnPreferences.ConflictResolutionStrategy)
            ?? ConflictStrategyOption.All[0];

        PreviewItems = [];
        PreviewItems.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ShotListTitle));
        RecentProjects = [];
        CutGallery = [];
        OperationHistoryItems = [];
        MissingCutItems = [];
        InitializeCatalogUi();
        _ = InitializeAsync();
    }

    public IReadOnlyList<ConflictStrategyOption> ConflictStrategyOptions { get; } = ConflictStrategyOption.All;

    public string Title { get; } = "CutLab";

    public string Subtitle { get; } = "多项目 · 重命名 · 插卡 · 归档 · 进度台账 · 预览";

    [ObservableProperty]
    private string _sourcePath = string.Empty;

    [ObservableProperty]
    private string _versionTagFilter = string.Empty;

    [ObservableProperty]
    private int _insertAfterCut = 1;

    [ObservableProperty]
    private int _missingCutFrom;

    [ObservableProperty]
    private int _missingCutTo;

    [ObservableProperty]
    private AssetType _insertAssetType = AssetType.Keyframe;

    [ObservableProperty]
    private bool _insertUnrecognizedOnly = true;

    [ObservableProperty]
    private string _statusMessage = "请选择文件夹并扫描。";

    [ObservableProperty]
    private string _missingCutsSummary = string.Empty;

    [ObservableProperty]
    private string _frameSequenceSummary = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _scanRecursive;

    [ObservableProperty]
    private bool _isFolderProject;

    public bool UsesScanWorkflow => !IsFolderProject;

    [ObservableProperty]
    private bool _dryRunOnly;

    [ObservableProperty]
    private ConflictStrategyOption? _selectedConflictStrategy;

    [ObservableProperty]
    private bool _showOperationProgress;

    [ObservableProperty]
    private double _operationProgressValue;

    [ObservableProperty]
    private double _operationProgressMaximum;

    [ObservableProperty]
    private string _operationProgressText = string.Empty;

    [ObservableProperty]
    private int _undoableCount;

    public bool HasUndoableOperations => UndoableCount > 0;

    partial void OnUndoableCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasUndoableOperations));
        UndoCommand.NotifyCanExecuteChanged();
    }

    [ObservableProperty]
    private ProjectListItemViewModel? _selectedProject;

    [ObservableProperty]
    private PreviewRowViewModel? _selectedPreviewRow;

    [ObservableProperty]
    private Bitmap? _previewImage;

    partial void OnPreviewImageChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(HasPreviewImage));
        ToggleDrawModeCommand.NotifyCanExecuteChanged();
    }

    [ObservableProperty]
    private string _previewCaption = "选择左侧列表中的文件以预览。";

    [ObservableProperty]
    private string _galleryHint = string.Empty;

    [ObservableProperty]
    private bool _showGalleryHint;

    [ObservableProperty]
    private bool _isReorderDragging;

    [ObservableProperty]
    private string _reorderDragHint = string.Empty;

    [ObservableProperty]
    private GridLength _shotColCutWidth = new(90);

    [ObservableProperty]
    private GridLength _shotColSourceWidth = new(200);

    [ObservableProperty]
    private GridLength _shotColTargetWidth = new(200);

    [ObservableProperty]
    private GridLength _shotColStatusWidth = new(80);

    public void PersistColumnWidths()
    {
        var preferences = _userPreferencesStore.Load();
        preferences.ShotColCutWidth = ShotColCutWidth.Value;
        preferences.ShotColSourceWidth = ShotColSourceWidth.Value;
        preferences.ShotColTargetWidth = ShotColTargetWidth.Value;
        preferences.ShotColStatusWidth = ShotColStatusWidth.Value;
        _userPreferencesStore.Save(preferences);
    }

    partial void OnShotColCutWidthChanged(GridLength value) => PersistColumnWidths();

    partial void OnShotColSourceWidthChanged(GridLength value) => PersistColumnWidths();

    partial void OnShotColTargetWidthChanged(GridLength value) => PersistColumnWidths();

    partial void OnShotColStatusWidthChanged(GridLength value) => PersistColumnWidths();

    partial void OnSelectedConflictStrategyChanged(ConflictStrategyOption? value) => PersistUserPreferences();

    private ConflictResolutionStrategy CurrentConflictStrategy =>
        SelectedConflictStrategy?.Strategy ?? ConflictResolutionStrategy.Fail;

    private void PersistUserPreferences()
    {
        var preferences = _userPreferencesStore.Load();
        preferences.ShotColCutWidth = ShotColCutWidth.Value;
        preferences.ShotColSourceWidth = ShotColSourceWidth.Value;
        preferences.ShotColTargetWidth = ShotColTargetWidth.Value;
        preferences.ShotColStatusWidth = ShotColStatusWidth.Value;
        preferences.ConflictResolutionStrategy = (int)CurrentConflictStrategy;
        _userPreferencesStore.Save(preferences);
    }

    public ObservableCollection<PreviewRowViewModel> PreviewItems { get; }

    public ObservableCollection<ProjectListItemViewModel> RecentProjects { get; }

    public ObservableCollection<CutGalleryItemViewModel> CutGallery { get; }

    public ObservableCollection<OperationHistoryItemViewModel> OperationHistoryItems { get; }

    public ObservableCollection<MissingCutItemViewModel> MissingCutItems { get; }

    public bool HasMissingCutItems => MissingCutItems.Count > 0;

    public string ShotListTitle =>
        VisiblePreviewItems.Count == 0 && PreviewItems.Count == 0
            ? "镜头清单"
            : $"镜头清单（显示 {VisiblePreviewItems.Count} / 共 {PreviewItems.Count}）· 左侧选集合场管理";

    public async Task ReorderCutAsync(int movedCut, int targetIndexInOriginal)
    {
        if (_currentProjectId is null || IsBusy)
        {
            return;
        }

        if (_usingCutPlan && _currentCutPlan is not null)
        {
            await ReorderCutPlanAsync(movedCut, targetIndexInOriginal);
            return;
        }

        if (_currentSessionId is null)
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
        var targetIndex = AdjustReorderTargetIndex(movedCut, targetIndexInOriginal);
        if (!WouldReorderChange(movedCut, targetIndexInOriginal))
        {
            return;
        }

        var sceneLabel = FormatSceneLabel(episode, scene);
        await RunOperationAsync(
            DryRunOnly ? $"正在预览{sceneLabel}卡号重排 C{movedCut:D3}..." : $"正在调整{sceneLabel}卡号 C{movedCut:D3}...",
            async progress =>
        {
            var preview = await _reorderCutsHandler.HandleAsync(new ReorderCutsCommand(
                _currentProjectId.Value,
                _currentSessionId.Value,
                episode,
                scene,
                movedCut,
                targetIndex,
                DryRun: true,
                ConflictStrategy: CurrentConflictStrategy));

            if (preview.IsFailure || preview.Value is null)
            {
                return preview.Error ?? "卡号重排预览失败。";
            }

            ApplyRenamePlanToRows(preview.Value.Items);

            if (preview.Value.ReadyCount == 0)
            {
                return "卡号顺序未发生变化。";
            }

            if (DryRunOnly)
            {
                return $"{sceneLabel}卡号重排预览：将重命名 {preview.Value.ReadyCount} 个文件。（仅预览模式）";
            }

            var confirmed = await _windowService.ConfirmAsync(
                "确认卡号重排",
                $"将按新顺序重命名{sceneLabel}的 {preview.Value.ReadyCount} 个文件，其他场不受影响，是否继续？");
            if (!confirmed)
            {
                return "已取消卡号重排。";
            }

            var result = await _reorderCutsHandler.HandleAsync(
                new ReorderCutsCommand(
                    _currentProjectId.Value,
                    _currentSessionId.Value,
                    episode,
                    scene,
                    movedCut,
                    targetIndex,
                    DryRun: false,
                    ConflictStrategy: CurrentConflictStrategy),
                progress);

            if (result.IsFailure || result.Value is null)
            {
                return result.Error ?? "卡号重排失败。";
            }

            await FollowLatestFileMovesAsync(reverse: false);
            await RescanAsync();
            return $"{sceneLabel}卡号重排完成：重命名 {result.Value.RenamedCount} 个文件。";
        });
    }

    public int GetTargetIndexForCut(int targetCut)
    {
        var orderedCuts = GetOrderedCuts().ToList();
        var index = orderedCuts.IndexOf(targetCut);
        return index < 0 ? orderedCuts.Count : index;
    }

    public int AdjustReorderTargetIndex(int movedCut, int targetIndexInOriginal)
    {
        var orderedCuts = GetOrderedCuts().ToList();
        var fromIndex = orderedCuts.IndexOf(movedCut);
        if (fromIndex < 0)
        {
            return targetIndexInOriginal;
        }

        return fromIndex < targetIndexInOriginal
            ? targetIndexInOriginal - 1
            : targetIndexInOriginal;
    }

    public bool WouldReorderChange(int movedCut, int targetIndexInOriginal)
    {
        var original = GetOrderedCuts();
        var orderedCuts = original.ToList();
        var fromIndex = orderedCuts.IndexOf(movedCut);
        if (fromIndex < 0)
        {
            return false;
        }

        var targetIndex = AdjustReorderTargetIndex(movedCut, targetIndexInOriginal);
        orderedCuts.RemoveAt(fromIndex);
        targetIndex = Math.Clamp(targetIndex, 0, orderedCuts.Count);
        orderedCuts.Insert(targetIndex, movedCut);
        return !orderedCuts.SequenceEqual(original);
    }

    public string BuildReorderDragHint(int movedCut, int targetIndexInOriginal, bool insertAfter, int? anchorCut)
    {
        if (ResolveOperationScene() is null)
        {
            return "请先在左侧选择一个场，再拖动调整卡号";
        }

        var original = GetOrderedCuts();
        if (original.Count == 0 || !original.Contains(movedCut))
        {
            return string.Empty;
        }

        if (!WouldReorderChange(movedCut, targetIndexInOriginal))
        {
            return "松开后顺序不变";
        }

        var orderedCuts = original.ToList();
        var fromIndex = orderedCuts.IndexOf(movedCut);
        var targetIndex = AdjustReorderTargetIndex(movedCut, targetIndexInOriginal);
        orderedCuts.RemoveAt(fromIndex);
        targetIndex = Math.Clamp(targetIndex, 0, orderedCuts.Count);
        orderedCuts.Insert(targetIndex, movedCut);

        var startCut = original.Min();
        var newCutNumber = startCut + targetIndex;
        var positionText = anchorCut is int cut
            ? insertAfter
                ? $"插入到 C{cut:D3} 之后"
                : $"插入到 C{cut:D3} 之前"
            : "移动到末尾";

        return $"松开应用：C{movedCut:D3} → C{newCutNumber:D3}（{positionText}）";
    }

    public void UpdateReorderDragPreview(int movedCut, int targetIndexInOriginal, bool insertAfter, int? anchorCut)
    {
        IsReorderDragging = true;
        ReorderDragHint = BuildReorderDragHint(movedCut, targetIndexInOriginal, insertAfter, anchorCut);
    }

    public void ClearReorderDragPreview()
    {
        IsReorderDragging = false;
        ReorderDragHint = string.Empty;
    }

    private const string SceneRequiredMessage = "项目包含多个场，请先在左侧选择要操作的场。";

    // 镜头卡流程按本场全部卡排序，空卡也算进去；旧流程仍只看本场有文件的行。
    private IReadOnlyList<int> GetOrderedCuts()
    {
        if (ResolveOperationScene() is not { } operationScene)
        {
            return [];
        }

        if (_usingCutPlan && _currentCutPlan is not null)
        {
            return _currentCutPlan.Cards
                .Where(card => card.CutNumber.Episode == operationScene.Episode
                               && card.CutNumber.Scene == operationScene.Scene)
                .Select(card => card.CutNumber.Cut)
                .Distinct()
                .OrderBy(cut => cut)
                .ToList();
        }

        return PreviewItems
            .Where(row => IsSceneFileRow(row, operationScene.Episode, operationScene.Scene))
            .Select(row => row.ParsedCut!.Value.Cut)
            .Distinct()
            .OrderBy(cut => cut)
            .ToList();
    }

    private (int Episode, int Scene)? ResolveOperationScene()
    {
        if (SelectedHierarchyNode is { Kind: HierarchyNodeKind.Scene, Episode: int episode, Scene: int scene })
        {
            return (episode, scene);
        }

        var scenes = (_usingCutPlan && _currentCutPlan is not null
                ? _currentCutPlan.Cards.Select(card => (card.CutNumber.Episode, card.CutNumber.Scene))
                : PreviewItems
                    .Where(row => row.ParsedCut is not null && !row.IsPlaceholder && !string.IsNullOrWhiteSpace(row.FullPath))
                    .Select(row => (row.ParsedCut!.Value.Episode, row.ParsedCut!.Value.Scene)))
            .Distinct()
            .Take(2)
            .ToList();
        return scenes.Count == 1 ? scenes[0] : null;
    }

    private static bool IsSceneFileRow(PreviewRowViewModel row, int episode, int scene) =>
        row.ParsedCut is { } cut
        && cut.Episode == episode
        && cut.Scene == scene
        && !row.IsPlaceholder
        && !string.IsNullOrWhiteSpace(row.FullPath);

    private static string FormatSceneLabel(int episode, int scene) => $"第 {episode} 集第 {scene} 场";

    // 预览只替换计划涉及的行，其他场的行、备注和手动修改保持原样。
    private void ApplyRenamePlanToRows(IReadOnlyList<RenamePlanItem> items)
    {
        var catalogBeforePreview = PreviewItems.ToList();
        var planByPath = items
            .GroupBy(item => item.SourcePath.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        _suppressVisibleRebuild = true;
        try
        {
            for (var index = 0; index < PreviewItems.Count; index++)
            {
                var row = PreviewItems[index];
                if (!string.IsNullOrWhiteSpace(row.FullPath)
                    && planByPath.Remove(row.FullPath, out var item))
                {
                    PreviewItems[index] = PreviewRowViewModel.FromRename(item);
                }
            }

            foreach (var item in planByPath.Values)
            {
                PreviewItems.Add(PreviewRowViewModel.FromRename(item));
            }
        }
        finally
        {
            _suppressVisibleRebuild = false;
        }

        ReattachCatalogIdentity(catalogBeforePreview);
    }

    public AssetType[] AvailableAssetTypes { get; } = Enum.GetValues<AssetType>();

    [RelayCommand(CanExecute = nameof(CanManageProjects))]
    private async Task RefreshProjectsAsync()
    {
        await RefreshRecentProjectsAsync();
        StatusMessage = $"已刷新项目列表（{RecentProjects.Count} 个）。";
    }

    [RelayCommand(CanExecute = nameof(CanManageProjects))]
    private async Task NewProjectAsync()
    {
        var dialogResult = await _windowService.ShowNewProjectAsync();
        if (dialogResult is null)
        {
            return;
        }

        if (_createProjectFolderHandler is null)
        {
            StatusMessage = "当前无法新建项目文件夹。";
            return;
        }

        try
        {
            IsBusy = true;
            var result = await _createProjectFolderHandler.HandleAsync(dialogResult.Command);

            if (result.IsFailure || result.Value is null)
            {
                StatusMessage = result.Error ?? "新建项目失败。";
                return;
            }

            ResetProjectSelection(result.Value.ProjectId);
            UpdateFolderProjectMode();
            ScanRecursive = true;
            _catalogSourcePath = result.Value.AssetsPath;
            SourcePath = result.Value.AssetsPath;
            if (CanUseCutPlan)
            {
                var created = CutPlan.Create(result.Value.ProjectId);
                created.SetSourcePath(result.Value.AssetsPath);
                created.ReleaseAllMountsForManualWorkflow();
                _currentCutPlan = created;
                _usingCutPlan = true;
                OnPropertyChanged(nameof(UsesCutPlanWorkflow));
                OnPropertyChanged(nameof(UsesLegacyArchiveButtons));
                OnPropertyChanged(nameof(InsertCutButtonText));
            }

            PersistCurrentCatalog();

            await RefreshRecentProjectsAsync();
            StatusMessage = $"已新建项目：{dialogResult.Command.Name}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"新建项目出错：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            NotifyCommandsChanged();
        }

        if (IsFolderProject)
        {
            await ListFolderProjectAssetsAsync();
        }
    }

    [RelayCommand]
    private void SelectGalleryCut(string? cutId)
    {
        if (string.IsNullOrWhiteSpace(cutId))
        {
            return;
        }

        SelectedPreviewRow = PreviewItems.FirstOrDefault(row => row.CutId == cutId && row.IsImage)
                           ?? PreviewItems.FirstOrDefault(row => row.CutId == cutId);
    }

    [RelayCommand(CanExecute = nameof(CanManageFolderAssets))]
    private async Task ImportProjectFilesAsync()
    {
        var files = await _fileDialogService.PickFilesAsync(
            "导入素材文件",
            ["*.clip", "*.png", "*.jpg", "*.jpeg", "*.psd", "*.pdf", "*.webp", "*.bmp", "*.tif", "*.tiff", "*.*"]);
        await ImportProjectSourcesAsync(files);
    }

    [RelayCommand(CanExecute = nameof(CanManageFolderAssets))]
    private async Task ImportProjectFolderAsync()
    {
        var folder = await _fileDialogService.PickFolderAsync("选择要导入的文件夹");
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        await ImportProjectSourcesAsync([folder]);
    }

    [RelayCommand(CanExecute = nameof(CanManageFolderAssets))]
    private async Task RefreshFolderAssetsAsync()
    {
        await ListFolderProjectAssetsAsync();
    }

    public async Task RefreshFolderProjectAssetsIfIdleAsync()
    {
        if (!IsFolderProject || IsBusy)
        {
            return;
        }

        await ListFolderProjectAssetsAsync();
    }

    [RelayCommand(CanExecute = nameof(CanPickFolder))]
    private async Task PickFolderAsync()
    {
        var folder = await _fileDialogService.PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(folder))
        {
            SourcePath = folder;
        }
    }

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync()
    {
        if (string.IsNullOrWhiteSpace(SourcePath) || !Directory.Exists(SourcePath))
        {
            StatusMessage = "请先输入有效的文件夹路径。";
            return;
        }

        var scanPath = SourcePath;
        var scanRecursive = ScanRecursive;

        try
        {
            IsBusy = true;
            InvalidateScanSession();
            StatusMessage = "正在扫描...";
            MissingCutsSummary = string.Empty;
            FrameSequenceSummary = string.Empty;

            var projectId = await EnsureProjectAsync();
            if (projectId is null)
            {
                StatusMessage = "项目创建失败。";
                return;
            }

            var version = _projectSelectionVersion;
            var scanResult = await _scanFolderHandler.HandleAsync(
                new ScanFolderCommand(projectId.Value, scanPath, scanRecursive));

            if (scanResult.IsFailure || scanResult.Value is null)
            {
                StatusMessage = scanResult.Error ?? "扫描失败。";
                return;
            }

            if (version != _projectSelectionVersion
                || SourcePath != scanPath
                || ScanRecursive != scanRecursive)
            {
                StatusMessage = "扫描期间项目或素材目录已变化，本次结果已作废，请重新扫描。";
                return;
            }

            _currentProjectId = projectId;
            _currentSessionId = scanResult.Value.SessionId;
            _sessionSourcePath = scanPath;
            _sessionRecursive = scanRecursive;
            _catalogSourcePath = scanPath;

            await RefreshRecentProjectsAsync();
            if (CanUseCutPlan && !_usingCutPlan)
            {
                await LoadCutPlanForCurrentProjectAsync();
            }

            await LoadRenamePreviewAsync();
            await LoadMissingCutsAsync();

            _versionFilterApplied = false;
            if (IsFolderProject)
            {
                StatusMessage =
                    $"已列出 Assets 中的素材：{scanResult.Value.TotalFiles} 个文件，" +
                    $"识别 {scanResult.Value.RecognizedCount}，" +
                    $"未识别 {scanResult.Value.UnrecognizedCount}。";
            }
            else
            {
                var recursiveHint = ScanRecursive ? "（含子目录）" : string.Empty;
                StatusMessage =
                    $"扫描完成{recursiveHint}：{scanResult.Value.TotalFiles} 个文件，" +
                    $"识别 {scanResult.Value.RecognizedCount}，" +
                    $"未识别 {scanResult.Value.UnrecognizedCount}。";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"扫描出错：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            NotifyCommandsChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenSettings))]
    private async Task OpenSettingsAsync()
    {
        var projectId = await EnsureProjectAsync();
        if (projectId is null)
        {
            StatusMessage = "请先创建或加载项目。";
            return;
        }

        _currentProjectId = projectId;
        var saved = await _windowService.ShowProjectSettingsAsync(projectId.Value);
        if (!saved)
        {
            StatusMessage = "项目设置未更改。";
            return;
        }

        var hadSession = _currentSessionId is not null;
        InvalidateScanSession();
        StatusMessage = hadSession
            ? "项目设置已保存。命名和识别规则可能已变化，请重新扫描后再执行重命名或归档。"
            : "项目设置已保存。";
    }

    [RelayCommand(CanExecute = nameof(CanManageProjectConfig))]
    private async Task ExportProjectConfigAsync()
    {
        var projectId = await EnsureProjectAsync();
        if (projectId is null)
        {
            StatusMessage = "请先创建或加载项目。";
            return;
        }

        _currentProjectId = projectId;
        var project = await _getProjectHandler.HandleAsync(new GetProjectQuery(projectId.Value));
        var suggestedName = project.IsSuccess && project.Value is not null
            ? $"{SanitizeFileName(project.Value.Name)}.cutlab.json"
            : "CutLab-Project.cutlab.json";

        var outputPath = await _fileDialogService.SaveProjectConfigFileAsync(suggestedName);
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return;
        }

        try
        {
            IsBusy = true;
            StatusMessage = "正在导出项目配置...";

            var result = await _exportProjectConfigHandler.HandleAsync(new ExportProjectConfigCommand(
                projectId.Value,
                outputPath,
                IncludeRootPath: true));

            StatusMessage = result.IsSuccess
                ? $"已导出项目配置：{outputPath}"
                : result.Error ?? "导出项目配置失败。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"导出项目配置出错：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            NotifyCommandsChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanImportProjectConfig))]
    private async Task ImportProjectConfigAsync()
    {
        var inputPath = await _fileDialogService.OpenProjectConfigFileAsync();
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return;
        }

        try
        {
            IsBusy = true;
            StatusMessage = "正在导入项目配置...";

            var fallbackRoot = string.IsNullOrWhiteSpace(SourcePath)
                ? null
                : Path.GetDirectoryName(SourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                  ?? SourcePath;

            var result = await _importProjectConfigHandler.HandleAsync(new ImportProjectConfigCommand(
                inputPath,
                _currentProjectId,
                fallbackRoot));

            if (result.IsFailure || result.Value is null)
            {
                StatusMessage = result.Error ?? "导入项目配置失败。";
                return;
            }

            var typedSourcePath = SourcePath;
            ResetProjectSelection(result.Value.ProjectId);

            await RefreshRecentProjectsAsync();
            var importedProject = RecentProjects.FirstOrDefault(project => project.Id == result.Value.ProjectId);
            if (importedProject is not null)
            {
                await ApplyProjectSwitchAsync(importedProject, updateSelection: true);
            }

            if (string.IsNullOrWhiteSpace(SourcePath))
            {
                SourcePath = typedSourcePath;
            }

            StatusMessage = result.Value.CreatedNew
                ? $"已导入并新建项目：{result.Value.ProjectName}"
                : $"已导入项目配置到当前项目：{result.Value.ProjectName}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"导入项目配置出错：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            NotifyCommandsChanged();
        }
    }

    private static string SanitizeFileName(string name)
    {
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }

        return string.IsNullOrWhiteSpace(name) ? "CutLab-Project" : name.Trim();
    }

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportProgressReportAsync()
    {
        if (_currentProjectId is null || !CanExportReports())
        {
            return;
        }

        var outputPath = await _fileDialogService.SaveExcelFileAsync("CutLab_进度台账.xlsx");
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return;
        }

        try
        {
            IsBusy = true;
            StatusMessage = "正在导出进度台账...";

            var filter = GetActiveVersionFilter();
            var result = await _exportProgressReportHandler.HandleAsync(new ExportProgressReportCommand(
                _currentProjectId.Value,
                _currentSessionId,
                outputPath,
                filter));

            StatusMessage = result.IsSuccess
                ? $"已导出 {result.Value!.RowCount} 行进度台账到 {outputPath}"
                : result.Error ?? "导出进度台账失败。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"导出进度台账出错：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            NotifyCommandsChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportCutListAsync()
    {
        if (_currentProjectId is null || !CanExportReports())
        {
            return;
        }

        var outputPath = await _fileDialogService.SaveExcelFileAsync("CutLab_卡号清单.xlsx");
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return;
        }

        try
        {
            IsBusy = true;
            StatusMessage = "正在导出 Excel...";

            var filter = GetActiveVersionFilter();
            var result = await _exportCutListHandler.HandleAsync(new ExportCutListCommand(
                _currentProjectId.Value,
                _currentSessionId,
                outputPath,
                filter));

            StatusMessage = result.IsSuccess
                ? $"已导出 {result.Value!.RowCount} 行到 {outputPath}"
                : result.Error ?? "导出失败。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"导出出错：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            NotifyCommandsChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanInsertCut))]
    private async Task InsertCutAsync()
    {
        if (_currentProjectId is null)
        {
            return;
        }

        if (_usingCutPlan && _currentCutPlan is not null)
        {
            await InsertCutPlanAsync();
            return;
        }

        if (_currentSessionId is null)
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
        await RunOperationAsync($"正在{sceneLabel}执行插卡重命名...", async progress =>
        {
            var preview = await _insertCutHandler.HandleAsync(new InsertCutCommand(
                _currentProjectId.Value,
                _currentSessionId.Value,
                episode,
                scene,
                InsertAfterCut,
                InsertAssetType,
                InsertUnrecognizedOnly,
                DryRun: true,
                ConflictStrategy: CurrentConflictStrategy));

            if (preview.IsFailure || preview.Value is null)
            {
                return preview.Error ?? "插卡预览失败。";
            }

            ApplyPreviewInventory(preview.Value.PreviewItems);

            if (DryRunOnly)
            {
                return $"{sceneLabel}插卡预览：新建 {preview.Value.InsertCutNumber}，后移 {preview.Value.ShiftedCount} 镜，可重命名 {preview.Value.ReadyCount} 个文件。（仅预览模式）";
            }

            var insertConfirmed = await _windowService.ConfirmAsync(
                "确认插卡",
                $"将在{sceneLabel}新建镜位 {preview.Value.InsertCutNumber}，后移本场 {preview.Value.ShiftedCount} 镜，并重命名 {preview.Value.ReadyCount} 个文件，其他场不受影响，是否继续？");
            if (!insertConfirmed)
            {
                return "已取消插卡。";
            }

            if (preview.Value.ReadyCount == 0)
            {
                var registerOnly = await _insertCutHandler.HandleAsync(
                    new InsertCutCommand(
                        _currentProjectId.Value,
                        _currentSessionId.Value,
                        episode,
                        scene,
                        InsertAfterCut,
                        InsertAssetType,
                        InsertUnrecognizedOnly,
                        DryRun: false,
                        ConflictStrategy: CurrentConflictStrategy),
                    progress);

                if (registerOnly.IsFailure || registerOnly.Value is null)
                {
                    return registerOnly.Error ?? "插卡失败。";
                }

                ApplyPreviewInventory(registerOnly.Value.PreviewItems);
                return $"已新建镜位 {registerOnly.Value.InsertCutNumber}，后续 {registerOnly.Value.ShiftedCount} 镜已后移。请将素材放入源文件夹后重新扫描。";
            }

            var result = await _insertCutHandler.HandleAsync(
                new InsertCutCommand(
                    _currentProjectId.Value,
                    _currentSessionId.Value,
                    episode,
                    scene,
                    InsertAfterCut,
                    InsertAssetType,
                    InsertUnrecognizedOnly,
                    DryRun: false,
                    ConflictStrategy: CurrentConflictStrategy),
                progress);

            if (result.IsFailure || result.Value is null)
            {
                return result.Error ?? "插卡重命名失败。";
            }

            await FollowLatestFileMovesAsync(reverse: false);
            await RescanAsync();
            return $"{sceneLabel}插卡 {result.Value.InsertCutNumber} 完成：后移 {result.Value.ShiftedCount} 镜，重命名 {result.Value.RenamedCount} 个文件。";
        });
    }

    [RelayCommand(CanExecute = nameof(CanBatchAutoNumber))]
    private async Task BatchAutoNumberAsync()
    {
        if (_currentProjectId is null || _currentSessionId is null)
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
        await RunOperationAsync($"正在为{sceneLabel}自动编号重命名...", async progress =>
        {
            var preview = await _batchAutoNumberHandler.HandleAsync(new BatchAutoNumberUnrecognizedCommand(
                _currentProjectId.Value,
                _currentSessionId.Value,
                episode,
                scene,
                InsertAfterCut,
                InsertAssetType,
                DryRun: true,
                ConflictStrategy: CurrentConflictStrategy));

            if (preview.IsFailure || preview.Value is null)
            {
                return preview.Error ?? "自动编号预览失败。";
            }

            ApplyRenamePlanToRows(preview.Value.Items);

            if (preview.Value.ReadyCount == 0)
            {
                return "没有可自动编号的未识别文件。";
            }

            if (DryRunOnly)
            {
                return $"{sceneLabel}自动编号预览：C{preview.Value.StartCutNumber:D3}–C{preview.Value.EndCutNumber:D3}，可重命名 {preview.Value.ReadyCount} 个文件。（仅预览模式）";
            }

            var result = await _batchAutoNumberHandler.HandleAsync(
                new BatchAutoNumberUnrecognizedCommand(
                    _currentProjectId.Value,
                    _currentSessionId.Value,
                    episode,
                    scene,
                    InsertAfterCut,
                    InsertAssetType,
                    DryRun: false,
                    ConflictStrategy: CurrentConflictStrategy),
                progress);

            if (result.IsFailure || result.Value is null)
            {
                return result.Error ?? "自动编号重命名失败。";
            }

            await FollowLatestFileMovesAsync(reverse: false);
            await RescanAsync();
            return $"{sceneLabel}自动编号完成：C{result.Value.StartCutNumber:D3}–C{result.Value.EndCutNumber:D3}，重命名 {result.Value.RenamedCount} 个文件。";
        });
    }

    [RelayCommand(CanExecute = nameof(CanGeneratePreview))]
    private async Task GeneratePreviewVideoAsync()
    {
        if (_currentProjectId is null || _currentSessionId is null)
        {
            return;
        }

        try
        {
            IsBusy = true;
            StatusMessage = "正在检测 FFmpeg...";
            NotifyCommandsChanged();

            if (!await _previewVideoGenerator.IsAvailableAsync())
            {
                StatusMessage =
                    "未检测到 FFmpeg。请从 https://ffmpeg.org/download.html 安装，并将 ffmpeg 加入系统 PATH 后重试。";
                return;
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"FFmpeg 检测失败：{ex.Message}";
            return;
        }
        finally
        {
            IsBusy = false;
            NotifyCommandsChanged();
        }

        var outputPath = await _fileDialogService.SaveVideoFileAsync("CutLab_预览.mp4");
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return;
        }

        try
        {
            IsBusy = true;
            StatusMessage = "正在生成预览视频（FFmpeg）...";

            var result = await _generatePreviewVideoHandler.HandleAsync(new GeneratePreviewVideoCommand(
                _currentProjectId.Value,
                _currentSessionId.Value,
                outputPath,
                SecondsPerCut: 2.0,
                PreferredType: AssetType.Storyboard,
                GetActiveVersionFilter()));

            StatusMessage = result.IsSuccess
                ? $"预览视频已生成：{result.Value!.FrameCount} 帧 → {outputPath}"
                : result.Error ?? "预览视频生成失败。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"生成预览视频出错：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            NotifyCommandsChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanApplyVersionFilter))]
    private async Task ApplyVersionFilterAsync()
    {
        _versionFilterApplied = !string.IsNullOrWhiteSpace(VersionTagFilter);
        await LoadRenamePreviewAsync();
        await LoadMissingCutsAsync();
        StatusMessage = _versionFilterApplied
            ? $"已筛选版本标签：{VersionTagFilter.Trim()}"
            : "已显示全部文件。";
    }

    [RelayCommand(CanExecute = nameof(CanExecuteRename))]
    private async Task ExecuteRenameAsync()
    {
        if (_currentProjectId is null || _currentSessionId is null)
        {
            return;
        }

        await RunOperationAsync(DryRunOnly ? "正在预览重命名..." : "正在执行重命名...", async progress =>
        {
            var preview = await _executeRenameHandler.HandleAsync(
                new ExecuteRenameCommand(
                    _currentProjectId.Value,
                    _currentSessionId.Value,
                    DryRun: true,
                    ConflictStrategy: CurrentConflictStrategy));

            if (preview.IsFailure || preview.Value is null)
            {
                return preview.Error ?? "重命名预览失败。";
            }

            var catalogBeforePreview = PreviewItems.ToList();
            PreviewItems.Clear();
            foreach (var item in preview.Value.Items)
            {
                PreviewItems.Add(PreviewRowViewModel.FromRename(item));
            }

            ReattachCatalogIdentity(catalogBeforePreview);

            if (DryRunOnly)
            {
                return $"重命名预览：可执行 {preview.Value.ReadyCount}，跳过 {preview.Value.SkippedCount}。（仅预览模式）";
            }

            if (preview.Value.ReadyCount == 0)
            {
                return $"没有可重命名的文件（跳过 {preview.Value.SkippedCount}）。";
            }

            var confirmed = await _windowService.ConfirmAsync(
                "确认重命名",
                $"将重命名 {preview.Value.ReadyCount} 个文件（跳过 {preview.Value.SkippedCount}），是否继续？");
            if (!confirmed)
            {
                return "已取消重命名。";
            }

            var result = await _executeRenameHandler.HandleAsync(
                new ExecuteRenameCommand(
                    _currentProjectId.Value,
                    _currentSessionId.Value,
                    DryRun: false,
                    ConflictStrategy: CurrentConflictStrategy),
                progress);

            if (result.IsFailure || result.Value is null)
            {
                return result.Error ?? "重命名失败。";
            }

            await FollowLatestFileMovesAsync(reverse: false);
            await RescanAsync();
            return $"重命名完成：成功 {result.Value.RenamedCount}，跳过 {result.Value.SkippedCount}。";
        });
    }

    [RelayCommand(CanExecute = nameof(CanExecuteLegacyArchive))]
    private async Task CreateArchiveDirectoriesAsync()
    {
        await ExecuteArchiveAsync(ArchiveExecutionMode.CreateDirectoriesOnly, "正在创建归档目录...");
    }

    [RelayCommand(CanExecute = nameof(CanExecuteLegacyArchive))]
    private async Task MoveToArchiveAsync()
    {
        await ExecuteArchiveAsync(ArchiveExecutionMode.MoveFiles, "正在移动文件到归档目录...");
    }

    [RelayCommand(CanExecute = nameof(CanArchiveCutPlan))]
    private async Task ArchiveCutPlanAsync()
    {
        if (_currentProjectId is null)
        {
            return;
        }

        await RunOperationAsync(
            DryRunOnly ? "正在预览归档..." : "正在归档...",
            async progress =>
            {
                var preview = await _executeArchiveHandler.HandleAsync(new ExecuteArchiveCommand(
                    _currentProjectId.Value,
                    _currentSessionId,
                    ArchiveExecutionMode.CopyFiles,
                    DryRun: true,
                    ConflictStrategy: CurrentConflictStrategy));

                if (preview.IsFailure || preview.Value is null)
                {
                    return preview.Error ?? "归档预览失败。";
                }

                if (DryRunOnly)
                {
                    return $"归档预览：可执行 {preview.Value.ReadyCount}，跳过 {preview.Value.SkippedCount}。（仅预览模式）";
                }

                var confirmed = await _windowService.ConfirmArchiveAsync(
                    "确认归档",
                    BuildArchiveConfirmSummary(preview.Value),
                    BuildArchiveConfirmLines(preview.Value.Items));
                if (!confirmed)
                {
                    return "已取消归档。";
                }

                var result = await _executeArchiveHandler.HandleAsync(
                    new ExecuteArchiveCommand(
                        _currentProjectId.Value,
                        _currentSessionId,
                        ArchiveExecutionMode.CopyFiles,
                        DryRun: false,
                        ConflictStrategy: CurrentConflictStrategy,
                        ExpectedFingerprint: preview.Value.Fingerprint),
                    progress);

                if (result.IsFailure || result.Value is null)
                {
                    return result.Error ?? "归档失败。";
                }

                await ReloadCutPlanAfterArchiveAsync();
                await RefreshWorkAssetsAfterArchiveAsync();
                return $"归档完成：成功 {result.Value.ExecutedCount}，跳过 {result.Value.SkippedCount}。原稿没有移动。";
            });
    }

    [RelayCommand(CanExecute = nameof(CanDetectMissingCuts))]
    private async Task DetectMissingCutsAsync()
    {
        try
        {
            IsBusy = true;
            StatusMessage = "正在检测缺卡...";
            await LoadMissingCutsAsync(showFailureAsStatus: true);
        }
        finally
        {
            IsBusy = false;
            NotifyCommandsChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanExportMissingCuts))]
    private async Task ExportMissingCutsAsync()
    {
        if (_currentProjectId is null || !CanExportReports())
        {
            return;
        }

        var outputPath = await _fileDialogService.SaveMissingCutsFileAsync("CutLab_缺卡清单.csv");
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return;
        }

        try
        {
            IsBusy = true;
            StatusMessage = "正在导出缺卡清单...";

            var result = await _exportMissingCutsHandler.HandleAsync(new ExportMissingCutsCommand(
                _currentProjectId.Value,
                _currentSessionId,
                outputPath,
                ResolveMissingCutScope(MissingCutFrom),
                ResolveMissingCutScope(MissingCutTo),
                GetActiveVersionFilter()));

            StatusMessage = result.IsSuccess
                ? $"已导出缺卡清单（{result.Value!.RowCount} 项）到 {outputPath}"
                : result.Error ?? "导出缺卡清单失败。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"导出缺卡清单出错：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            NotifyCommandsChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanDetectFrameSequences))]
    private async Task DetectFrameSequencesAsync()
    {
        await LoadFrameSequenceAnalysisAsync(showFailureAsStatus: true);
    }

    [RelayCommand(CanExecute = nameof(CanExportFrameSequences))]
    private async Task ExportFrameSequencesAsync()
    {
        if (_currentProjectId is null || _currentSessionId is null)
        {
            return;
        }

        var outputPath = await _fileDialogService.SaveMissingCutsFileAsync("CutLab_帧序列问题.csv");
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return;
        }

        try
        {
            IsBusy = true;
            StatusMessage = "正在导出帧序列问题清单...";

            var result = await _exportFrameSequenceIssuesHandler.HandleAsync(new ExportFrameSequenceIssuesCommand(
                _currentProjectId.Value,
                _currentSessionId.Value,
                outputPath));

            StatusMessage = result.IsSuccess
                ? $"已导出帧序列问题清单（{result.Value!.RowCount} 项）到 {outputPath}"
                : result.Error ?? "导出帧序列问题清单失败。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"导出帧序列问题清单出错：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            NotifyCommandsChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanDeleteProject))]
    private async Task DeleteProjectAsync()
    {
        if (_currentProjectId is null)
        {
            return;
        }

        var projectName = SelectedProject?.Name ?? "当前项目";
        var confirmed = await _windowService.ConfirmAsync(
            "删除项目",
            $"确定删除 CutLab 项目「{projectName}」吗？\n\n仅删除项目配置，不会删除磁盘上的素材文件。");

        if (!confirmed)
        {
            return;
        }

        try
        {
            IsBusy = true;
            var deletingId = _currentProjectId.Value;
            var result = await _deleteProjectHandler.HandleAsync(new DeleteProjectCommand(deletingId));
            if (result.IsFailure)
            {
                StatusMessage = result.Error ?? "删除项目失败。";
                return;
            }

            ResetProjectSelection(null);

            await RefreshRecentProjectsAsync();
            if (RecentProjects.Count > 0)
            {
                await ApplyProjectSwitchAsync(RecentProjects[0], updateSelection: true);
                StatusMessage = $"已删除项目「{projectName}」，已切换到 {RecentProjects[0].Name}。";
            }
            else
            {
                SourcePath = string.Empty;
                StatusMessage = $"已删除项目「{projectName}」。";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"删除项目出错：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            NotifyCommandsChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoAsync()
    {
        if (_currentProjectId is null)
        {
            return;
        }

        await RunOperationAsync("正在撤销...", async () =>
        {
            var result = await _undoLastOperationHandler.HandleAsync(
                new UndoLastOperationCommand(_currentProjectId.Value));

            if (result.IsFailure || result.Value is null)
            {
                return result.Error ?? "撤销失败。";
            }

            await FollowLatestFileMovesAsync(reverse: true);
            await ClearMissingArchivePathsAsync();
            await RefreshWorkAssetsAfterArchiveAsync();
            await RefreshOperationHistoryAsync();
            var summary = FormatUndoSummary(result.Value);
            if (result.Value.Items.Any(item => item.Outcome != RevertOutcome.Recovered))
            {
                await _windowService.ShowOperationReportAsync(
                    "撤销结果",
                    summary,
                    result.Value.Items.Select(FormatRevertLine).ToList());
            }

            var undoHint = UndoableCount > 0 ? $"（还可撤销 {UndoableCount} 步）" : string.Empty;
            var rescanHint = _currentSessionId is null ? "列表未刷新，请确认素材目录后重新扫描。" : string.Empty;
            return $"{summary}{undoHint}{rescanHint}";
        });
    }

    private async Task ExecuteArchiveAsync(ArchiveExecutionMode mode, string progressMessage)
    {
        if (_currentProjectId is null || _currentSessionId is null)
        {
            return;
        }

        await RunOperationAsync(
            DryRunOnly ? "正在预览归档..." : progressMessage,
            async progress =>
        {
            var preview = await _executeArchiveHandler.HandleAsync(new ExecuteArchiveCommand(
                _currentProjectId.Value,
                _currentSessionId.Value,
                mode,
                DryRun: true,
                ConflictStrategy: CurrentConflictStrategy));

            if (preview.IsFailure || preview.Value is null)
            {
                return preview.Error ?? "归档预览失败。";
            }

            UpdatePreviewFromArchive(preview.Value.Items);

            if (DryRunOnly)
            {
                var previewAction = mode == ArchiveExecutionMode.CreateDirectoriesOnly ? "建目录" : "移动文件";
                return $"{previewAction}预览：可执行 {preview.Value.ReadyCount}，跳过 {preview.Value.SkippedCount}。（仅预览模式）";
            }

            var archiveAction = mode == ArchiveExecutionMode.CreateDirectoriesOnly ? "创建目录" : "移动文件";
            var archiveConfirmed = await _windowService.ConfirmAsync(
                $"确认{archiveAction}",
                $"将{archiveAction} {preview.Value.ReadyCount} 项（跳过 {preview.Value.SkippedCount}），是否继续？");
            if (!archiveConfirmed)
            {
                return $"已取消{archiveAction}。";
            }

            var result = await _executeArchiveHandler.HandleAsync(
                new ExecuteArchiveCommand(
                    _currentProjectId.Value,
                    _currentSessionId.Value,
                    mode,
                    DryRun: false,
                    ConflictStrategy: CurrentConflictStrategy),
                progress);

            if (result.IsFailure || result.Value is null)
            {
                return result.Error ?? "归档失败。";
            }

            await FollowLatestFileMovesAsync(reverse: false);
            await RescanAsync();
            var action = mode == ArchiveExecutionMode.CreateDirectoriesOnly ? "创建目录" : "移动文件";
            return $"{action}完成：成功 {result.Value.ExecutedCount}，跳过 {result.Value.SkippedCount}。";
        });
    }

    private string BuildArchiveConfirmSummary(ExecuteArchiveResult preview)
    {
        var scenes = preview.Items
            .Select(item => item.CutId)
            .Where(cutId => !string.IsNullOrWhiteSpace(cutId))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var projectName = SelectedProject?.Name ?? "当前项目";
        var sourceRoot = string.IsNullOrWhiteSpace(SourcePath) ? "工作素材目录" : SourcePath;
        return $"项目「{projectName}」。原稿目录：{sourceRoot}。将复制 {preview.ReadyCount} 项到项目归档目录，跳过 {preview.SkippedCount} 项。原稿留在原处。涉及卡号 {scenes.Count} 个。下列每行写明卡号、状态、原位置和归档位置。";
    }

    private static IReadOnlyList<string> BuildArchiveConfirmLines(IReadOnlyList<ArchivePlanItem> items)
    {
        return items.Select(item =>
        {
            var cut = string.IsNullOrWhiteSpace(item.CutId) ? "未分卡" : item.CutId;
            var source = item.SourcePath?.Value ?? "—";
            var status = item.Status switch
            {
                ArchivePlanStatus.Ready => "可执行",
                ArchivePlanStatus.AlreadyInPlace => "已在目标位置",
                ArchivePlanStatus.Conflict => "冲突",
                _ => "跳过"
            };
            var message = string.IsNullOrWhiteSpace(item.Message) ? string.Empty : $"；{item.Message}";
            return $"{cut} · {status} · {source} → {item.TargetPath.Value}{message}";
        }).ToList();
    }

    private async Task ReloadCutPlanAfterArchiveAsync()
    {
        if (_currentProjectId is null || _loadCutPlanHandler is null)
        {
            return;
        }

        var loaded = await _loadCutPlanHandler.HandleAsync(new LoadCutPlanQuery(_currentProjectId.Value));
        if (loaded.IsSuccess && loaded.Value is not null)
        {
            ShowCutPlan(loaded.Value);
        }
    }

    private async Task RecoverIncompleteBatchesAsync()
    {
        if (_currentProjectId is null
            || _inspectIncompleteBatchesHandler is null
            || _recoverIncompleteBatchHandler is null)
        {
            return;
        }

        var inspected = await _inspectIncompleteBatchesHandler.HandleAsync(
            new InspectIncompleteBatchesQuery(_currentProjectId.Value));
        if (inspected.IsFailure || inspected.Value is null || inspected.Value.Count == 0)
        {
            if (inspected.IsFailure)
            {
                StatusMessage = inspected.Error ?? "未完成批次无法读取。";
            }

            return;
        }

        foreach (var batch in inspected.Value)
        {
            var lines = batch.Items.Select(item =>
                $"{FormatKind(item.Kind)} · {item.Message} · {item.SourcePath} → {item.TargetPath}").ToList();
            var choice = await _windowService.ChooseIncompleteBatchAsync(
                "发现未完成批次",
                "上次写入没有正常结束。可以回滚仍与完成记录一致的项，或保留现状并结束这次批次。归属不明确的文件不会自动删除。",
                lines);
            if (choice is null)
            {
                StatusMessage = "未完成批次还在，下次打开项目时会再询问。";
                return;
            }

            var recovered = await _recoverIncompleteBatchHandler.HandleAsync(
                new RecoverIncompleteBatchCommand(_currentProjectId.Value, batch.BatchId, choice.Value));
            if (recovered.IsFailure || recovered.Value is null)
            {
                StatusMessage = recovered.Error ?? "未完成批次处理失败。";
                return;
            }

            await ClearMissingArchivePathsAsync();
            await RefreshWorkAssetsAfterArchiveAsync();
            await RefreshOperationHistoryAsync();
            StatusMessage = choice == IncompleteBatchChoice.RollbackSafeItems
                ? $"已回滚 {recovered.Value.RecoveredCount} 项，其余 {recovered.Value.LeftCount} 项保持原样。"
                : "已保留现状，并结束这次未完成批次。";
        }
    }

    private static string FormatUndoSummary(UndoLastOperationResult result) =>
        $"已恢复 {result.RecoveredCount} 项，已改动未处理 {result.ChangedCount} 项，找不到 {result.MissingCount} 项，失败 {result.FailedCount} 项，无法核对 {result.UnverifiableCount} 项。";

    private static string FormatRevertLine(FileOperationRevertResult item) =>
        $"{FormatKind(item.Kind)} · {item.Message} · {item.SourcePath} → {item.TargetPath}";

    private static string FormatKind(OperationKind kind) => kind switch
    {
        OperationKind.Copy => "复制",
        OperationKind.Move => "移动",
        OperationKind.Rename => "重命名",
        OperationKind.CreateDirectory => "建目录",
        _ => kind.ToString()
    };

    private async Task ClearMissingArchivePathsAsync()
    {
        if (!_usingCutPlan || _currentCutPlan is null || _saveCutPlanHandler is null)
        {
            return;
        }

        _currentCutPlan.ClearMissingArchivePaths();
        await _saveCutPlanHandler.HandleAsync(_currentCutPlan);
        ShowCutPlan(_currentCutPlan);
    }

    private async Task RefreshWorkAssetsAfterArchiveAsync()
    {
        if (IsFolderProject)
        {
            await ListFolderProjectAssetsAsync();
            return;
        }

        await RescanAsync();
    }

    private async Task RunOperationAsync(string progressMessage, Func<Task<string>> operation) =>
        await RunOperationAsync(progressMessage, _ => operation());

    private async Task RunOperationAsync(
        string progressMessage,
        Func<IProgress<OperationProgress>, Task<string>> operation)
    {
        try
        {
            IsBusy = true;
            ResetOperationProgress();
            StatusMessage = progressMessage;
            OperationProgressText = progressMessage;

            var progress = new Progress<OperationProgress>(report =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    OperationProgressMaximum = Math.Max(1, report.Total);
                    OperationProgressValue = report.Completed;
                    ShowOperationProgress = report.Total > 0;
                    OperationProgressText = report.CurrentFile is null
                        ? $"{progressMessage} ({report.Completed}/{report.Total})"
                        : $"{progressMessage} ({report.Completed}/{report.Total})";
                });
            });

            StatusMessage = await operation(progress);
            await RefreshOperationHistoryAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"操作出错：{ex.Message}";
        }
        finally
        {
            ResetOperationProgress();
            IsBusy = false;
            NotifyCommandsChanged();
        }
    }

    private void ResetOperationProgress()
    {
        ShowOperationProgress = false;
        OperationProgressValue = 0;
        OperationProgressMaximum = 1;
        OperationProgressText = string.Empty;
    }

    private async Task RefreshOperationHistoryAsync()
    {
        OperationHistoryItems.Clear();
        UndoableCount = 0;

        if (_currentProjectId is null)
        {
            return;
        }

        var version = _projectSelectionVersion;
        var history = await _listOperationHistoryHandler.HandleAsync(
            new ListOperationHistoryQuery(_currentProjectId.Value));
        if (version != _projectSelectionVersion)
        {
            return;
        }

        var firstApplied = true;
        foreach (var item in history)
        {
            var canUndo = item.Status == BatchStatus.Applied && firstApplied;
            if (item.Status == BatchStatus.Applied)
            {
                UndoableCount++;
                firstApplied = false;
            }

            OperationHistoryItems.Add(new OperationHistoryItemViewModel(
                item.BatchId,
                item.Summary,
                item.Status,
                canUndo));
        }
    }

    private async Task RescanAsync()
    {
        StopSequencePlaybackInternal();

        if (_currentProjectId is null || _currentSessionId is null || _sessionSourcePath is null)
        {
            return;
        }

        var version = _projectSelectionVersion;
        var sessionId = _currentSessionId;
        var rescan = await _scanFolderHandler.HandleAsync(
            new ScanFolderCommand(_currentProjectId.Value, _sessionSourcePath, _sessionRecursive));

        if (version != _projectSelectionVersion || sessionId != _currentSessionId)
        {
            return;
        }

        if (rescan.IsSuccess && rescan.Value is not null)
        {
            _currentSessionId = rescan.Value.SessionId;
            await LoadRenamePreviewAsync();
            await LoadMissingCutsAsync();
        }
        else
        {
            InvalidateScanSession();
        }
    }

    private void InvalidateScanSession()
    {
        if (_currentSessionId is null)
        {
            return;
        }

        _currentSessionId = null;
        _sessionSourcePath = null;
        NotifyCommandsChanged();
    }

    private async Task InitializeAsync()
    {
        await RefreshRecentProjectsAsync();
        if (RecentProjects.Count > 0)
        {
            await ApplyProjectSwitchAsync(RecentProjects[0], updateSelection: true);
        }
    }

    private async Task RefreshRecentProjectsAsync()
    {
        _suppressProjectSelectionChange = true;
        try
        {
            RecentProjects.Clear();
            var projects = await _listRecentProjectsHandler.HandleAsync(new ListRecentProjectsQuery(10));
            foreach (var project in projects)
            {
                RecentProjects.Add(new ProjectListItemViewModel(
                    project.Id,
                    project.Name,
                    project.RootPath,
                    project.Episode));
            }

            if (_currentProjectId is not null)
            {
                SelectedProject = RecentProjects.FirstOrDefault(project => project.Id == _currentProjectId);
            }
        }
        finally
        {
            _suppressProjectSelectionChange = false;
        }
    }

    private void ResetProjectSelection(ProjectId? projectId)
    {
        // 先解除旧镜头的绘制和播放绑定，避免旧帧在新项目下重新被选中。
        _projectSelectionVersion++;
        SelectedPreviewRow = null;
        StopSequencePlaybackInternal();
        _sequenceFrames.Clear();
        _currentProjectId = projectId;
        _currentSessionId = null;
        _sessionSourcePath = null;
        _catalogSourcePath = string.Empty;
        UpdateFolderProjectMode();
        _versionFilterApplied = false;
        ClearEditUndoStacks();
        PreviewItems.Clear();
        CutGallery.Clear();
        MissingCutsSummary = string.Empty;
        FrameSequenceSummary = string.Empty;
    }

    private async Task ApplyProjectSwitchAsync(ProjectListItemViewModel project, bool updateSelection = false)
    {
        ResetProjectSelection(project.Id);
        var version = _projectSelectionVersion;
        SourcePath = string.Empty;

        if (updateSelection)
        {
            _suppressProjectSelectionChange = true;
            SelectedProject = project;
            _suppressProjectSelectionChange = false;
        }

        StatusMessage = $"当前项目：{project.Name}";
        await RefreshOperationHistoryAsync();
        if (version != _projectSelectionVersion)
        {
            return;
        }

        await LoadCutPlanForCurrentProjectAsync();
        await RecoverIncompleteBatchesAsync();
        UpdateFolderProjectMode();
        if (IsFolderProject && version == _projectSelectionVersion)
        {
            await ListFolderProjectAssetsAsync();
        }

        NotifyCommandsChanged();
        UpdateEditUndoState();
    }

    private async Task<ProjectId?> EnsureProjectAsync()
    {
        if (_currentProjectId is not null)
        {
            return _currentProjectId;
        }

        var projectName = Path.GetFileName(SourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(projectName))
        {
            projectName = "CutLab Project";
        }

        var archiveRoot = Path.GetDirectoryName(SourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            ?? SourcePath;

        var result = await _createProjectHandler.HandleAsync(new CreateProjectCommand(
            projectName,
            Episode: 1,
            NamingTemplate: "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
            ArchivePathPattern: "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}",
            ArchiveFolders: ["分镜", "原画", "动画", "背景", "渲染"],
            RootPath: archiveRoot));

        return result.IsSuccess ? result.Value : null;
    }

    private bool _versionFilterApplied;

    private async Task LoadRenamePreviewAsync()
    {
        if (_currentSessionId is null)
        {
            return;
        }

        var preview = await _getScanPreviewHandler.HandleAsync(new GetScanPreviewQuery(
            _currentSessionId.Value,
            GetActiveVersionFilter(),
            _missingCutNumbers.Count > 0 ? _missingCutNumbers.ToList() : null));
        if (preview.IsFailure || preview.Value is null)
        {
            StatusMessage = preview.Error ?? "预览加载失败。";
            return;
        }

        if (_usingCutPlan)
        {
            await ApplyCurrentScanToCutPlanAsync();
            return;
        }

        ApplyPreviewInventory(preview.Value.Items);
    }

    private void ApplyPreviewInventory(IReadOnlyList<ScanInventoryItem> items)
    {
        var previousRows = PreviewItems.ToList();
        var previousByPath = previousRows
            .Where(row => !string.IsNullOrWhiteSpace(row.FullPath))
            .GroupBy(row => row.FullPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var previousNotesByCutId = previousRows
            .Where(row => !string.IsNullOrWhiteSpace(row.Note) && !string.IsNullOrWhiteSpace(row.CutId))
            .GroupBy(row => row.CutId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Note, StringComparer.OrdinalIgnoreCase);
        var placeholderByNewPath = MatchPlaceholdersToNewFiles(previousRows, items, previousByPath);
        var mergedPlaceholders = placeholderByNewPath.Values.ToHashSet();

        var merged = new List<PreviewRowViewModel>();
        var scannedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (!string.IsNullOrWhiteSpace(item.SourcePath.Value))
            {
                scannedPaths.Add(item.SourcePath.Value);
            }

            previousByPath.TryGetValue(item.SourcePath.Value ?? string.Empty, out var previous);
            var note = previous?.Note;
            if (string.IsNullOrWhiteSpace(note) && !string.IsNullOrWhiteSpace(item.CutId))
            {
                previousNotesByCutId.TryGetValue(item.CutId, out note);
            }

            var scanned = PreviewRowViewModel.FromInventory(item, note);
            if (previous is { IsManuallyEdited: true })
            {
                // 在软件里改过的集/场/卡号/说明，刷新扫描时保留。绑定的文件已被扫到，空卡状态随之结束。
                scanned = previous.WithEdits(
                    previous.CutId,
                    previous.ParsedCut,
                    scanned.FullPath,
                    scanned.Source,
                    scanned.Target,
                    previous.IsPlaceholder ? scanned.Status : previous.Status,
                    previous.IsPlaceholder ? scanned.Message : previous.Message,
                    previous.Episode,
                    previous.Scene,
                    previous.AssetTypeLabel,
                    isPlaceholder: false,
                    previous.IsMissingCut,
                    previous.Note,
                    scanned.PlaybackSeconds,
                    previous.AssetId,
                    isManuallyEdited: true);
            }
            else if (previous is null
                     && placeholderByNewPath.TryGetValue(item.SourcePath.Value ?? string.Empty, out var placeholder))
            {
                // 卡号以文件名为准；空卡的身份和备注交给这个文件。
                scanned = scanned.WithEdits(
                    scanned.CutId,
                    scanned.ParsedCut,
                    scanned.FullPath,
                    scanned.Source,
                    scanned.Target,
                    scanned.Status,
                    scanned.Message,
                    scanned.Episode,
                    scanned.Scene,
                    scanned.AssetTypeLabel,
                    isPlaceholder: false,
                    scanned.IsMissingCut,
                    string.IsNullOrWhiteSpace(placeholder.Note) ? scanned.Note : placeholder.Note,
                    scanned.PlaybackSeconds,
                    placeholder.AssetId);
            }

            merged.Add(scanned);
        }

        // 在软件里新建、或手动改过但本次扫描没有出现的卡，继续保留在目录里。
        foreach (var previous in previousRows)
        {
            var inScan = !string.IsNullOrWhiteSpace(previous.FullPath) && scannedPaths.Contains(previous.FullPath);
            if (inScan || mergedPlaceholders.Contains(previous))
            {
                continue;
            }

            if (previous.IsPlaceholder || previous.IsManuallyEdited || string.IsNullOrWhiteSpace(previous.FullPath))
            {
                merged.Add(previous);
            }
        }

        _suppressVisibleRebuild = true;
        try
        {
            PreviewItems.Clear();
            foreach (var row in merged)
            {
                PreviewItems.Add(row);
            }
        }
        finally
        {
            _suppressVisibleRebuild = false;
        }

        PersistCurrentCatalog();
        RebuildHierarchyTree();
        RebuildVisiblePreviewItems();
        RebuildCutGallery();
        SelectedPreviewRow = VisiblePreviewItems.FirstOrDefault() ?? PreviewItems.FirstOrDefault();
        OnPropertyChanged(nameof(HasMissingCutItems));
        UpdateEditUndoState();
    }

    // 没有路径的空卡等到同集、同场、同卡号（含插卡后缀）的新文件出现时并入该文件。
    // 同一卡号出现多个新文件时，优先并给类型相同的那个。
    private static Dictionary<string, PreviewRowViewModel> MatchPlaceholdersToNewFiles(
        IReadOnlyList<PreviewRowViewModel> previousRows,
        IReadOnlyList<ScanInventoryItem> items,
        IReadOnlyDictionary<string, PreviewRowViewModel> previousByPath)
    {
        var newFiles = items
            .Where(item => item.ParsedCut is not null
                           && !string.IsNullOrWhiteSpace(item.SourcePath.Value)
                           && !previousByPath.ContainsKey(item.SourcePath.Value))
            .ToList();
        var placeholders = previousRows
            .Where(row => row.IsPlaceholder && string.IsNullOrWhiteSpace(row.FullPath) && row.ParsedCut is not null);

        var matches = new Dictionary<string, PreviewRowViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var placeholder in placeholders)
        {
            var candidates = newFiles
                .Where(item => item.ParsedCut == placeholder.ParsedCut && !matches.ContainsKey(item.SourcePath.Value))
                .ToList();
            var target = candidates.FirstOrDefault(item => item.AssetTypeLabel == placeholder.AssetTypeLabel)
                         ?? candidates.FirstOrDefault();
            if (target is not null)
            {
                matches[target.SourcePath.Value] = placeholder;
            }
        }

        return matches;
    }

    private void RebuildCutGallery()
    {
        CutGallery.Clear();
        var seenCutIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in PreviewItems.Where(item => item.IsImage && item.HasCutId))
        {
            if (seenCutIds.Add(row.CutId))
            {
                CutGallery.Add(new CutGalleryItemViewModel(row.CutId, row.FullPath));
            }
        }

        ShowGalleryHint = CutGallery.Count == 0 && PreviewItems.Count > 0;
        GalleryHint = ShowGalleryHint
            ? "下方缩略图仅展示已识别卡号。未识别文件请先在左侧列表查看，或通过插卡/重命名规范命名。"
            : string.Empty;
    }

    private string? GetActiveVersionFilter() =>
        _versionFilterApplied && !string.IsNullOrWhiteSpace(VersionTagFilter)
            ? VersionTagFilter.Trim()
            : null;

    private void UpdatePreviewFromArchive(IReadOnlyList<ArchivePlanItem> items)
    {
        var catalogBeforePreview = PreviewItems.ToList();
        PreviewItems.Clear();
        foreach (var item in items)
        {
            PreviewItems.Add(PreviewRowViewModel.FromArchive(item));
        }

        ReattachCatalogIdentity(catalogBeforePreview);
    }

    private async Task LoadMissingCutsAsync(bool showFailureAsStatus = false)
    {
        MissingCutItems.Clear();
        _missingCutNumbers.Clear();

        if (_currentProjectId is null || !CanExportReports())
        {
            MissingCutsSummary = string.Empty;
            FrameSequenceSummary = string.Empty;
            OnPropertyChanged(nameof(HasMissingCutItems));
            return;
        }

        if (_usingCutPlan && _getMissingCutsFromCutPlanHandler is not null)
        {
            await LoadMissingCutsFromCutPlanAsync(showFailureAsStatus);
            return;
        }

        if (_currentSessionId is null)
        {
            MissingCutsSummary = string.Empty;
            FrameSequenceSummary = string.Empty;
            OnPropertyChanged(nameof(HasMissingCutItems));
            return;
        }

        var result = await _getMissingCutsFromSessionHandler.HandleAsync(
            new GetMissingCutsFromSessionQuery(
                _currentProjectId.Value,
                _currentSessionId.Value,
                ResolveMissingCutScope(MissingCutFrom),
                ResolveMissingCutScope(MissingCutTo)));

        if (result.IsFailure || result.Value is null)
        {
            MissingCutsSummary = showFailureAsStatus
                ? result.Error ?? "缺卡检测失败。"
                : string.Empty;
            OnPropertyChanged(nameof(HasMissingCutItems));
            return;
        }

        foreach (var missing in result.Value.MissingCuts)
        {
            _missingCutNumbers.Add(missing.CutNumber.Cut);
            MissingCutItems.Add(new MissingCutItemViewModel(
                missing.CutNumber.ToString(),
                "缺卡",
                missing.Reason));
        }

        foreach (var missingInsert in result.Value.MissingInsertSuffixes)
        {
            MissingCutItems.Add(new MissingCutItemViewModel(
                missingInsert.CutNumber.ToString(),
                "缺插卡后缀",
                missingInsert.Reason));
        }

        OnPropertyChanged(nameof(HasMissingCutItems));

        if (result.Value.MissingCuts.Count == 0 && result.Value.MissingInsertSuffixes.Count == 0)
        {
            MissingCutsSummary = $"C{result.Value.Scope.From.Cut:D3}-C{result.Value.Scope.To.Cut:D3} 范围内无缺卡。";
            if (showFailureAsStatus)
            {
                await LoadRenamePreviewAsync();
            }

            return;
        }

        var parts = new List<string>();
        if (result.Value.MissingCuts.Count > 0)
        {
            var missingNumbers = string.Join(", ", result.Value.MissingCuts.Select(m => m.CutNumber.ToString()));
            parts.Add($"缺卡 {result.Value.MissingCuts.Count} 个：{missingNumbers}");
        }

        if (result.Value.MissingInsertSuffixes.Count > 0)
        {
            var missingInserts = string.Join(", ", result.Value.MissingInsertSuffixes.Select(
                item => item.CutNumber.ToString()));
            parts.Add($"缺插卡后缀 {result.Value.MissingInsertSuffixes.Count} 个：{missingInserts}");
        }

        MissingCutsSummary = string.Join("；", parts);

        if (showFailureAsStatus)
        {
            StatusMessage = MissingCutsSummary;
            await LoadRenamePreviewAsync();
        }
    }

    private async Task LoadMissingCutsFromCutPlanAsync(bool showFailureAsStatus)
    {
        var result = await _getMissingCutsFromCutPlanHandler!.HandleAsync(
            new GetMissingCutsFromCutPlanQuery(
                _currentProjectId!.Value,
                ResolveMissingCutScope(MissingCutFrom),
                ResolveMissingCutScope(MissingCutTo),
                GetActiveVersionFilter()));

        if (result.IsFailure || result.Value is null)
        {
            MissingCutsSummary = showFailureAsStatus
                ? result.Error ?? "缺卡检测失败。"
                : string.Empty;
            OnPropertyChanged(nameof(HasMissingCutItems));
            return;
        }

        foreach (var issue in result.Value.Issues)
        {
            MissingCutItems.Add(new MissingCutItemViewModel(
                issue.CutNumber.ToString(),
                issue.IssueType,
                issue.Reason));
        }

        OnPropertyChanged(nameof(HasMissingCutItems));

        if (result.Value.Issues.Count == 0)
        {
            MissingCutsSummary = $"C{result.Value.Scope.From.Cut:D3}-C{result.Value.Scope.To.Cut:D3} 范围内无缺卡、未挂载或失联。";
            if (showFailureAsStatus)
            {
                StatusMessage = MissingCutsSummary;
                await LoadRenamePreviewAsync();
            }

            return;
        }

        var groups = result.Value.Issues
            .GroupBy(issue => issue.IssueType)
            .Select(group =>
            {
                var labels = string.Join(", ", group.Select(issue => issue.CutNumber.ToString()));
                return $"{group.Key} {group.Count()} 个：{labels}";
            });
        MissingCutsSummary = string.Join("；", groups);

        if (showFailureAsStatus)
        {
            StatusMessage = MissingCutsSummary;
            await LoadRenamePreviewAsync();
        }
    }

    private async Task LoadFrameSequenceAnalysisAsync(bool showFailureAsStatus = false)
    {
        if (_currentProjectId is null || _currentSessionId is null)
        {
            FrameSequenceSummary = string.Empty;
            return;
        }

        var result = await _analyzeFrameSequencesHandler.HandleAsync(
            new AnalyzeFrameSequencesFromSessionQuery(_currentProjectId.Value, _currentSessionId.Value));

        if (result.IsFailure || result.Value is null)
        {
            FrameSequenceSummary = showFailureAsStatus
                ? result.Error ?? "帧序列检测失败。"
                : string.Empty;
            return;
        }

        var analysis = result.Value;
        var issueCount = analysis.MissingFrames.Count
            + analysis.DuplicateFrames.Count
            + analysis.CrossCutFrames.Count
            + analysis.OrphanFrames.Count;

        if (issueCount == 0)
        {
            FrameSequenceSummary = $"已分析 {analysis.ParsedFileCount} 个帧文件，未发现问题。";
            return;
        }

        var parts = new List<string>();
        if (analysis.MissingFrames.Count > 0)
        {
            parts.Add($"缺帧 {analysis.MissingFrames.Count}");
        }

        if (analysis.DuplicateFrames.Count > 0)
        {
            parts.Add($"重复帧 {analysis.DuplicateFrames.Count}");
        }

        if (analysis.CrossCutFrames.Count > 0)
        {
            parts.Add($"跨卡帧 {analysis.CrossCutFrames.Count}");
        }

        if (analysis.OrphanFrames.Count > 0)
        {
            parts.Add($"孤立帧 {analysis.OrphanFrames.Count}");
        }

        FrameSequenceSummary = $"已分析 {analysis.ParsedFileCount} 个帧文件；{string.Join("，", parts)}。";
    }

    private static int? ResolveMissingCutScope(int value) => value > 0 ? value : null;

    private bool CanPickFolder() => !IsBusy && !IsFolderProject;

    private bool CanScan() => !IsBusy && !IsFolderProject && !string.IsNullOrWhiteSpace(SourcePath);

    private bool CanManageFolderAssets() => !IsBusy && IsFolderProject && _currentProjectId is not null;

    partial void OnIsFolderProjectChanged(bool value)
    {
        OnPropertyChanged(nameof(UsesScanWorkflow));
        NotifyCommandsChanged();
    }

    private void UpdateFolderProjectMode()
    {
        IsFolderProject = _currentProjectId is not null
            && _projectFolderStore is not null
            && _projectFolderStore.TryGetFolder(_currentProjectId.Value, out _);
    }

    private async Task ImportProjectSourcesAsync(IReadOnlyList<string> sourcePaths)
    {
        if (_importProjectAssetsHandler is null || _currentProjectId is null || sourcePaths.Count == 0)
        {
            return;
        }

        try
        {
            IsBusy = true;
            var result = await _importProjectAssetsHandler.HandleAsync(
                new ImportProjectAssetsCommand(_currentProjectId.Value, sourcePaths));
            if (result.IsFailure || result.Value is null)
            {
                StatusMessage = result.Error ?? "导入失败。";
                return;
            }

            var skipped = result.Value.SkippedNames.Count == 0
                ? string.Empty
                : $"，跳过已存在的 {string.Join("、", result.Value.SkippedNames)}";
            StatusMessage = $"已复制 {result.Value.CopiedCount} 个文件到 Assets{skipped}。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"导入出错：{ex.Message}";
            return;
        }
        finally
        {
            IsBusy = false;
            NotifyCommandsChanged();
        }

        await ListFolderProjectAssetsAsync();
    }

    private async Task ListFolderProjectAssetsAsync()
    {
        if (!IsFolderProject || _currentProjectId is null || _projectFolderStore is null)
        {
            return;
        }

        if (!_projectFolderStore.TryGetFolder(_currentProjectId.Value, out var projectFolder))
        {
            StatusMessage = "找不到这个项目的文件夹。";
            return;
        }

        var assetsPath = ProjectFolderLayout.AssetsPath(projectFolder);
        if (!Directory.Exists(assetsPath))
        {
            StatusMessage = "项目的 Assets 文件夹不存在。";
            return;
        }

        ScanRecursive = true;
        SourcePath = assetsPath;
        await ScanAsync();
    }

    private bool CanOpenSettings() => !IsBusy && !string.IsNullOrWhiteSpace(SourcePath);

    private bool CanManageProjectConfig() => !IsBusy && !string.IsNullOrWhiteSpace(SourcePath);

    private bool CanImportProjectConfig() => !IsBusy;

    private bool CanExport() => !IsBusy && CanExportReports();

    private bool CanExecuteRename() => !IsBusy && _currentSessionId is not null;

    private bool CanExecuteLegacyArchive() => !IsBusy && !_usingCutPlan && _currentSessionId is not null;

    private bool CanArchiveCutPlan() => !IsBusy && _usingCutPlan && _currentProjectId is not null;

    private bool CanDetectMissingCuts() => !IsBusy && CanExportReports();

    private bool CanExportMissingCuts() => !IsBusy && CanExportReports();

    private bool CanExportReports() =>
        _usingCutPlan
            ? _currentProjectId is not null
            : _currentSessionId is not null;

    private bool CanDetectFrameSequences() => !IsBusy && _currentSessionId is not null;

    private bool CanExportFrameSequences() => !IsBusy && _currentSessionId is not null;

    private bool CanDeleteProject() => !IsBusy && _currentProjectId is not null;

    private bool CanUndo() => !IsBusy && UndoableCount > 0;

    private bool CanInsertCut() =>
        !IsBusy
        && InsertAfterCut > 0
        && (_usingCutPlan ? _currentProjectId is not null : _currentSessionId is not null);

    private bool CanBatchAutoNumber() => !IsBusy && _currentSessionId is not null && InsertAfterCut > 0;

    private bool CanGeneratePreview() => !IsBusy && _currentSessionId is not null;

    private bool CanApplyVersionFilter() => !IsBusy && _currentSessionId is not null;

    private bool CanManageProjects() => !IsBusy;

    private void NotifyCommandsChanged()
    {
        PickFolderCommand.NotifyCanExecuteChanged();
        ScanCommand.NotifyCanExecuteChanged();
        ImportProjectFilesCommand.NotifyCanExecuteChanged();
        ImportProjectFolderCommand.NotifyCanExecuteChanged();
        RefreshFolderAssetsCommand.NotifyCanExecuteChanged();
        OpenSettingsCommand.NotifyCanExecuteChanged();
        ExportCutListCommand.NotifyCanExecuteChanged();
        ExportProgressReportCommand.NotifyCanExecuteChanged();
        ExportProjectConfigCommand.NotifyCanExecuteChanged();
        ImportProjectConfigCommand.NotifyCanExecuteChanged();
        ExecuteRenameCommand.NotifyCanExecuteChanged();
        CreateArchiveDirectoriesCommand.NotifyCanExecuteChanged();
        MoveToArchiveCommand.NotifyCanExecuteChanged();
        ArchiveCutPlanCommand.NotifyCanExecuteChanged();
        DetectMissingCutsCommand.NotifyCanExecuteChanged();
        ExportMissingCutsCommand.NotifyCanExecuteChanged();
        DetectFrameSequencesCommand.NotifyCanExecuteChanged();
        ExportFrameSequencesCommand.NotifyCanExecuteChanged();
        DeleteProjectCommand.NotifyCanExecuteChanged();
        InsertCutCommand.NotifyCanExecuteChanged();
        BatchAutoNumberCommand.NotifyCanExecuteChanged();
        GeneratePreviewVideoCommand.NotifyCanExecuteChanged();
        ApplyVersionFilterCommand.NotifyCanExecuteChanged();
        RefreshProjectsCommand.NotifyCanExecuteChanged();
        NewProjectCommand.NotifyCanExecuteChanged();
        UndoCommand.NotifyCanExecuteChanged();
        NotifyDrawingCommandsChanged();
        ToggleSequencePlaybackCommand.NotifyCanExecuteChanged();
        PreviousSequenceFrameCommand.NotifyCanExecuteChanged();
        NextSequenceFrameCommand.NotifyCanExecuteChanged();
        AddCutCommand.NotifyCanExecuteChanged();
        RemoveSelectedCutCommand.NotifyCanExecuteChanged();
        UnmountSelectedCommand.NotifyCanExecuteChanged();
        MountSelectedUnmountedFileCommand.NotifyCanExecuteChanged();
        RelocateSelectedMountCommand.NotifyCanExecuteChanged();
        SaveSelectedCutEditsCommand.NotifyCanExecuteChanged();
        PickCutSourceFileCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedProjectChanged(ProjectListItemViewModel? value)
    {
        if (_suppressProjectSelectionChange || value is null || value.Id == _currentProjectId)
        {
            return;
        }

        _ = ApplyProjectSwitchAsync(value);
    }

    partial void OnSelectedPreviewRowChanged(PreviewRowViewModel? value)
    {
        SyncSelectedCutEditorFromRow(value);
        _highlightFromFile = false;
        RefreshLinkHighlights();
        StopPreviewPlaybackInternal();
        IsPreviewingScannedFile = false;

        if (!_suppressPreviewSelectionEvents && IsSequencePlaying)
        {
            StopSequencePlaybackInternal();
        }
        else if (!IsSequencePlaying)
        {
            _ = LoadDrawingForCurrentCutAsync(value);
        }

        PreviewImage?.Dispose();
        PreviewImage = null;

        if (value is null)
        {
            _previewLoadVersion++;
            PreviewCaption = "选择左侧列表中的文件以预览。";
            OnPropertyChanged(nameof(HasPreviewImage));
            return;
        }

        if (!value.HasCutId)
        {
            PreviewCaption = $"未识别 · {value.Source}（{value.Message}）";
        }
        else
        {
            PreviewCaption = $"{value.CutId} · {value.Source}";
        }

        if (!File.Exists(value.FullPath))
        {
            _previewLoadVersion++;
            PreviewCaption = $"{PreviewCaption}（文件不存在）";
            OnPropertyChanged(nameof(HasPreviewImage));
            return;
        }

        _ = LoadPreviewImageAsync(value, ++_previewLoadVersion);
    }

    private async Task LoadPreviewImageAsync(PreviewRowViewModel value, int version)
    {
        try
        {
            if (ImagePreviewSupport.IsClipFile(value.FullPath))
            {
                PreviewCaption = $"{PreviewCaption} · 正在读取 CLIP 预览，窗口可以继续操作。";
                var clipInfo = await Task.Run(() => _clipPreviewService.TryRead(value.FullPath));
                if (version != _previewLoadVersion)
                {
                    return;
                }

                var previewPath = clipInfo?.PreviewImagePath;
                if (string.IsNullOrWhiteSpace(previewPath) || !File.Exists(previewPath))
                {
                    PreviewCaption = $"{value.CutId} · {value.Source}（CLIP 无可提取预览）";
                    OnPropertyChanged(nameof(HasPreviewImage));
                    return;
                }

                PreviewImage = new Bitmap(previewPath);
                var duration = clipInfo?.DurationLabel ?? "未知";
                var notes = clipInfo?.Notes ?? "已提取画布预览。";
                var playHint = clipInfo?.HasInternalAnimation == true
                    ? $"可直接播放 CLIP 内部动画（约 {clipInfo.InternalAnimationFrameCount} 帧）。点“序列播放”按时间轴帧率播放。"
                    : clipInfo?.HasPlayableSidecar == true
                        ? "发现旁边的导出序列/视频，序列播放将使用它们。"
                        : "未检出可解码的セル动画；可从 CSP 导出序列帧或视频作为后备。";
                var title = value.HasCutId ? $"{value.CutId} · {value.Source}" : $"未识别 · {value.Source}（{value.Message}）";
                PreviewCaption = $"{title} · CLIP 预览 · 时长 {duration} · {notes} {playHint}";
            }
            else if (value.IsImage)
            {
                PreviewImage = new Bitmap(value.FullPath);
            }
            else
            {
                PreviewCaption = $"{PreviewCaption}（非图片文件）";
                OnPropertyChanged(nameof(HasPreviewImage));
                return;
            }
        }
        catch
        {
            if (version == _previewLoadVersion)
            {
                PreviewCaption = $"{PreviewCaption}（无法加载预览）";
            }
        }

        if (version == _previewLoadVersion)
        {
            OnPropertyChanged(nameof(HasPreviewImage));
        }
    }

    partial void OnSourcePathChanged(string value)
    {
        if (_currentSessionId is not null && value != _sessionSourcePath)
        {
            InvalidateScanSession();
            StatusMessage = IsFolderProject
                ? "素材目录已改变，请刷新列表后再执行重命名、归档或导出。"
                : "素材目录已改变，请重新扫描后再执行重命名、归档或导出。";
        }

        ScanCommand.NotifyCanExecuteChanged();
        OpenSettingsCommand.NotifyCanExecuteChanged();
        ExportProjectConfigCommand.NotifyCanExecuteChanged();
        ImportProjectConfigCommand.NotifyCanExecuteChanged();
    }

    partial void OnScanRecursiveChanged(bool value)
    {
        if (_currentSessionId is not null && value != _sessionRecursive)
        {
            InvalidateScanSession();
            StatusMessage = "扫描范围已改变，请重新扫描后再执行重命名、归档或导出。";
        }
    }

    partial void OnIsBusyChanged(bool value) => NotifyCommandsChanged();

    partial void OnMissingCutFromChanged(int value) => DetectMissingCutsCommand.NotifyCanExecuteChanged();

    partial void OnMissingCutToChanged(int value) => DetectMissingCutsCommand.NotifyCanExecuteChanged();

    partial void OnInsertAfterCutChanged(int value) => InsertCutCommand.NotifyCanExecuteChanged();
}

public sealed partial class PreviewRowViewModel : ObservableObject
{
    public PreviewRowViewModel(
        string cutId,
        CutNumber? parsedCut,
        string fullPath,
        string source,
        string target,
        string status,
        string message,
        int? episode = null,
        int? scene = null,
        string? assetTypeLabel = null,
        bool isPlaceholder = false,
        bool isMissingCut = false,
        double? playbackSeconds = null,
        string? note = null,
        Guid? assetId = null,
        bool isManuallyEdited = false,
        Guid? cardId = null)
    {
        CutId = cutId;
        ParsedCut = parsedCut;
        FullPath = fullPath;
        Source = source;
        Target = target;
        Status = status;
        Message = message;
        Episode = episode;
        Scene = scene;
        AssetTypeLabel = assetTypeLabel ?? "—";
        IsPlaceholder = isPlaceholder;
        IsMissingCut = isMissingCut;
        PlaybackSeconds = playbackSeconds;
        Note = note ?? string.Empty;
        AssetId = assetId ?? Guid.Empty;
        CardId = cardId ?? Guid.Empty;
        IsManuallyEdited = isManuallyEdited;
        IsImage = ImagePreviewSupport.IsPreviewableFile(fullPath)
                  || fullPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
    }

    public Guid AssetId { get; }

    public Guid CardId { get; }

    public double? PlaybackSeconds { get; }

    public string CutId { get; }

    public CutNumber? ParsedCut { get; }

    public int? Episode { get; }

    public int? Scene { get; }

    public string AssetTypeLabel { get; }

    public bool IsPlaceholder { get; }

    public bool IsMissingCut { get; }

    public string Note { get; }

    public bool IsManuallyEdited { get; }

    public int? ReorderCut => ParsedCut?.Cut;

    public string DisplayCutId => HasCutId ? CutId : "（未识别）";

    public string EpisodeDisplay => Episode is > 0 ? $"EP{Episode.Value:D2}" : "—";

    public string SceneDisplay => Scene is > 0 ? $"S{Scene.Value:D2}" : "—";

    public bool HasCutId => !string.IsNullOrWhiteSpace(CutId);

    public string FullPath { get; }

    public bool IsImage { get; }

    public string Source { get; }

    public string Target { get; }

    public string Status { get; }

    public string StatusDisplay => Status switch
    {
        "Ready" => "可执行",
        "AlreadyNamed" => "已规范",
        "Conflict" => "冲突",
        "Skipped" => "跳过",
        "Unrecognized" => "未识别",
        "PendingInsert" => "待建卡",
        "MissingCut" => "缺卡",
        "AlreadyInPlace" => "已在位",
        "Pending" => "待处理",
        _ => Status
    };

    public string Message { get; }

    public string NoteDisplay => string.IsNullOrWhiteSpace(Note) ? "—" : Note;

    public bool IsDropTarget { get; private set; }

    public bool IsRowSelected { get; private set; }

    public bool IsLinkHighlighted { get; private set; }

    public IBrush RowBackgroundBrush =>
        IsDropTarget ? new SolidColorBrush(Color.Parse("#64B5F6"))
        : IsLinkHighlighted ? new SolidColorBrush(Color.Parse("#C8E6C9"))
        : IsRowSelected ? new SolidColorBrush(Color.Parse("#90CAF9"))
        : IsMissingCut ? new SolidColorBrush(Color.Parse("#F8E6E6"))
        : IsPlaceholder ? Brushes.White
        : new SolidColorBrush(Color.Parse("#E0E0E0"));

    public void SetVisualState(bool isSelected, bool isLinked, bool isDropTarget)
    {
        IsRowSelected = isSelected;
        IsLinkHighlighted = isLinked;
        IsDropTarget = isDropTarget;
        OnPropertyChanged(nameof(RowBackgroundBrush));
    }

    public void SetDropTarget(bool isDropTarget)
    {
        if (IsDropTarget == isDropTarget)
        {
            return;
        }

        IsDropTarget = isDropTarget;
        OnPropertyChanged(nameof(RowBackgroundBrush));
    }

    public PreviewRowViewModel WithEdits(
        string cutId,
        CutNumber? parsedCut,
        string fullPath,
        string source,
        string target,
        string status,
        string message,
        int? episode,
        int? scene,
        string? assetTypeLabel,
        bool isPlaceholder,
        bool isMissingCut,
        string note,
        double? playbackSeconds,
        Guid assetId,
        bool isManuallyEdited = false) =>
        new(
            cutId,
            parsedCut,
            fullPath,
            source,
            target,
            status,
            message,
            episode,
            scene,
            assetTypeLabel,
            isPlaceholder,
            isMissingCut,
            playbackSeconds,
            note,
            assetId,
            isManuallyEdited,
            CardId);

    public static PreviewRowViewModel FromCatalog(CutLab.App.Services.CutCatalogEntry entry)
    {
        CutNumber? parsed = null;
        if (entry.Episode is > 0 && entry.Scene is > 0 && entry.Cut is > 0)
        {
            parsed = new CutNumber(entry.Episode.Value, entry.Scene.Value, entry.Cut.Value, entry.InsertSuffix);
        }

        return new PreviewRowViewModel(
            entry.CutId,
            parsed,
            entry.SourcePath,
            string.IsNullOrWhiteSpace(entry.SourceName)
                ? (string.IsNullOrWhiteSpace(entry.SourcePath) ? "（待添加素材）" : Path.GetFileName(entry.SourcePath))
                : entry.SourceName,
            entry.TargetDisplay,
            entry.Status,
            entry.Message,
            entry.Episode,
            entry.Scene,
            entry.AssetTypeLabel,
            entry.IsPlaceholder,
            entry.IsMissingCut,
            note: entry.Note,
            assetId: entry.AssetId == Guid.Empty ? Guid.NewGuid() : entry.AssetId,
            isManuallyEdited: entry.IsManuallyEdited);
    }

    public static PreviewRowViewModel FromInventory(ScanInventoryItem item, string? note = null) =>
        new(
            item.CutId,
            item.ParsedCut,
            item.SourcePath.Value,
            string.IsNullOrWhiteSpace(item.SourcePath.Value)
                ? "（待添加素材）"
                : Path.GetFileName(item.SourcePath.Value),
            item.TargetDisplay,
            item.Status,
            item.Message,
            item.Episode,
            item.Scene,
            item.AssetTypeLabel,
            item.IsPlaceholder,
            item.IsMissingCut,
            note: note,
            assetId: item.AssetId);

    public static PreviewRowViewModel FromRename(RenamePlanItem item) =>
        new(
            string.Empty,
            null,
            item.SourcePath.Value,
            Path.GetFileName(item.SourcePath.Value),
            item.ProposedFileName.Value,
            item.Status.ToString(),
            item.Message ?? string.Empty,
            assetId: item.AssetId);

    public static PreviewRowViewModel FromArchive(ArchivePlanItem item) =>
        new(
            string.Empty,
            null,
            item.SourcePath?.Value ?? string.Empty,
            item.SourcePath is null ? "(建目录)" : Path.GetFileName(item.SourcePath.Value.Value),
            item.TargetPath.Value,
            item.Status.ToString(),
            item.Message ?? string.Empty);
}
