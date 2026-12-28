namespace CutLab.App.ViewModels;

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CutLab.Application.CutPlans;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;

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

public partial class MainWindowViewModel
{
    private readonly LoadCutPlanHandler? _loadCutPlanHandler;
    private readonly MigrateCutPlanHandler? _migrateCutPlanHandler;
    private readonly SaveCutPlanHandler? _saveCutPlanHandler;
    private readonly ApplyScanToCutPlanHandler? _applyScanToCutPlanHandler;
    private readonly FollowMovedFilesHandler? _followMovedFilesHandler;
    private CutPlan? _currentCutPlan;
    private bool _usingCutPlan;

    public ObservableCollection<UnmountedFileViewModel> UnmountedFiles { get; } = [];

    [ObservableProperty]
    private UnmountedFileViewModel? _selectedUnmountedFile;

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

            ShowCutPlan(migrated.Value.Plan);
            StatusMessage = $"已迁移镜头卡：{migrated.Value.CardCount} 张，挂载 {migrated.Value.MountCount} 个。旧卡目录已保留。";
            return;
        }

        var created = CutPlan.Create(_currentProjectId.Value);
        created.SetSourcePath(_catalogSourcePath);
        await _saveCutPlanHandler!.HandleAsync(created);
        ShowCutPlan(created);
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
            StatusMessage = applied.Error ?? "扫描结果未能挂到镜头卡。";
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
                if (card.Mounts.Count == 0)
                {
                    PreviewItems.Add(CreateCardRow(card, mount: null));
                    continue;
                }

                foreach (var mount in card.Mounts)
                {
                    PreviewItems.Add(CreateCardRow(card, mount));
                }
            }

            UnmountedFiles.Clear();
            foreach (var file in plan.UnmountedFiles)
            {
                UnmountedFiles.Add(new UnmountedFileViewModel(file.FilePath.Value, file.Note));
            }
        }
        finally
        {
            _loadingCatalog = false;
        }

        RebuildHierarchyTree();
        RebuildVisiblePreviewItems();
        RebuildCutGallery();
        SelectedPreviewRow = VisiblePreviewItems.FirstOrDefault() ?? PreviewItems.FirstOrDefault();
        StatusMessage = $"已恢复镜头卡：{plan.Cards.Count} 张，未挂载文件 {plan.UnmountedFiles.Count} 个。";
        UpdateEditUndoState();
    }

    private static PreviewRowViewModel CreateCardRow(CutCard card, CutMount? mount)
    {
        var path = mount?.FilePath.Value ?? string.Empty;
        var missing = mount is not null && !File.Exists(path);
        var placeholder = mount is null;
        return new PreviewRowViewModel(
            card.CutNumber.ToString(),
            card.CutNumber,
            path,
            placeholder ? "（待添加素材）" : Path.GetFileName(path),
            card.CutNumber.ToString(),
            missing ? "Missing" : placeholder ? "PendingInsert" : "Pending",
            missing ? "素材失联。" : placeholder ? "尚未挂载素材。" : "已挂载素材。",
            card.CutNumber.Episode,
            card.CutNumber.Scene,
            mount?.AssetTypeLabel,
            isPlaceholder: placeholder,
            note: card.Note,
            assetId: mount?.Id ?? card.Id,
            isManuallyEdited: true);
    }

    private async Task PersistCutPlanAsync()
    {
        if (!_usingCutPlan || _currentCutPlan is null || _saveCutPlanHandler is null)
        {
            return;
        }

        SyncCutPlanFromRows();
        _currentCutPlan.SetSourcePath(_catalogSourcePath);
        await _saveCutPlanHandler.HandleAsync(_currentCutPlan);
        RefreshUnmountedFiles();
    }

    private void SyncCutPlanFromRows()
    {
        if (_currentCutPlan is null || _currentProjectId is null)
        {
            return;
        }

        var rebuilt = CutPlan.Create(_currentProjectId.Value);
        rebuilt.SetSourcePath(_catalogSourcePath);
        foreach (var path in _currentCutPlan.ManuallyUnmountedPaths)
        {
            // Restore keeps the remembered paths; recreate them through the public restore path below.
        }

        var cards = new List<CutCard>();
        foreach (var group in PreviewItems
                     .Where(row => row.ParsedCut is not null)
                     .GroupBy(row => row.ParsedCut!.Value))
        {
            var existing = _currentCutPlan.FindCard(group.Key);
            var mounts = new List<CutMount>();
            foreach (var row in group.Where(row => !string.IsNullOrWhiteSpace(row.FullPath)))
            {
                var previous = existing?.Mounts.FirstOrDefault(mount =>
                    string.Equals(mount.FilePath.Value, row.FullPath, StringComparison.OrdinalIgnoreCase));
                mounts.Add(previous ?? CutMount.Restore(
                    row.AssetId == Guid.Empty ? Guid.NewGuid() : row.AssetId,
                    new FilePath(row.FullPath),
                    row.AssetTypeLabel == "—" ? null : row.AssetTypeLabel,
                    null,
                    MountSource.Manual,
                    mounts.Count == 0,
                    null));
            }

            var note = string.Join(
                "\n",
                group.Select(row => row.Note?.Trim() ?? string.Empty).Where(note => note.Length > 0).Distinct());
            cards.Add(CutCard.Restore(
                existing?.Id ?? Guid.NewGuid(),
                group.Key,
                note,
                existing?.Status ?? CutProductionStatus.Pending,
                mounts));
        }

        var unmounted = PreviewItems
            .Where(row => row.ParsedCut is null && !string.IsNullOrWhiteSpace(row.FullPath))
            .Select(row => new UnmountedFile(new FilePath(row.FullPath), row.Note))
            .Concat(_currentCutPlan.UnmountedFiles.Where(file =>
                PreviewItems.All(row => !string.Equals(row.FullPath, file.FilePath.Value, StringComparison.OrdinalIgnoreCase))
                && cards.All(card => card.Mounts.All(mount =>
                    !string.Equals(mount.FilePath.Value, file.FilePath.Value, StringComparison.OrdinalIgnoreCase)))))
            .ToList();

        _currentCutPlan = CutPlan.Restore(
            _currentCutPlan.Id,
            _currentCutPlan.ProjectId,
            cards,
            _currentCutPlan.ManuallyUnmountedPaths,
            unmounted,
            _catalogSourcePath);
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

    [RelayCommand(CanExecute = nameof(CanUnmountSelected))]
    private async Task UnmountSelectedAsync()
    {
        if (_currentCutPlan is null || SelectedPreviewRow is null || string.IsNullOrWhiteSpace(SelectedPreviewRow.FullPath))
        {
            return;
        }

        var card = FindCardForRow(SelectedPreviewRow);
        if (card is null)
        {
            StatusMessage = "找不到这张卡。";
            return;
        }

        var result = _currentCutPlan.Unmount(card.Id, new FilePath(SelectedPreviewRow.FullPath));
        if (result.IsFailure)
        {
            StatusMessage = result.Error ?? "取消挂载失败。";
            return;
        }

        await PersistCutPlanKeepingPlanAsync();
        ShowCutPlan(_currentCutPlan);
        StatusMessage = "已取消挂载。文件仍在磁盘上，并已记为不再自动挂载。";
    }

    private bool CanUnmountSelected() =>
        _usingCutPlan && !IsBusy && SelectedPreviewRow is not null && !string.IsNullOrWhiteSpace(SelectedPreviewRow.FullPath);

    [RelayCommand(CanExecute = nameof(CanMountSelectedUnmountedFile))]
    private async Task MountSelectedUnmountedFileAsync()
    {
        if (_currentCutPlan is null || SelectedPreviewRow is null || SelectedUnmountedFile is null)
        {
            return;
        }

        var card = FindCardForRow(SelectedPreviewRow);
        if (card is null)
        {
            StatusMessage = "请先选中要挂载的镜头卡。";
            return;
        }

        var mounted = _currentCutPlan.Mount(
            card.Id,
            new FilePath(SelectedUnmountedFile.FullPath),
            SelectedPreviewRow.AssetTypeLabel,
            null,
            MountSource.Manual);
        if (mounted.IsFailure)
        {
            StatusMessage = mounted.Error ?? "挂载失败。";
            return;
        }

        await PersistCutPlanKeepingPlanAsync();
        ShowCutPlan(_currentCutPlan);
        StatusMessage = $"已把「{SelectedUnmountedFile.FileName}」挂到 {card.CutNumber}。";
    }

    private bool CanMountSelectedUnmountedFile() =>
        _usingCutPlan && !IsBusy && SelectedPreviewRow?.ParsedCut is not null && SelectedUnmountedFile is not null;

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
}
