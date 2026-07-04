namespace CutLab.Application.Common;

using CutLab.Domain.ValueObjects;

public static class AssetTypeDisplay
{
    public static string ToLabel(AssetType? assetType) =>
        assetType switch
        {
            AssetType.Storyboard => "分镜",
            AssetType.Keyframe => "原画",
            AssetType.Inbetween => "动画",
            AssetType.Background => "背景",
            AssetType.Render => "渲染",
            _ => "—"
        };
}
