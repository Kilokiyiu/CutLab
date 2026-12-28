namespace CutLab.App.ViewModels;

using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CutLab.App.Services;
using CutLab.Domain.ValueObjects;

public partial class MainWindowViewModel
{
    private DispatcherTimer? _sequenceTimer;
    private List<PreviewRowViewModel> _sequenceFrames = [];
    private int _sequenceIndex;
    private (string ProjectId, string CutKey, string SourcePath)? _activeDrawing;
    private long _drawingSelectionVersion;
    private Task _pendingDrawingWrite = Task.CompletedTask;
    private bool _suppressPreviewSelectionEvents;

    public ObservableCollection<DrawingStrokeViewModel> CurrentDrawingStrokes { get; } = [];

    [ObservableProperty]
    private bool _isDrawModeEnabled;

    [ObservableProperty]
    private bool _isSequencePlaying;

    [ObservableProperty]
    private double _sequenceSecondsPerCut = 2.0;

    [ObservableProperty]
    private string _sequenceStatusText = string.Empty;

    [ObservableProperty]
    private string _drawStrokeColor = "#E74C3C";

    [ObservableProperty]
    private double _drawStrokeWidth = 3;

    public bool HasPreviewImage => PreviewImage is not null;

    partial void OnIsDrawModeEnabledChanged(bool value)
    {
        if (value)
        {
            StopSequencePlaybackInternal();
        }

        NotifyDrawingCommandsChanged();
    }

    private void NotifyDrawingCommandsChanged()
    {
        ToggleDrawModeCommand.NotifyCanExecuteChanged();
        ClearDrawingCommand.NotifyCanExecuteChanged();
        UndoDrawingStrokeCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsSequencePlayingChanged(bool value)
    {
        ToggleSequencePlaybackCommand.NotifyCanExecuteChanged();
        PreviousSequenceFrameCommand.NotifyCanExecuteChanged();
        NextSequenceFrameCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanToggleDrawMode))]
    private void ToggleDrawMode()
    {
        IsDrawModeEnabled = !IsDrawModeEnabled;
        StatusMessage = IsDrawModeEnabled
            ? "绘制模式已开启：在预览区按住鼠标左键标注。"
            : "绘制模式已关闭。";
    }

    [RelayCommand(CanExecute = nameof(CanEditDrawing))]
    private void ClearDrawing()
    {
        if (!CanEditDrawing() || CurrentDrawingStrokes.Count == 0)
        {
            return;
        }

        CurrentDrawingStrokes.Clear();
        _ = SaveActiveDrawingAsync("已清除当前镜头的绘制标注。");
    }

    [RelayCommand(CanExecute = nameof(CanEditDrawing))]
    private void UndoDrawingStroke()
    {
        if (!CanEditDrawing() || CurrentDrawingStrokes.Count == 0)
        {
            return;
        }

        CurrentDrawingStrokes.RemoveAt(CurrentDrawingStrokes.Count - 1);
        _ = SaveActiveDrawingAsync("已撤销上一笔绘制。");
    }

    public Task HandleDrawingStrokesChangedAsync() =>
        CurrentDrawingStrokes.Count > 0 ? SaveActiveDrawingAsync() : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanToggleSequencePlayback))]
    private void ToggleSequencePlayback()
    {
        if (IsSequencePlaying)
        {
            StopSequencePlaybackInternal();
            StatusMessage = "序列播放已停止。";
            return;
        }

        StartSequencePlaybackInternal();
    }

    [RelayCommand(CanExecute = nameof(CanStepSequence))]
    private void PreviousSequenceFrame() => StepSequence(-1);

    [RelayCommand(CanExecute = nameof(CanStepSequence))]
    private void NextSequenceFrame() => StepSequence(1);

    partial void OnSequenceSecondsPerCutChanged(double value)
    {
        if (_sequenceTimer is not null && IsSequencePlaying)
        {
            ApplySequenceTimerInterval(_sequenceIndex);
        }
    }

    private bool CanToggleDrawMode() => !IsBusy && HasPreviewImage && _activeDrawing is not null;

    private bool CanEditDrawing() => !IsBusy && IsDrawModeEnabled && _activeDrawing is not null;

    private bool CanToggleSequencePlayback() => !IsBusy && PreviewItems.Count > 0;

    private bool CanStepSequence() => !IsBusy && (_sequenceFrames.Count > 0 || PreviewItems.Count > 0);

    private async Task LoadDrawingForCurrentCutAsync(PreviewRowViewModel? row)
    {
        // 切镜只读取标注。加载中的空画布不代表用户清空了笔迹。
        var version = ++_drawingSelectionVersion;
        var resumeDrawing = IsDrawModeEnabled;
        IsDrawModeEnabled = false;
        _activeDrawing = null;
        CurrentDrawingStrokes.Clear();
        NotifyDrawingCommandsChanged();

        if (row?.HasCutId != true || _currentProjectId is not { } projectId || IsSequencePlaying)
        {
            return;
        }

        // 快速回到同一张卡时也要等最后一笔写完，不能读到保存前的版本。
        await _pendingDrawingWrite;
        if (version != _drawingSelectionVersion)
        {
            return;
        }

        var owner = projectId.ToString();
        CutDrawingDocument? document;
        try
        {
            document = await _cutDrawingStore.LoadAsync(owner, row.CutId);
        }
        catch (Exception ex)
        {
            if (version == _drawingSelectionVersion)
            {
                StatusMessage = $"读取 {row.CutId} 的标注失败：{ex.Message}";
            }

            return;
        }

        if (version != _drawingSelectionVersion || _currentProjectId != projectId)
        {
            return;
        }

        if (document?.Strokes is not null)
        {
            foreach (var stroke in document.Strokes)
            {
                CurrentDrawingStrokes.Add(DrawingStrokeViewModel.FromData(stroke));
            }
        }

        _activeDrawing = (owner, row.CutId, row.FullPath);
        IsDrawModeEnabled = resumeDrawing;
        NotifyDrawingCommandsChanged();
    }

    private Task SaveActiveDrawingAsync(string? successMessage = null)
    {
        if (_activeDrawing is not { } drawing)
        {
            return Task.CompletedTask;
        }

        // 在等待前固定归属和笔迹快照，后续切换项目不会改变这次写入的目标。
        var document = new CutDrawingDocument
        {
            CutKey = drawing.CutKey,
            SourceFilePath = drawing.SourcePath,
            Strokes = CurrentDrawingStrokes.Select(stroke => stroke.ToData()).ToList()
        };
        _pendingDrawingWrite = WriteDrawingAsync(
            _pendingDrawingWrite, drawing.ProjectId, document, _drawingSelectionVersion, successMessage);
        return _pendingDrawingWrite;
    }

    private async Task WriteDrawingAsync(
        Task previousWrite,
        string projectId,
        CutDrawingDocument document,
        long version,
        string? successMessage)
    {
        await previousWrite;
        try
        {
            if (document.Strokes.Count == 0)
            {
                await _cutDrawingStore.DeleteAsync(projectId, document.CutKey);
            }
            else
            {
                await _cutDrawingStore.SaveAsync(projectId, document);
            }

            if (version == _drawingSelectionVersion && successMessage is not null)
            {
                StatusMessage = successMessage;
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"保存项目 {projectId} 的 {document.CutKey} 标注失败：{ex.Message}";
        }
    }

    private void StartSequencePlaybackInternal()
    {
        _sequenceFrames = BuildSequenceFrames();
        if (_sequenceFrames.Count == 0)
        {
            StatusMessage = "没有可序列播放的图片或 CLIP 动画。请先扫描；未识别卡号的 .clip 也可直接播放。";
            return;
        }

        IsDrawModeEnabled = false;
        _ = LoadDrawingForCurrentCutAsync(null);
        IsSequencePlaying = true;
        _sequenceIndex = 0;
        ShowSequenceFrame(_sequenceIndex);

        _sequenceTimer ??= new DispatcherTimer();
        ApplySequenceTimerInterval(_sequenceIndex);
        _sequenceTimer.Tick -= OnSequenceTick;
        _sequenceTimer.Tick += OnSequenceTick;
        _sequenceTimer.Start();

        StatusMessage = $"开始序列播放，共 {_sequenceFrames.Count} 帧/镜。";
    }

    private void ApplySequenceTimerInterval(int index)
    {
        if (_sequenceTimer is null || _sequenceFrames.Count == 0)
        {
            return;
        }

        var frame = _sequenceFrames[Math.Clamp(index, 0, _sequenceFrames.Count - 1)];
        var seconds = frame.PlaybackSeconds
                      ?? Math.Max(0.5, SequenceSecondsPerCut);
        _sequenceTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(seconds, 1.0 / 120.0, 30.0));
    }

    public void StopSequencePlaybackInternal()
    {
        if (_sequenceTimer is not null)
        {
            _sequenceTimer.Stop();
            _sequenceTimer.Tick -= OnSequenceTick;
        }

        var wasPlaying = IsSequencePlaying;
        IsSequencePlaying = false;
        _suppressPreviewSelectionEvents = false;
        SequenceStatusText = string.Empty;
        if (wasPlaying)
        {
            _ = LoadDrawingForCurrentCutAsync(SelectedPreviewRow);
        }
    }

    private void OnSequenceTick(object? sender, EventArgs e)
    {
        if (_sequenceFrames.Count == 0)
        {
            StopSequencePlaybackInternal();
            return;
        }

        _sequenceIndex = (_sequenceIndex + 1) % _sequenceFrames.Count;
        ShowSequenceFrame(_sequenceIndex);
        ApplySequenceTimerInterval(_sequenceIndex);
    }

    private void StepSequence(int delta)
    {
        if (_sequenceFrames.Count == 0)
        {
            _sequenceFrames = BuildSequenceFrames();
        }

        if (_sequenceFrames.Count == 0)
        {
            return;
        }

        _sequenceIndex = (_sequenceIndex + delta + _sequenceFrames.Count) % _sequenceFrames.Count;
        ShowSequenceFrame(_sequenceIndex);
    }

    private void ShowSequenceFrame(int index)
    {
        var frame = _sequenceFrames[index];
        _suppressPreviewSelectionEvents = true;
        SelectedPreviewRow = frame;
        _suppressPreviewSelectionEvents = false;

        SequenceStatusText = $"{index + 1}/{_sequenceFrames.Count} · {frame.CutId}";
        PreviewCaption = $"序列播放 · {SequenceStatusText} · {frame.Source}";
    }

    private List<PreviewRowViewModel> BuildSequenceFrames() =>
        BuildSequenceFramesFrom(PreviewItems);

    private List<PreviewRowViewModel> BuildSequenceFramesFrom(IEnumerable<PreviewRowViewModel> sourceRows)
    {
        var frames = new List<PreviewRowViewModel>();
        // Recognized cuts keep cut-number order. Unrecognized .clip files are still
        // playable (grouped by path) so CLIP Studio animations without a cut id work.
        var groups = sourceRows
            .Where(row => row.IsImage
                          && !row.IsPlaceholder
                          && File.Exists(row.FullPath)
                          && (row.HasCutId || ImagePreviewSupport.IsClipFile(row.FullPath)))
            .GroupBy(row => row.HasCutId
                ? $"cut:{row.ParsedCut?.Episode}:{row.ParsedCut?.Scene}:{row.ParsedCut?.Cut}:{row.ParsedCut?.InsertSuffix}:{row.ReorderCut}"
                : $"clip:{row.FullPath}")
            .OrderBy(group => group.Key.StartsWith("cut:", StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var best = group.FirstOrDefault(row =>
                           ImagePreviewSupport.IsImageFile(row.FullPath)
                           && !ImagePreviewSupport.IsClipFile(row.FullPath))
                       ?? group.First();

            if (ImagePreviewSupport.IsClipFile(best.FullPath))
            {
                var internalPlayback = _clipPreviewService.EnsureAnimationPlayback(best.FullPath);
                if (internalPlayback is { FramePaths.Count: > 0 })
                {
                    var seconds = internalPlayback.FrameRate > 0
                        ? 1.0 / internalPlayback.FrameRate
                        : 1.0 / 24.0;
                    foreach (var framePath in internalPlayback.FramePaths)
                    {
                        frames.Add(new PreviewRowViewModel(
                            best.CutId,
                            best.ParsedCut,
                            framePath,
                            Path.GetFileName(framePath),
                            best.Target,
                            best.Status,
                            "CLIP 内部动画帧",
                            best.Episode,
                            best.Scene,
                            best.AssetTypeLabel,
                            playbackSeconds: seconds));
                    }

                    continue;
                }

                var clipInfo = _clipPreviewService.TryRead(best.FullPath);
                if (!string.IsNullOrWhiteSpace(clipInfo?.SidecarImageSequenceDirectory)
                    && Directory.Exists(clipInfo.SidecarImageSequenceDirectory))
                {
                    var sequenceFrames = Directory
                        .EnumerateFiles(clipInfo.SidecarImageSequenceDirectory, "*.png")
                        .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    if (sequenceFrames.Count > 0)
                    {
                        var seconds = clipInfo.FrameRate is > 0
                            ? 1.0 / clipInfo.FrameRate.Value
                            : (double?)null;
                        foreach (var framePath in sequenceFrames)
                        {
                            frames.Add(new PreviewRowViewModel(
                                best.CutId,
                                best.ParsedCut,
                                framePath,
                                Path.GetFileName(framePath),
                                best.Target,
                                best.Status,
                                "CLIP 导出序列帧",
                                best.Episode,
                                best.Scene,
                                best.AssetTypeLabel,
                                playbackSeconds: seconds));
                        }

                        continue;
                    }
                }
            }

            frames.Add(best);
        }

        return frames;
    }
}
