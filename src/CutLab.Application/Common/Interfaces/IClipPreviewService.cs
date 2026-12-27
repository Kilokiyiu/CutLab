namespace CutLab.Application.Common.Interfaces;

public interface IClipPreviewService
{
    ClipPreviewInfo? TryRead(string clipPath);

    string? GetPreviewImagePath(string clipPath);

    /// <summary>
    /// Decode animation cels/timeline from the .clip itself into cached PNG frames.
    /// Returns null when the file has no decodable animation.
    /// </summary>
    ClipAnimationPlayback? EnsureAnimationPlayback(string clipPath);
}

public sealed record ClipPreviewInfo(
    string ClipPath,
    string? PreviewImagePath,
    double? FrameRate,
    double? StartFrame,
    double? EndFrame,
    double? DurationSeconds,
    string? TimelineName,
    string? SidecarImageSequenceDirectory,
    string? SidecarVideoPath,
    string Notes,
    bool HasInternalAnimation = false,
    int? InternalAnimationFrameCount = null)
{
    public bool HasPlayableSidecar =>
        !string.IsNullOrWhiteSpace(SidecarVideoPath)
        || !string.IsNullOrWhiteSpace(SidecarImageSequenceDirectory);

    public bool HasPlayableAnimation =>
        HasInternalAnimation || HasPlayableSidecar;

    public string DurationLabel =>
        DurationSeconds is { } seconds
            ? $"{seconds:0.##} 秒"
            : "未知";
}

public sealed record ClipAnimationPlayback(
    string ClipPath,
    string FrameDirectory,
    IReadOnlyList<string> FramePaths,
    double FrameRate,
    int StartFrame,
    int EndFrame,
    string? TimelineName,
    string Notes);
