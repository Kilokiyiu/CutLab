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
    private string? _activeDrawingCutKey;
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

        ToggleDrawModeCommand.NotifyCanExecuteChanged();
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
        CurrentDrawingStrokes.Clear();
        _ = SaveActiveDrawingAsync();
        StatusMessage = "已清除当前镜头的绘制标注。";
    }

    [RelayCommand(CanExecute = nameof(CanEditDrawing))]
    private void UndoDrawingStroke()
    {
        if (CurrentDrawingStrokes.Count == 0)
        {
            return;
        }

        CurrentDrawingStrokes.RemoveAt(CurrentDrawingStrokes.Count - 1);
        _ = SaveActiveDrawingAsync();
        StatusMessage = "已撤销上一笔绘制。";
    }

    public async Task HandleDrawingStrokesChangedAsync()
    {
        await SaveActiveDrawingAsync();
    }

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

    private bool CanToggleDrawMode() => !IsBusy && HasPreviewImage;

    private bool CanEditDrawing() => !IsBusy && IsDrawModeEnabled && _activeDrawingCutKey is not null;

    private bool CanToggleSequencePlayback() => !IsBusy && _currentSessionId is not null;

    private bool CanStepSequence() => !IsBusy && (_sequenceFrames.Count > 0 || PreviewItems.Count > 0);

    private async Task LoadDrawingForCurrentCutAsync(PreviewRowViewModel? row)
    {
        await SaveActiveDrawingAsync();

        CurrentDrawingStrokes.Clear();
        _activeDrawingCutKey = row?.HasCutId == true ? row.CutId : null;

        if (_activeDrawingCutKey is null || _currentProjectId is null)
        {
            return;
        }

        var document = await _cutDrawingStore.LoadAsync(_currentProjectId.Value.ToString(), _activeDrawingCutKey);
        if (document?.Strokes is null)
        {
            return;
        }

        foreach (var stroke in document.Strokes)
        {
            CurrentDrawingStrokes.Add(DrawingStrokeViewModel.FromData(stroke));
        }
    }

    private async Task SaveActiveDrawingAsync()
    {
        if (_activeDrawingCutKey is null || _currentProjectId is null)
        {
            return;
        }

        if (CurrentDrawingStrokes.Count == 0)
        {
            await _cutDrawingStore.DeleteAsync(_currentProjectId.Value.ToString(), _activeDrawingCutKey);
            return;
        }

        var row = PreviewItems.FirstOrDefault(item => item.CutId == _activeDrawingCutKey);
        await _cutDrawingStore.SaveAsync(
            _currentProjectId.Value.ToString(),
            new CutDrawingDocument
            {
                CutKey = _activeDrawingCutKey,
                SourceFilePath = row?.FullPath,
                Strokes = CurrentDrawingStrokes.Select(stroke => stroke.ToData()).ToList()
            });
    }

    private void StartSequencePlaybackInternal()
    {
        _sequenceFrames = BuildSequenceFrames();
        if (_sequenceFrames.Count == 0)
        {
            StatusMessage = "没有可序列播放的图片镜头。请先扫描并确保有已识别卡号的图片。";
            return;
        }

        IsDrawModeEnabled = false;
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

        IsSequencePlaying = false;
        _suppressPreviewSelectionEvents = false;
        SequenceStatusText = string.Empty;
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

    private List<PreviewRowViewModel> BuildSequenceFrames()
    {
        var frames = new List<PreviewRowViewModel>();
        var groups = PreviewItems
            .Where(row => row.IsImage
                          && row.HasCutId
                          && !row.IsPlaceholder
                          && File.Exists(row.FullPath))
            .GroupBy(row => row.ParsedCut ?? new CutNumber(0, 0, row.ReorderCut ?? int.MaxValue))
            .OrderBy(group => group.Key.Episode)
            .ThenBy(group => group.Key.Scene)
            .ThenBy(group => group.Key.Cut)
            .ThenBy(group => group.Key.InsertSuffix ?? string.Empty);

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
