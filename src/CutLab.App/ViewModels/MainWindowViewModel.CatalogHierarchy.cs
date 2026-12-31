namespace CutLab.App.ViewModels;

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CutLab.App.Services;
using CutLab.Domain.ValueObjects;

public partial class MainWindowViewModel
{
    private readonly Stack<string> _editUndoStack = new();
    private readonly Stack<string> _editRedoStack = new();
    private readonly Stack<CutLab.Domain.Cuts.CutPlan> _cutPlanUndoStack = new();
    private readonly Stack<CutLab.Domain.Cuts.CutPlan> _cutPlanRedoStack = new();
    private bool _suppressHierarchySelection;
    private bool _suppressVisibleRebuild;
    private bool _loadingCatalog;

    // 卡目录所属的素材文件夹，只在扫描成功、新建项目或加载卡目录时更新，与输入框的临时文字分开。
    private string _catalogSourcePath = string.Empty;

    public ObservableCollection<HierarchyNodeViewModel> HierarchyRoots { get; } = [];

    public ObservableCollection<PreviewRowViewModel> VisiblePreviewItems { get; } = [];

    [ObservableProperty]
    private HierarchyNodeViewModel? _selectedHierarchyNode;

    [ObservableProperty]
    private string _selectedCutNote = string.Empty;

    [ObservableProperty]
    private string _selectedCutEpisodeText = string.Empty;

    [ObservableProperty]
    private string _selectedCutSceneText = string.Empty;

    [ObservableProperty]
    private string _selectedCutNumberText = string.Empty;

    [ObservableProperty]
    private string _selectedCutIdText = string.Empty;

    [ObservableProperty]
    private string _selectedCutSourcePath = string.Empty;

    [ObservableProperty]
    private bool _hasSelectedCut;

    [ObservableProperty]
    private bool _canUndoEdit;

    [ObservableProperty]
    private bool _canRedoEdit;

    partial void OnSelectedHierarchyNodeChanged(HierarchyNodeViewModel? value)
    {
        if (_suppressHierarchySelection)
        {
            return;
        }

        if (value is not null
            && value.Kind != HierarchyNodeKind.Scene
            && value.Kind != HierarchyNodeKind.Unrecognized)
        {
            var onlyScene = PreferSingleSceneNode(value);
            if (!ReferenceEquals(onlyScene, value))
            {
                _suppressHierarchySelection = true;
                try
                {
                    SelectedHierarchyNode = onlyScene;
                }
                finally
                {
                    _suppressHierarchySelection = false;
                }
            }
        }

        RebuildVisiblePreviewItems();
        KeepSelectedPreviewRowVisible();
        NotifyShotListScopeChanged();
    }

    private void InitializeCatalogUi()
    {
        PreviewItems.CollectionChanged -= OnPreviewItemsCollectionChanged;
        PreviewItems.CollectionChanged += OnPreviewItemsCollectionChanged;
        VisiblePreviewItems.CollectionChanged += (_, _) => NotifyShotListScopeChanged();
    }

    private void OnPreviewItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_suppressVisibleRebuild || _loadingCatalog)
        {
            return;
        }

        RebuildHierarchyTree();
        RebuildVisiblePreviewItems();
        KeepSelectedPreviewRowVisible();
    }

    private void LoadCatalogForCurrentProject()
    {
        if (_currentProjectId is null)
        {
            return;
        }

        var document = _cutCatalogStore.Load(_currentProjectId.Value.Value);
        _catalogSourcePath = document?.SourcePath ?? string.Empty;
        SourcePath = _catalogSourcePath;
        var sourceHint = string.IsNullOrWhiteSpace(_catalogSourcePath) ? "，请选择素材文件夹后扫描" : string.Empty;

        if (document is null || document.Entries.Count == 0)
        {
            HierarchyRoots.Clear();
            VisiblePreviewItems.Clear();
            StatusMessage = $"当前项目：{SelectedProject?.Name ?? "未命名"}（尚无卡目录，可扫描导入或新建卡{sourceHint}）";
            UpdateEditUndoState();
            return;
        }

        _loadingCatalog = true;
        try
        {
            PreviewItems.Clear();
            foreach (var entry in document.Entries)
            {
                PreviewItems.Add(PreviewRowViewModel.FromCatalog(entry));
            }
        }
        finally
        {
            _loadingCatalog = false;
        }

        RebuildHierarchyTree();
        RebuildVisiblePreviewItems();
        KeepSelectedPreviewRowVisible();
        StatusMessage = $"已恢复卡目录：{PreviewItems.Count} 张（来自上次管理/扫描）";
        UpdateEditUndoState();
    }

    private void PersistCurrentCatalog(string? sourcePathOverride = null)
    {
        if (_currentProjectId is null)
        {
            return;
        }

        if (_usingCutPlan)
        {
            // 保存可以在后台完成。刷新文件树和按钮状态必须留在当前线程，否则 Avalonia 会因跨线程访问退出。
            Task.Run(() => PersistCutPlanAsync()).GetAwaiter().GetResult();
            RefreshUnmountedFiles();
            RefreshScannedFiles();
            return;
        }

        var document = new CutCatalogDocument
        {
            ProjectId = _currentProjectId.Value.Value,
            SourcePath = sourcePathOverride ?? _catalogSourcePath,
            Entries = PreviewItems.Select(ToCatalogEntry).ToList()
        };
        _cutCatalogStore.Save(document);
    }

    private static CutCatalogEntry ToCatalogEntry(PreviewRowViewModel row) =>
        new()
        {
            AssetId = row.AssetId,
            CutId = row.CutId,
            Episode = row.Episode,
            Scene = row.Scene,
            Cut = row.ParsedCut?.Cut,
            InsertSuffix = row.ParsedCut?.InsertSuffix,
            SourcePath = row.FullPath,
            SourceName = row.Source,
            TargetDisplay = row.Target,
            Status = row.Status,
            Message = row.Message,
            AssetTypeLabel = row.AssetTypeLabel,
            Note = row.Note,
            IsPlaceholder = row.IsPlaceholder,
            IsMissingCut = row.IsMissingCut,
            IsManuallyEdited = row.IsManuallyEdited
        };

    private void PushEditUndoSnapshot()
    {
        if (_usingCutPlan && _currentCutPlan is not null)
        {
            _cutPlanUndoStack.Push(_currentCutPlan.Clone());
            _cutPlanRedoStack.Clear();
            UpdateEditUndoState();
            return;
        }

        var snapshot = JsonSerializer.Serialize(PreviewItems.Select(ToCatalogEntry).ToList());
        _editUndoStack.Push(snapshot);
        _editRedoStack.Clear();
        UpdateEditUndoState();
    }

    private void DiscardLatestEditUndoSnapshot()
    {
        if (_usingCutPlan && _cutPlanUndoStack.Count > 0)
        {
            _cutPlanUndoStack.Pop();
        }
        else if (_editUndoStack.Count > 0)
        {
            _editUndoStack.Pop();
        }

        UpdateEditUndoState();
    }

    private void UpdateEditUndoState()
    {
        CanUndoEdit = _cutPlanUndoStack.Count > 0 || _editUndoStack.Count > 0 || UndoableCount > 0;
        CanRedoEdit = _cutPlanRedoStack.Count > 0 || _editRedoStack.Count > 0;
        UndoEditCommand.NotifyCanExecuteChanged();
        RedoEditCommand.NotifyCanExecuteChanged();
    }

    private void ClearEditUndoStacks()
    {
        _editUndoStack.Clear();
        _editRedoStack.Clear();
        _cutPlanUndoStack.Clear();
        _cutPlanRedoStack.Clear();
        UpdateEditUndoState();
    }

    /// <summary>
    /// 卡号重排和归档的预览会用只含文件名的行替换列表。
    /// 这里按路径把原来的卡号、集、场、说明和手动修改标记补回去，避免树形列表把它们当成未识别。
    /// </summary>
    private void ReattachCatalogIdentity(IReadOnlyList<PreviewRowViewModel> previousRows)
    {
        if (previousRows.Count == 0 || PreviewItems.Count == 0)
        {
            RebuildHierarchyTree();
            RebuildVisiblePreviewItems();
            return;
        }

        var byPath = previousRows
            .Where(row => !string.IsNullOrWhiteSpace(row.FullPath))
            .GroupBy(row => row.FullPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        _suppressVisibleRebuild = true;
        try
        {
            for (var i = 0; i < PreviewItems.Count; i++)
            {
                var row = PreviewItems[i];
                if (string.IsNullOrWhiteSpace(row.FullPath)
                    || !byPath.TryGetValue(row.FullPath, out var previous))
                {
                    continue;
                }

                PreviewItems[i] = previous.WithEdits(
                    previous.CutId,
                    previous.ParsedCut,
                    row.FullPath,
                    row.Source,
                    row.Target,
                    row.Status,
                    row.Message,
                    previous.Episode,
                    previous.Scene,
                    previous.AssetTypeLabel ?? row.AssetTypeLabel,
                    previous.IsPlaceholder,
                    previous.IsMissingCut,
                    previous.Note,
                    previous.PlaybackSeconds,
                    previous.AssetId,
                    previous.IsManuallyEdited);
            }

            foreach (var previous in previousRows)
            {
                if ((previous.IsPlaceholder || string.IsNullOrWhiteSpace(previous.FullPath))
                    && !PreviewItems.Contains(previous))
                {
                    PreviewItems.Add(previous);
                }
            }
        }
        finally
        {
            _suppressVisibleRebuild = false;
        }

        RebuildHierarchyTree();
        RebuildVisiblePreviewItems();
    }

    private void RestoreCatalogSnapshot(string snapshot)
    {
        var entries = JsonSerializer.Deserialize<List<CutCatalogEntry>>(snapshot) ?? [];
        _suppressVisibleRebuild = true;
        try
        {
            PreviewItems.Clear();
            foreach (var entry in entries)
            {
                PreviewItems.Add(PreviewRowViewModel.FromCatalog(entry));
            }
        }
        finally
        {
            _suppressVisibleRebuild = false;
        }

        PersistCurrentCatalog();
        RebuildHierarchyTree();
        RebuildVisiblePreviewItems();
        SyncSelectedCutEditorFromRow(SelectedPreviewRow);
    }

    [RelayCommand(CanExecute = nameof(CanUndoEditAction))]
    private async Task UndoEditAsync()
    {
        if (_usingCutPlan && _currentCutPlan is not null && _cutPlanUndoStack.Count > 0)
        {
            _cutPlanRedoStack.Push(_currentCutPlan.Clone());
            var previous = _cutPlanUndoStack.Pop();
            _currentCutPlan = previous;
            await PersistCutPlanKeepingPlanAsync();
            ShowCutPlan(previous);
            UpdateEditUndoState();
            StatusMessage = "已撤销镜头卡编辑。磁盘文件没有改动。";
            return;
        }

        if (_editUndoStack.Count > 0)
        {
            var previous = _editUndoStack.Pop();
            var current = JsonSerializer.Serialize(PreviewItems.Select(ToCatalogEntry).ToList());
            _editRedoStack.Push(current);
            RestoreCatalogSnapshot(previous);
            UpdateEditUndoState();
            StatusMessage = "已撤销卡目录编辑。";
            return;
        }

        if (CanUndo())
        {
            await UndoAsync();
            UpdateEditUndoState();
        }
    }

    private bool CanUndoEditAction() =>
        !IsBusy && (_cutPlanUndoStack.Count > 0 || _editUndoStack.Count > 0 || UndoableCount > 0);

    [RelayCommand(CanExecute = nameof(CanRedoEditAction))]
    private async Task RedoEditAsync()
    {
        if (_usingCutPlan && _currentCutPlan is not null && _cutPlanRedoStack.Count > 0)
        {
            _cutPlanUndoStack.Push(_currentCutPlan.Clone());
            var restored = _cutPlanRedoStack.Pop();
            _currentCutPlan = restored;
            await PersistCutPlanKeepingPlanAsync();
            ShowCutPlan(restored);
            UpdateEditUndoState();
            StatusMessage = "已重做镜头卡编辑。磁盘文件没有改动。";
            return;
        }

        if (_editRedoStack.Count == 0)
        {
            return;
        }

        var next = _editRedoStack.Pop();
        var current = JsonSerializer.Serialize(PreviewItems.Select(ToCatalogEntry).ToList());
        _editUndoStack.Push(current);
        RestoreCatalogSnapshot(next);
        UpdateEditUndoState();
        StatusMessage = "已重做卡目录编辑。";
    }

    private bool CanRedoEditAction() => !IsBusy && (_cutPlanRedoStack.Count > 0 || _editRedoStack.Count > 0);

    [RelayCommand(CanExecute = nameof(CanSaveSelectedCut))]
    private async Task SaveSelectedCutEdits()
    {
        if (SelectedPreviewRow is null || _currentProjectId is null)
        {
            return;
        }

        PushEditUndoSnapshot();

        var episode = ParsePositiveInt(SelectedCutEpisodeText);
        var scene = ParsePositiveInt(SelectedCutSceneText);
        var cut = ParsePositiveInt(SelectedCutNumberText);
        CutNumber? parsed = null;
        var cutId = (SelectedCutIdText ?? string.Empty).Trim();
        if (episode is > 0 && scene is > 0 && cut is > 0)
        {
            parsed = new CutNumber(
                episode.Value,
                scene.Value,
                cut.Value,
                SelectedPreviewRow.ParsedCut?.InsertSuffix);
            cutId = parsed.ToString();
        }

        var status = SelectedPreviewRow.Status;
        var message = SelectedPreviewRow.Message;
        if (parsed is not null && (status == "Unrecognized" || SelectedPreviewRow.Episode is null || SelectedPreviewRow.Scene is null))
        {
            status = "Pending";
            message = "已在软件中指定集、场、卡号。";
        }

        var note = SelectedCutNote ?? string.Empty;
        var sourcePath = string.IsNullOrWhiteSpace(SelectedCutSourcePath)
            ? SelectedPreviewRow.FullPath
            : SelectedCutSourcePath.Trim();

        if (_usingCutPlan && _currentCutPlan is not null)
        {
            var card = FindCardForRow(SelectedPreviewRow);
            if (card is not null)
            {
                if (parsed is not null)
                {
                    var changed = _currentCutPlan.ChangeCutNumber(card.Id, parsed.Value);
                    if (changed.IsFailure)
                    {
                        DiscardLatestEditUndoSnapshot();
                        StatusMessage = changed.Error ?? "改号失败。";
                        return;
                    }
                }

                _currentCutPlan.UpdateCardNote(card.Id, note);
                if (!string.IsNullOrWhiteSpace(sourcePath)
                    && File.Exists(sourcePath)
                    && !string.Equals(sourcePath, SelectedPreviewRow.FullPath, StringComparison.OrdinalIgnoreCase))
                {
                    await TryMountFileOntoCardAsync(card, sourcePath);
                    card = FindCardForRow(SelectedPreviewRow) ?? card;
                }

                PersistCurrentCatalog();
                ShowCutPlan(_currentCutPlan);
                StatusMessage = $"已保存卡「{card.CutNumber}」的修改。";
                return;
            }
        }

        // 绑定到真实存在的文件后，这张卡就不再是空卡。
        var isPlaceholder = SelectedPreviewRow.IsPlaceholder;
        if (isPlaceholder && !string.IsNullOrWhiteSpace(sourcePath) && File.Exists(sourcePath))
        {
            isPlaceholder = false;
            status = "Pending";
            message = "已绑定素材文件。";
        }

        var replacement = SelectedPreviewRow.WithEdits(
            cutId,
            parsed,
            sourcePath,
            string.IsNullOrWhiteSpace(sourcePath) ? SelectedPreviewRow.Source : Path.GetFileName(sourcePath),
            SelectedPreviewRow.Target,
            status,
            message,
            episode,
            scene,
            SelectedPreviewRow.AssetTypeLabel,
            isPlaceholder,
            SelectedPreviewRow.IsMissingCut,
            note,
            SelectedPreviewRow.PlaybackSeconds,
            SelectedPreviewRow.AssetId,
            isManuallyEdited: true);

        ReplacePreviewRow(SelectedPreviewRow, replacement);
        PersistCurrentCatalog();
        RebuildHierarchyTree();
        RebuildVisiblePreviewItems();
        SelectedPreviewRow = replacement;
        StatusMessage = $"已保存卡「{replacement.DisplayCutId}」的修改。";
    }

    private bool CanSaveSelectedCut() => !IsBusy && HasSelectedCut && _currentProjectId is not null;

    [RelayCommand(CanExecute = nameof(CanAddCut))]
    private void AddCut()
    {
        if (_currentProjectId is null)
        {
            StatusMessage = "请先选择或创建项目。";
            return;
        }

        PushEditUndoSnapshot();

        var episode = SelectedHierarchyNode?.Episode
                      ?? ParsePositiveInt(SelectedCutEpisodeText)
                      ?? 1;
        var scene = SelectedHierarchyNode?.Scene
                    ?? ParsePositiveInt(SelectedCutSceneText)
                    ?? 1;
        if (SelectedHierarchyNode?.Kind == HierarchyNodeKind.Unrecognized)
        {
            episode = 1;
            scene = 1;
        }

        var nextCut = (_usingCutPlan && _currentCutPlan is not null
                ? _currentCutPlan.Cards
                    .Where(card => card.CutNumber.Episode == episode && card.CutNumber.Scene == scene)
                    .Select(card => card.CutNumber.Cut)
                : PreviewItems
                    .Where(row => row.Episode == episode && row.Scene == scene && row.ParsedCut is not null)
                    .Select(row => row.ParsedCut!.Value.Cut))
            .DefaultIfEmpty(0)
            .Max() + 1;

        var cutNumber = new CutNumber(episode, scene, nextCut);
        if (_usingCutPlan && _currentCutPlan is not null)
        {
            var added = _currentCutPlan.AddCard(cutNumber);
            if (added.IsFailure)
            {
                DiscardLatestEditUndoSnapshot();
                StatusMessage = added.Error ?? "新建卡失败。";
                return;
            }
        }

        var row = new PreviewRowViewModel(
            cutNumber.ToString(),
            cutNumber,
            string.Empty,
            "（待添加素材）",
            cutNumber.ToString(),
            "PendingInsert",
            "在软件中新建的卡，可补充路径与说明。",
            episode,
            scene,
            "动画",
            isPlaceholder: true,
            note: string.Empty,
            assetId: Guid.NewGuid(),
            isManuallyEdited: true);

        if (_usingCutPlan && _currentCutPlan is not null)
        {
            PersistCurrentCatalog();
            ShowCutPlan(_currentCutPlan);
            SelectHierarchyFor(episode, scene, unrecognized: false);
            RebuildVisiblePreviewItems();
            NotifyShotListScopeChanged();
            SelectedPreviewRow = VisiblePreviewItems.FirstOrDefault(item => item.ParsedCut == cutNumber)
                                 ?? VisiblePreviewItems.FirstOrDefault();
            StatusMessage = $"已新建卡 {cutNumber}。可在右侧补充说明或挂载素材。";
            return;
        }

        PreviewItems.Add(row);
        PersistCurrentCatalog();
        RebuildHierarchyTree();
        SelectHierarchyFor(episode, scene, unrecognized: false);
        RebuildVisiblePreviewItems();
        SelectedPreviewRow = row;
        StatusMessage = $"已新建卡 {cutNumber}。可在右侧补充说明或素材路径。";
    }

    private bool CanAddCut() => !IsBusy && _currentProjectId is not null;

    [RelayCommand(CanExecute = nameof(CanRemoveSelectedCut))]
    private async Task RemoveSelectedCutAsync()
    {
        if (SelectedPreviewRow is null || _currentProjectId is null)
        {
            return;
        }

        var label = SelectedPreviewRow.DisplayCutId;
        var confirmed = await _windowService.ConfirmAsync(
            "从目录移除卡",
            $"确定从 CutLab 卡目录移除「{label}」吗？\n不会删除磁盘上的原文件。");
        if (!confirmed)
        {
            return;
        }

        PushEditUndoSnapshot();
        if (_usingCutPlan && _currentCutPlan is not null)
        {
            var card = FindCardForRow(SelectedPreviewRow);
            if (card is not null)
            {
                _currentCutPlan.RemoveCard(card.Id);
            }
        }

        if (_usingCutPlan && _currentCutPlan is not null)
        {
            PersistCurrentCatalog();
            ShowCutPlan(_currentCutPlan);
            StatusMessage = $"已移除「{label}」。原文件仍在磁盘上，并回到未挂载列表。";
            return;
        }

        PreviewItems.Remove(SelectedPreviewRow);
        PersistCurrentCatalog();
        RebuildHierarchyTree();
        RebuildVisiblePreviewItems();
        SelectedPreviewRow = VisiblePreviewItems.FirstOrDefault();
        StatusMessage = $"已从目录移除「{label}」（原文件未删除）。";
    }

    private bool CanRemoveSelectedCut() => !IsBusy && HasSelectedCut;

    [RelayCommand(CanExecute = nameof(CanPickCutSource))]
    private async Task PickCutSourceFileAsync()
    {
        if (SelectedPreviewRow is null)
        {
            return;
        }

        var path = await _fileDialogService.OpenAnyFileAsync(
            "选择该卡对应的素材文件",
            ["*.clip", "*.png", "*.jpg", "*.jpeg", "*.psd", "*.*"]);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        SelectedCutSourcePath = path;
        if (_usingCutPlan && _currentCutPlan is not null && SelectedPreviewRow is not null)
        {
            var card = FindCardForRow(SelectedPreviewRow);
            if (card is null)
            {
                StatusMessage = "请先选中要挂载的镜头卡。";
                return;
            }

            await TryMountFileOntoCardAsync(card, path);
            return;
        }

        await SaveSelectedCutEdits();
    }

    private bool CanPickCutSource() => !IsBusy && HasSelectedCut;

        [RelayCommand(CanExecute = nameof(CanOpenPlaybackWindow))]
    private async Task OpenPlaybackWindowAsync()
    {
        var source = VisiblePreviewItems.Count > 0
            ? VisiblePreviewItems.ToList()
            : PreviewItems.ToList();
        StatusMessage = "正在准备独立播放，窗口可以继续操作。";
        var frames = await Task.Run(() => BuildSequenceFramesFrom(source));
        if (frames.Count == 0)
        {
            StatusMessage = "没有可播放的内容。请先给卡挂上图片或 .clip。";
            return;
        }

        StopSequencePlaybackInternal();
        var title = SelectedHierarchyNode is null
            ? "序列播放"
            : $"序列播放 · {SelectedHierarchyNode.DisplayTitle}";
        _windowService.ShowPlaybackWindow(frames, title);
        StatusMessage = $"已打开独立播放窗口（{frames.Count} 帧）。";
    }

    private bool CanOpenPlaybackWindow() =>
        !IsBusy && (PreviewItems.Count > 0 || VisiblePreviewItems.Count > 0);

private void RebuildHierarchyTree()
    {
        var previousKind = SelectedHierarchyNode?.Kind;
        var previousEpisode = SelectedHierarchyNode?.Episode;
        var previousScene = SelectedHierarchyNode?.Scene;

        HierarchyRoots.Clear();

        var animationName = string.IsNullOrWhiteSpace(SelectedProject?.Name) ? "全部卡" : SelectedProject!.Name;
        var root = new HierarchyNodeViewModel(HierarchyNodeKind.Root, animationName, cutCount: PreviewItems.Count);
        HierarchyRoots.Add(root);

        var recognized = PreviewItems
            .Where(row => row.Status != "Unrecognized" && row.Episode is > 0 && row.Scene is > 0)
            .ToList();
        var unrecognized = PreviewItems
            .Where(row => row.Status == "Unrecognized" || row.Episode is null || row.Scene is null)
            .ToList();

        foreach (var episodeGroup in recognized
                     .GroupBy(row => row.Episode!.Value)
                     .OrderBy(group => group.Key))
        {
            var episodeNode = new HierarchyNodeViewModel(
                HierarchyNodeKind.Episode,
                $"第 {episodeGroup.Key} 集",
                episode: episodeGroup.Key,
                cutCount: episodeGroup.Count());
            root.Children.Add(episodeNode);

            foreach (var sceneGroup in episodeGroup
                         .GroupBy(row => row.Scene!.Value)
                         .OrderBy(group => group.Key))
            {
                var sceneNode = new HierarchyNodeViewModel(
                    HierarchyNodeKind.Scene,
                    $"第 {sceneGroup.Key} 场",
                    episode: episodeGroup.Key,
                    scene: sceneGroup.Key,
                    cutCount: sceneGroup.Count());
                episodeNode.Children.Add(sceneNode);
            }
        }

        if (unrecognized.Count > 0)
        {
            root.Children.Add(new HierarchyNodeViewModel(
                HierarchyNodeKind.Unrecognized,
                "未识别",
                cutCount: unrecognized.Count));
        }

        _suppressHierarchySelection = true;
        try
        {
            var restored = FindHierarchyNode(previousKind, previousEpisode, previousScene) ?? root;
            SelectedHierarchyNode = PreferSingleSceneNode(restored);
        }
        finally
        {
            _suppressHierarchySelection = false;
        }
    }

    private HierarchyNodeViewModel PreferSingleSceneNode(HierarchyNodeViewModel restored)
    {
        if (restored.Kind == HierarchyNodeKind.Unrecognized)
        {
            return restored;
        }

        var scenes = EnumerateSceneNodes().Take(2).ToList();
        return scenes.Count == 1 ? scenes[0] : restored;
    }

    private IEnumerable<HierarchyNodeViewModel> EnumerateSceneNodes()
    {
        foreach (var root in HierarchyRoots)
        {
            foreach (var episodeNode in root.Children)
            {
                foreach (var sceneNode in episodeNode.Children)
                {
                    if (sceneNode.Kind == HierarchyNodeKind.Scene)
                    {
                        yield return sceneNode;
                    }
                }
            }
        }
    }

    private int CountHierarchyScenes() => EnumerateSceneNodes().Count();

    private void NotifyShotListScopeChanged()
    {
        OnPropertyChanged(nameof(ShotListTitle));
        OnPropertyChanged(nameof(ShowShotListSceneHint));
        OnPropertyChanged(nameof(ShotListSceneHint));
    }

    private void KeepSelectedPreviewRowVisible()
    {
        if (SelectedPreviewRow is not null && VisiblePreviewItems.Contains(SelectedPreviewRow))
        {
            return;
        }

        SelectedPreviewRow = VisiblePreviewItems.FirstOrDefault();
    }

    private HierarchyNodeViewModel? FindHierarchyNode(
        HierarchyNodeKind? kind,
        int? episode,
        int? scene)
    {
        if (kind is null || HierarchyRoots.Count == 0)
        {
            return HierarchyRoots.FirstOrDefault();
        }

        foreach (var root in HierarchyRoots)
        {
            if (kind == HierarchyNodeKind.Root)
            {
                return root;
            }

            foreach (var child in root.Children)
            {
                if (kind == HierarchyNodeKind.Unrecognized
                    && child.Kind == HierarchyNodeKind.Unrecognized)
                {
                    return child;
                }

                if (kind == HierarchyNodeKind.Episode
                    && child.Kind == HierarchyNodeKind.Episode
                    && child.Episode == episode)
                {
                    return child;
                }

                if (kind == HierarchyNodeKind.Scene)
                {
                    foreach (var sceneNode in child.Children)
                    {
                        if (sceneNode.Episode == episode && sceneNode.Scene == scene)
                        {
                            return sceneNode;
                        }
                    }
                }
            }
        }

        return HierarchyRoots.FirstOrDefault();
    }

    private void SelectHierarchyFor(int episode, int scene, bool unrecognized)
    {
        _suppressHierarchySelection = true;
        try
        {
            if (unrecognized)
            {
                SelectedHierarchyNode = FindHierarchyNode(HierarchyNodeKind.Unrecognized, null, null);
            }
            else
            {
                SelectedHierarchyNode = FindHierarchyNode(HierarchyNodeKind.Scene, episode, scene)
                                        ?? FindHierarchyNode(HierarchyNodeKind.Episode, episode, null)
                                        ?? HierarchyRoots.FirstOrDefault();
            }
        }
        finally
        {
            _suppressHierarchySelection = false;
        }
    }

    private void RebuildVisiblePreviewItems()
    {
        var filter = SelectedHierarchyNode;
        VisiblePreviewItems.Clear();
        if (filter is null)
        {
            NotifyShotListScopeChanged();
            return;
        }

        foreach (var row in PreviewItems)
        {
            var unrecognized = row.Status == "Unrecognized"
                               || row.Episode is null
                               || row.Scene is null;
            if (filter.MatchesCut(row.Episode, row.Scene, unrecognized))
            {
                VisiblePreviewItems.Add(row);
            }
        }

        NotifyShotListScopeChanged();
    }

    private void ReplacePreviewRow(PreviewRowViewModel oldRow, PreviewRowViewModel newRow)
    {
        var index = PreviewItems.IndexOf(oldRow);
        if (index < 0)
        {
            PreviewItems.Add(newRow);
            return;
        }

        PreviewItems[index] = newRow;
    }

    private void SyncSelectedCutEditorFromRow(PreviewRowViewModel? row)
    {
        HasSelectedCut = row is not null;
        if (row is null)
        {
            SelectedCutNote = string.Empty;
            SelectedCutEpisodeText = string.Empty;
            SelectedCutSceneText = string.Empty;
            SelectedCutNumberText = string.Empty;
            SelectedCutIdText = string.Empty;
            SelectedCutSourcePath = string.Empty;
            return;
        }

        SelectedCutNote = row.Note;
        SelectedCutEpisodeText = row.Episode?.ToString() ?? string.Empty;
        SelectedCutSceneText = row.Scene?.ToString() ?? string.Empty;
        SelectedCutNumberText = row.ParsedCut?.Cut.ToString() ?? string.Empty;
        SelectedCutIdText = row.CutId;
        SelectedCutSourcePath = row.FullPath;
        SaveSelectedCutEditsCommand.NotifyCanExecuteChanged();
        RemoveSelectedCutCommand.NotifyCanExecuteChanged();
        PickCutSourceFileCommand.NotifyCanExecuteChanged();
        UnmountSelectedCommand.NotifyCanExecuteChanged();
        MountSelectedUnmountedFileCommand.NotifyCanExecuteChanged();
        RelocateSelectedMountCommand.NotifyCanExecuteChanged();
        AddCutCommand.NotifyCanExecuteChanged();
        RefreshSelectedCardMounts();
        AdoptSelectedMountCommand.NotifyCanExecuteChanged();
    }

    private static int? ParsePositiveInt(string? text)
    {
        if (int.TryParse(text?.Trim(), out var value) && value > 0)
        {
            return value;
        }

        return null;
    }
}
