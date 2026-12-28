namespace CutLab.App.ViewModels;

using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public partial class PlaybackWindowViewModel : ViewModelBase, IDisposable
{
    private readonly List<PreviewRowViewModel> _frames = [];
    private CancellationTokenSource? _playbackCts;
    private int _frameIndex;
    private bool _disposed;

    public PlaybackWindowViewModel()
    {
        FrameLabels = [];
    }

    public ObservableCollection<string> FrameLabels { get; }

    [ObservableProperty]
    private string _title = "序列播放";

    [ObservableProperty]
    private Bitmap? _currentFrame;

    [ObservableProperty]
    private string _statusText = "未开始";

    [ObservableProperty]
    private bool _isPlaying;

    [ObservableProperty]
    private int _currentFrameNumber;

    [ObservableProperty]
    private int _totalFrames;

    public void LoadFrames(IReadOnlyList<PreviewRowViewModel> frames, string title)
    {
        StopInternal();
        _frames.Clear();
        _frames.AddRange(frames);
        Title = title;
        TotalFrames = _frames.Count;
        FrameLabels.Clear();
        for (var i = 0; i < _frames.Count; i++)
        {
            FrameLabels.Add($"{i + 1}/{_frames.Count} · {_frames[i].Source}");
        }

        _frameIndex = 0;
        ShowFrame(0);
        StatusText = TotalFrames == 0 ? "没有可播放的帧" : $"共 {TotalFrames} 帧";
    }

    [RelayCommand]
    private async Task TogglePlayAsync()
    {
        if (IsPlaying)
        {
            StopInternal();
            StatusText = $"已暂停 · {_frameIndex + 1}/{TotalFrames}";
            return;
        }

        if (_frames.Count == 0)
        {
            StatusText = "没有可播放的帧";
            return;
        }

        IsPlaying = true;
        _playbackCts = new CancellationTokenSource();
        var token = _playbackCts.Token;
        StatusText = "播放中…";

        try
        {
            while (!token.IsCancellationRequested && _frames.Count > 0)
            {
                ShowFrame(_frameIndex);
                var delayMs = ResolveDelayMs(_frames[_frameIndex]);
                await Task.Delay(delayMs, token);
                _frameIndex++;
                if (_frameIndex >= _frames.Count)
                {
                    _frameIndex = 0;
                }
            }
        }
        catch (TaskCanceledException)
        {
            // expected on stop
        }
        finally
        {
            IsPlaying = false;
        }
    }

    [RelayCommand]
    private void PreviousFrame()
    {
        if (_frames.Count == 0)
        {
            return;
        }

        StopInternal();
        _frameIndex = (_frameIndex - 1 + _frames.Count) % _frames.Count;
        ShowFrame(_frameIndex);
    }

    [RelayCommand]
    private void NextFrame()
    {
        if (_frames.Count == 0)
        {
            return;
        }

        StopInternal();
        _frameIndex = (_frameIndex + 1) % _frames.Count;
        ShowFrame(_frameIndex);
    }

    [RelayCommand]
    private void Stop()
    {
        StopInternal();
        _frameIndex = 0;
        ShowFrame(0);
        StatusText = TotalFrames == 0 ? "没有可播放的帧" : $"已停止 · 共 {TotalFrames} 帧";
    }

    private void ShowFrame(int index)
    {
        if (index < 0 || index >= _frames.Count)
        {
            CurrentFrame = null;
            CurrentFrameNumber = 0;
            return;
        }

        _frameIndex = index;
        CurrentFrameNumber = index + 1;
        var path = _frames[index].FullPath;
        try
        {
            if (File.Exists(path))
            {
                CurrentFrame = new Bitmap(path);
            }
            else
            {
                CurrentFrame = null;
            }
        }
        catch
        {
            CurrentFrame = null;
        }

        StatusText = $"{CurrentFrameNumber}/{TotalFrames} · {_frames[index].Source}";
    }

    private static int ResolveDelayMs(PreviewRowViewModel frame)
    {
        if (frame.PlaybackSeconds is > 0)
        {
            return Math.Clamp((int)Math.Round(frame.PlaybackSeconds.Value * 1000), 16, 2000);
        }

        return 100;
    }

    private void StopInternal()
    {
        _playbackCts?.Cancel();
        _playbackCts?.Dispose();
        _playbackCts = null;
        IsPlaying = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopInternal();
        CurrentFrame?.Dispose();
        CurrentFrame = null;
    }
}
