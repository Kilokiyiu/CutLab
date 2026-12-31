namespace CutLab.App.ViewModels;

using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CutLab.App.Services;
using CutLab.Domain.ValueObjects;

public partial class MainWindowViewModel
{
    private DispatcherTimer? _sequenceTimer;
    private DispatcherTimer? _previewPlayTimer;
    private List<PreviewRowViewModel> _sequenceFrames = [];
    private List<string> _previewPlayFrames = [];
    private int _sequenceIndex;
    private int _previewPlayIndex;
    private int _sequencePrepareVersion;
    private int _previewPlayVersion;
    private bool _isPreparingSequence;
    private bool _isPreviewPlaying;
    private string? _previewLoosePath;
    private string _previewLooseCaption = string.Empty;
    private double _previewPlaySeconds = 1.0 / 24.0;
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

    [ObservableProperty]
    private bool _isPreviewingScannedFile;

    public bool HasPreviewImage => PreviewImage is not null;

    public bool IsPreviewPlaying => _isPreviewPlaying;

    public string PreviewPlaybackButtonText => _isPreviewPlaying ? "停止" : "▶ 播放";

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
        TogglePreviewPlaybackCommand.NotifyCanExecuteChanged();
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
    private async Task ToggleSequencePlaybackAsync()
    {
        if (IsSequencePlaying || _isPreparingSequence)
        {
            StopSequencePlaybackInternal();
            StatusMessage = "序列播放已停止。";
            return;
        }

        StopPreviewPlaybackInternal();
        await StartSequencePlaybackInternalAsync();
    }

    [RelayCommand(CanExecute = nameof(CanTogglePreviewPlayback))]
    private async Task TogglePreviewPlaybackAsync()
    {
        if (_isPreviewPlaying)
        {
            await StopPreviewPlaybackAndRestoreStillAsync();
            StatusMessage = "已停止当前预览播放。";
            return;
        }

        if (IsPreviewingScannedFile && !string.IsNullOrWhiteSpace(_previewLoosePath))
        {
            await PlayPreviewPathAsync(_previewLoosePath, _previewLooseCaption, sourceRow: null);
            return;
        }

        if (SelectedPreviewRow is { } row)
        {
            PlaySelectedCardPreview(row);
        }
    }

    public void PlaySelectedCardPreview(PreviewRowViewModel row)
    {
        if (string.IsNullOrWhiteSpace(row.FullPath) || row.IsPlaceholder)
        {
            return;
        }

        if (IsSequencePlaying || _isPreparingSequence)
        {
            return;
        }

        IsPreviewingScannedFile = false;
        _ = PlayPreviewPathAsync(row.FullPath, $"{row.CutId} · {row.Source}", row);
    }

    public void PreviewLooseFile(ScannedFileViewModel file) =>
        _ = PreviewLooseFileAsync(file);

    public async Task PreviewLooseFileAsync(ScannedFileViewModel file)
    {
        if (IsSequencePlaying || _isPreparingSequence)
        {
            StopSequencePlaybackInternal();
        }

        StopPreviewPlaybackInternal();
        IsPreviewingScannedFile = true;
        _previewLoosePath = file.FullPath;
        _previewLooseCaption = $"{file.FileName} · {file.DetailText}";
        TogglePreviewPlaybackCommand.NotifyCanExecuteChanged();
        await ShowPreviewStillAsync(file.FullPath, _previewLooseCaption, sourceRow: null);
    }

    public void StopPreviewPlaybackInternal()
    {
        _previewPlayVersion++;
        if (_previewPlayTimer is not null)
        {
            _previewPlayTimer.Stop();
            _previewPlayTimer.Tick -= OnPreviewPlayTick;
        }

        _previewPlayFrames = [];
        _previewPlayIndex = 0;
        SetPreviewPlaying(false);
    }

    private async Task StopPreviewPlaybackAndRestoreStillAsync()
    {
        StopPreviewPlaybackInternal();
        if (IsPreviewingScannedFile && !string.IsNullOrWhiteSpace(_previewLoosePath))
        {
            await ShowPreviewStillAsync(_previewLoosePath, _previewLooseCaption, sourceRow: null);
            return;
        }

        if (SelectedPreviewRow is { } row && !string.IsNullOrWhiteSpace(row.FullPath) && File.Exists(row.FullPath))
        {
            await LoadPreviewImageAsync(row, ++_previewLoadVersion);
        }
    }

    private bool CanTogglePreviewPlayback()
    {
        if (IsBusy || IsSequencePlaying || _isPreparingSequence)
        {
            return _isPreviewPlaying;
        }

        if (_isPreviewPlaying)
        {
            return true;
        }

        if (IsPreviewingScannedFile && !string.IsNullOrWhiteSpace(_previewLoosePath) && File.Exists(_previewLoosePath))
        {
            return true;
        }

        return SelectedPreviewRow is { IsPlaceholder: false } row
               && !string.IsNullOrWhiteSpace(row.FullPath)
               && File.Exists(row.FullPath);
    }

    private void SetPreviewPlaying(bool value)
    {
        if (_isPreviewPlaying == value)
        {
            return;
        }

        _isPreviewPlaying = value;
        OnPropertyChanged(nameof(IsPreviewPlaying));
        OnPropertyChanged(nameof(PreviewPlaybackButtonText));
        TogglePreviewPlaybackCommand.NotifyCanExecuteChanged();
    }

    private async Task ShowPreviewStillAsync(string path, string caption, PreviewRowViewModel? sourceRow)
    {
        var version = ++_previewLoadVersion;
        PreviewCaption = caption;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            SetPreviewBitmap(null);
            PreviewCaption = $"{caption}（文件不存在）";
            return;
        }

        var row = sourceRow ?? new PreviewRowViewModel(
            Path.GetFileName(path),
            null,
            path,
            Path.GetFileName(path),
            Path.GetFileName(path),
            "Preview",
            caption);
        await LoadPreviewImageAsync(row, version);
    }

    private async Task PlayPreviewPathAsync(string path, string caption, PreviewRowViewModel? sourceRow)
    {
        if (IsSequencePlaying || _isPreparingSequence)
        {
            StopSequencePlaybackInternal();
        }

        StopPreviewPlaybackInternal();
        var version = _previewPlayVersion;
        _previewLoadVersion++;
        PreviewCaption = caption;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            SetPreviewBitmap(null);
            PreviewCaption = $"{caption}（文件不存在）";
            return;
        }

        try
        {
            if (ImagePreviewSupport.IsClipFile(path))
            {
                PreviewCaption = $"{caption} · 正在读取 CLIP 预览，窗口可以继续操作。";
                var clipInfo = await Task.Run(() => _clipPreviewService.TryRead(path));
                if (version != _previewPlayVersion)
                {
                    return;
                }

                var previewPath = clipInfo?.PreviewImagePath;
                if (!string.IsNullOrWhiteSpace(previewPath) && File.Exists(previewPath))
                {
                    ReplacePreviewImage(previewPath);
                }

                var decodeSource = sourceRow ?? new PreviewRowViewModel(
                    Path.GetFileName(path),
                    null,
                    path,
                    Path.GetFileName(path),
                    Path.GetFileName(path),
                    "Preview",
                    caption);
                var frames = await Task.Run(() => DecodeSequenceSource(decodeSource));
                if (version != _previewPlayVersion)
                {
                    return;
                }

                if (frames.Count > 1)
                {
                    StartPreviewPlayback(frames);
                    PreviewCaption = $"{caption} · 正在播放";
                    StatusMessage = $"正在播放「{Path.GetFileName(path)}」。";
                    return;
                }

                PreviewCaption = $"{caption} · CLIP 预览";
                StatusMessage = "当前是静帧，没有可播放的动画。";
                return;
            }

            if (ImagePreviewSupport.IsImageFile(path))
            {
                ReplacePreviewImage(path);
                PreviewCaption = caption;
                StatusMessage = "当前是静帧，没有可播放的动画。";
                return;
            }

            PreviewCaption = $"{caption}（非图片文件）";
        }
        catch
        {
            if (version == _previewPlayVersion)
            {
                PreviewCaption = $"{caption}（无法加载预览）";
            }
        }
    }

    private void StartPreviewPlayback(List<PreviewRowViewModel> frames)
    {
        _previewPlayFrames = frames.Select(frame => frame.FullPath).Where(File.Exists).ToList();
        if (_previewPlayFrames.Count == 0)
        {
            return;
        }

        _previewPlayIndex = 0;
        _previewPlaySeconds = frames[0].PlaybackSeconds ?? (1.0 / 24.0);
        ReplacePreviewImage(_previewPlayFrames[0]);
        SetPreviewPlaying(true);
        _previewPlayTimer ??= new DispatcherTimer();
        _previewPlayTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(_previewPlaySeconds, 1.0 / 120.0, 30.0));
        _previewPlayTimer.Tick -= OnPreviewPlayTick;
        _previewPlayTimer.Tick += OnPreviewPlayTick;
        _previewPlayTimer.Start();
    }

    private void OnPreviewPlayTick(object? sender, EventArgs e)
    {
        if (_previewPlayFrames.Count == 0)
        {
            StopPreviewPlaybackInternal();
            return;
        }

        _previewPlayIndex = (_previewPlayIndex + 1) % _previewPlayFrames.Count;
        ReplacePreviewImage(_previewPlayFrames[_previewPlayIndex]);
    }

    private void ReplacePreviewImage(string path) => SetPreviewBitmap(new Bitmap(path));

    private void SetPreviewBitmap(Bitmap? bitmap)
    {
        var previous = PreviewImage;
        PreviewImage = bitmap;
        if (!ReferenceEquals(previous, bitmap))
        {
            previous?.Dispose();
        }
    }

    [RelayCommand(CanExecute = nameof(CanStepSequence))]
    private Task PreviousSequenceFrameAsync() => StepSequenceAsync(-1);

    [RelayCommand(CanExecute = nameof(CanStepSequence))]
    private Task NextSequenceFrameAsync() => StepSequenceAsync(1);

    partial void OnSequenceSecondsPerCutChanged(double value)
    {
        if (_sequenceTimer is not null && IsSequencePlaying)
        {
            ApplySequenceTimerInterval(_sequenceIndex);
        }
    }

    private bool CanToggleDrawMode() => !IsBusy && HasPreviewImage && _activeDrawing is not null;

    private bool CanEditDrawing() => !IsBusy && IsDrawModeEnabled && _activeDrawing is not null;

    private bool CanToggleSequencePlayback() => PreviewItems.Count > 0 || IsSequencePlaying || _isPreparingSequence;

    private bool CanStepSequence() => !IsBusy && (_sequenceFrames.Count > 0 || PreviewItems.Count > 0);

    private string ResolveDrawingKey(PreviewRowViewModel row) =>
        _usingCutPlan && row.CardId != Guid.Empty ? row.CardId.ToString() : row.CutId;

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
            document = await _cutDrawingStore.LoadAsync(owner, ResolveDrawingKey(row));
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

        _activeDrawing = (owner, ResolveDrawingKey(row), row.FullPath);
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

    private async Task StartSequencePlaybackInternalAsync()
    {
        var version = ++_sequencePrepareVersion;
        _isPreparingSequence = true;
        StatusMessage = "正在准备序列播放，窗口可以继续操作。较大的 CLIP 需要一些时间解码。";
        NotifyCommandsChanged();

        var rows = PreviewItems.ToList();
        var sources = GetSequenceSources(rows);
        if (sources.Count == 0)
        {
            _isPreparingSequence = false;
            StatusMessage = "没有可序列播放的图片或 CLIP 动画。请先给卡挂上素材。";
            return;
        }

        ShowSequenceStillPreview(sources[0]);
        StatusMessage = "已显示当前镜头静帧，动画仍在后台准备。窗口可以继续操作。";

        _sequenceFrames = [];
        var started = false;
        try
        {
            foreach (var source in sources)
            {
                if (version != _sequencePrepareVersion)
                {
                    return;
                }

                var decoded = await Task.Run(() => DecodeSequenceSource(source));
                if (version != _sequencePrepareVersion)
                {
                    return;
                }

                _sequenceFrames.AddRange(decoded);
                if (!started && _sequenceFrames.Count > 0)
                {
                    StartPreparedSequencePlayback();
                    started = true;
                    StatusMessage = "已开始播放已准备好的镜头，其余 CLIP 仍在后台解码。";
                }
                else if (started)
                {
                    StatusMessage = $"正在准备后续镜头，已可播放 {_sequenceFrames.Count} 帧。";
                }
            }
        }
        catch (Exception ex)
        {
            if (version == _sequencePrepareVersion)
            {
                _isPreparingSequence = false;
                if (!started)
                {
                    StatusMessage = $"序列播放准备失败：{ex.Message}";
                }
            }

            return;
        }

        if (version != _sequencePrepareVersion)
        {
            return;
        }

        _isPreparingSequence = false;
        if (!started || _sequenceFrames.Count == 0)
        {
            StatusMessage = "没有可序列播放的图片或 CLIP 动画。请先给卡挂上素材。";
            return;
        }

        StatusMessage = $"序列播放准备完成，共 {_sequenceFrames.Count} 帧/镜。";
        NotifyCommandsChanged();
    }

    private void ShowSequenceStillPreview(PreviewRowViewModel source)
    {
        _suppressPreviewSelectionEvents = true;
        SelectedPreviewRow = source;
        _suppressPreviewSelectionEvents = false;
        SequenceStatusText = $"准备中 · {source.CutId}";
        PreviewCaption = $"序列播放准备中 · {source.CutId} · {source.Source}";
    }

    private void StartPreparedSequencePlayback()
    {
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
        _sequencePrepareVersion++;
        _isPreparingSequence = false;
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

        if (_isPreparingSequence && _sequenceIndex + 1 >= _sequenceFrames.Count)
        {
            ShowSequenceFrame(_sequenceIndex);
            ApplySequenceTimerInterval(_sequenceIndex);
            return;
        }

        _sequenceIndex = (_sequenceIndex + 1) % _sequenceFrames.Count;
        ShowSequenceFrame(_sequenceIndex);
        ApplySequenceTimerInterval(_sequenceIndex);
    }

    private async Task StepSequenceAsync(int delta)
    {
        if (_sequenceFrames.Count == 0)
        {
            var version = ++_sequencePrepareVersion;
            _isPreparingSequence = true;
            StatusMessage = "正在准备序列帧，窗口可以继续操作。较大的 CLIP 需要一些时间解码。";
            NotifyCommandsChanged();
            try
            {
                var rows = PreviewItems.ToList();
                var frames = await Task.Run(() => BuildSequenceFramesFrom(rows));
                if (version != _sequencePrepareVersion)
                {
                    return;
                }

                _sequenceFrames = frames;
            }
            catch (Exception ex)
            {
                if (version == _sequencePrepareVersion)
                {
                    StatusMessage = $"序列帧准备失败：{ex.Message}";
                }

                return;
            }
            finally
            {
                if (version == _sequencePrepareVersion)
                {
                    _isPreparingSequence = false;
                    NotifyCommandsChanged();
                }
            }
        }

        if (_sequenceFrames.Count == 0)
        {
            StatusMessage = "没有可序列播放的图片或 CLIP 动画。请先给卡挂上素材。";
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
        foreach (var source in GetSequenceSources(sourceRows))
        {
            frames.AddRange(DecodeSequenceSource(source));
        }

        return frames;
    }

    private static List<PreviewRowViewModel> GetSequenceSources(IEnumerable<PreviewRowViewModel> sourceRows)
    {
        // Recognized cuts keep cut-number order. Unrecognized .clip files are still
        // playable (grouped by path) so CLIP Studio animations without a cut id work.
        return sourceRows
            .Where(row => row.IsImage
                          && !row.IsPlaceholder
                          && File.Exists(row.FullPath)
                          && (row.HasCutId || ImagePreviewSupport.IsClipFile(row.FullPath)))
            .GroupBy(row => row.HasCutId
                ? $"cut:{row.ParsedCut?.Episode}:{row.ParsedCut?.Scene}:{row.ParsedCut?.Cut}:{row.ParsedCut?.InsertSuffix}:{row.ReorderCut}"
                : $"clip:{row.FullPath}")
            .OrderBy(group => group.Key.StartsWith("cut:", StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.FirstOrDefault(row =>
                                 ImagePreviewSupport.IsImageFile(row.FullPath)
                                 && !ImagePreviewSupport.IsClipFile(row.FullPath))
                             ?? group.First())
            .ToList();
    }

    private List<PreviewRowViewModel> DecodeSequenceSource(PreviewRowViewModel best)
    {
        var frames = new List<PreviewRowViewModel>();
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

                return frames;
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

                    return frames;
                }
            }
        }

        frames.Add(best);
        return frames;
    }
}
