namespace CutLab.Application.Common;

using CutLab.Domain.Projects;
using CutLab.Domain.Services;
using CutLab.Domain.ValueObjects;

public sealed record MountFileIdentity(string? AssetTypeLabel, VersionTag? VersionTag);

public static class MountAssetTypeResolver
{
    public static MountFileIdentity Recognize(
        IRecognitionService recognitionService,
        AnimationProject project,
        string filePath)
    {
        var fileName = Path.GetFileName(filePath);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return new MountFileIdentity(null, null);
        }

        var recognition = recognitionService.TryParse(
            fileName,
            project.RecognitionPatterns,
            project.NamingConvention,
            project.Episode.Value,
            fallbackScene: 1);

        // 版本和类型分开记。文件名里有 v2 时，即使类型没认出来，版本仍可留下。
        return new MountFileIdentity(ResolveTypeLabel(project, recognition.AssetType), recognition.VersionTag);
    }

    public static string? FromFileName(
        IRecognitionService recognitionService,
        AnimationProject project,
        string filePath) =>
        Recognize(recognitionService, project, filePath).AssetTypeLabel;

    private static string? ResolveTypeLabel(AnimationProject project, AssetType? assetType)
    {
        if (assetType is not { } type)
        {
            return null;
        }

        if (project.NamingConvention.TypeSuffixes.TryGetValue(type, out var suffix)
            && !string.IsNullOrWhiteSpace(suffix))
        {
            return suffix;
        }

        var label = AssetTypeDisplay.ToLabel(type);
        return label == "—" ? null : label;
    }
}
