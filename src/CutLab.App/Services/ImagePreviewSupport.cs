namespace CutLab.App.Services;

public static class ImagePreviewSupport
{
    private static readonly HashSet<string> ImageExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };

    public static bool IsImageFile(string filePath) =>
        ImageExtensions.Contains(Path.GetExtension(filePath));

    public static bool IsClipFile(string filePath) =>
        string.Equals(Path.GetExtension(filePath), ".clip", StringComparison.OrdinalIgnoreCase);

    public static bool IsPreviewableFile(string filePath) =>
        IsImageFile(filePath) || IsClipFile(filePath);
}
