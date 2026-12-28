using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;

namespace CutLab.Domain.Tests;

public class CutPlanTests
{
    [Fact]
    public void AddCard_ShouldRejectSameCutNumberButAllowSameNumberInAnotherScene()
    {
        var plan = CutPlan.Create(ProjectId.New());

        Assert.True(plan.AddCard(new CutNumber(1, 1, 2)).IsSuccess);
        Assert.True(plan.AddCard(new CutNumber(1, 2, 2)).IsSuccess);
        Assert.True(plan.AddCard(new CutNumber(1, 1, 2, "a")).IsSuccess);

        var duplicate = plan.AddCard(new CutNumber(1, 1, 2));

        Assert.True(duplicate.IsFailure);
        Assert.Equal(3, plan.Cards.Count);
    }

    [Fact]
    public void Mount_ShouldAdoptOnlyTheFirstFileOfEachAssetType()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var card = plan.AddCard(new CutNumber(1, 1, 3)).Value!;

        var firstKeyframe = plan.Mount(card.Id, new FilePath(@"C:\work\C003_原画.clip"), "原画", null, MountSource.Automatic).Value!;
        var secondKeyframe = plan.Mount(card.Id, new FilePath(@"C:\work\C003_原画_v2.clip"), "原画", new VersionTag("v2"), MountSource.Manual).Value!;
        var inbetween = plan.Mount(card.Id, new FilePath(@"C:\work\C003_动画.clip"), "动画", null, MountSource.Automatic).Value!;

        Assert.True(firstKeyframe.IsAdopted);
        Assert.False(secondKeyframe.IsAdopted);
        Assert.True(inbetween.IsAdopted);
        Assert.Equal(3, card.Mounts.Count);
    }

    [Fact]
    public void Mount_ShouldRejectAFileAlreadyMountedAndClearItFromUnmountedFiles()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var first = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
        var second = plan.AddCard(new CutNumber(1, 1, 2)).Value!;
        plan.AddUnmountedFile(new FilePath(@"C:\work\草稿.png"), "待查");

        Assert.True(plan.Mount(first.Id, new FilePath(@"C:\work\草稿.png"), null, null, MountSource.Manual).IsSuccess);
        var again = plan.Mount(second.Id, new FilePath(@"C:\WORK\草稿.PNG"), null, null, MountSource.Manual);

        Assert.True(again.IsFailure);
        Assert.Empty(plan.UnmountedFiles);
        Assert.Empty(second.Mounts);
    }

    [Fact]
    public void ApplyScan_ShouldMountExactMatchesCreateMissingCardsAndKeepManualUnmounts()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var empty = plan.AddCard(new CutNumber(1, 1, 4)).Value!;
        plan.Mount(empty.Id, new FilePath(@"C:\work\old.clip"), "原画", null, MountSource.Manual);
        Assert.True(plan.Unmount(empty.Id, new FilePath(@"C:\work\old.clip")).IsSuccess);

        plan.ApplyScan(
        [
            new CutPlanScanItem(new FilePath(@"C:\work\EP01_S01_C004_原画.clip"), new CutNumber(1, 1, 4), "原画", null),
            new CutPlanScanItem(new FilePath(@"C:\work\EP01_S01_C005_原画.clip"), new CutNumber(1, 1, 5), "原画", null),
            new CutPlanScanItem(new FilePath(@"C:\work\草稿.png"), null, null, null),
            new CutPlanScanItem(new FilePath(@"C:\work\old.clip"), new CutNumber(1, 1, 4), "原画", null)
        ]);

        Assert.Single(plan.FindCard(new CutNumber(1, 1, 4))!.Mounts);
        Assert.Equal(@"C:\work\EP01_S01_C004_原画.clip", plan.FindCard(new CutNumber(1, 1, 4))!.Mounts[0].FilePath.Value);
        Assert.NotNull(plan.FindCard(new CutNumber(1, 1, 5)));
        Assert.Equal(2, plan.UnmountedFiles.Count);
        Assert.Contains(plan.UnmountedFiles, file => file.FilePath.Value.EndsWith("草稿.png", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(plan.UnmountedFiles, file => file.FilePath.Value.EndsWith("old.clip", StringComparison.OrdinalIgnoreCase));

        plan.ApplyScan(
        [
            new CutPlanScanItem(new FilePath(@"C:\work\EP01_S01_C004_原画.clip"), new CutNumber(1, 1, 4), "原画", null),
            new CutPlanScanItem(new FilePath(@"C:\work\EP01_S01_C005_原画.clip"), new CutNumber(1, 1, 5), "原画", null),
            new CutPlanScanItem(new FilePath(@"C:\work\草稿.png"), null, null, null),
            new CutPlanScanItem(new FilePath(@"C:\work\old.clip"), new CutNumber(1, 1, 4), "原画", null)
        ]);

        Assert.Single(plan.FindCard(new CutNumber(1, 1, 4))!.Mounts);
        Assert.Equal(2, plan.Cards.Count);
    }
}
