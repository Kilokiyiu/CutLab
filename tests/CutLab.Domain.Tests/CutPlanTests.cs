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
    public void Mount_ShouldTreatDisplayPlaceholderAsEmptyType()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var card = plan.AddCard(new CutNumber(1, 1, 1)).Value!;

        var mounted = plan.Mount(card.Id, new FilePath(@"C:\work\C001.png"), "—", null, MountSource.Manual);

        Assert.True(mounted.IsSuccess);
        Assert.Null(mounted.Value!.AssetTypeLabel);
    }

    [Fact]
    public void RepairMountVersionTag_ShouldFillMissingVersionAndKeepExistingOne()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var card = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
        var empty = plan.Mount(card.Id, new FilePath(@"C:\work\C001_原画_v2.clip"), "原画", null, MountSource.Manual).Value!;
        var kept = plan.Mount(card.Id, new FilePath(@"C:\work\C001_动画.clip"), "动画", new VersionTag("v1"), MountSource.Manual).Value!;

        Assert.True(plan.RepairMountVersionTag(empty.Id, new VersionTag("v2")).IsSuccess);
        Assert.True(plan.RepairMountVersionTag(kept.Id, new VersionTag("v3")).IsSuccess);

        Assert.Equal(new VersionTag("v2"), empty.VersionTag);
        Assert.Equal(new VersionTag("v1"), kept.VersionTag);
    }

    [Fact]
    public void Restore_ShouldTreatDisplayPlaceholderAsEmptyType()
    {
        var restored = CutMount.Restore(
            Guid.NewGuid(),
            new FilePath(@"C:\work\C001.png"),
            "—",
            null,
            MountSource.Manual,
            true,
            null);

        Assert.Null(restored.AssetTypeLabel);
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
    public void Mount_ShouldAllowTheSameFileOnAnotherCardWhenRequested()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var first = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
        var second = plan.AddCard(new CutNumber(1, 1, 2)).Value!;

        Assert.True(plan.Mount(first.Id, new FilePath(@"C:\work\草稿.png"), null, null, MountSource.Manual).IsSuccess);
        var shared = plan.Mount(second.Id, new FilePath(@"C:\WORK\草稿.PNG"), null, null, MountSource.Manual, allowAdditionalCards: true);

        Assert.True(shared.IsSuccess);
        Assert.Equal(2, plan.FindMountOwners(new FilePath(@"C:\work\草稿.png")).Count);
        Assert.Empty(plan.UnmountedFiles);
    }

    [Fact]
    public void MoveMountToCard_ShouldLeaveTheFileOnlyOnTheTargetCard()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var first = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
        var second = plan.AddCard(new CutNumber(1, 1, 2)).Value!;
        var third = plan.AddCard(new CutNumber(1, 1, 3)).Value!;
        Assert.True(plan.Mount(first.Id, new FilePath(@"C:\work\草稿.png"), null, null, MountSource.Manual).IsSuccess);
        Assert.True(plan.Mount(second.Id, new FilePath(@"C:\work\草稿.png"), null, null, MountSource.Manual, allowAdditionalCards: true).IsSuccess);

        var moved = plan.MoveMountToCard(third.Id, new FilePath(@"C:\work\草稿.png"), null, null, MountSource.Manual);

        Assert.True(moved.IsSuccess);
        Assert.Empty(first.Mounts);
        Assert.Empty(second.Mounts);
        Assert.Single(third.Mounts);
        Assert.Empty(plan.UnmountedFiles);
    }

    [Fact]
    public void Unmount_ShouldKeepTheFileMountedWhenAnotherCardStillUsesIt()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var first = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
        var second = plan.AddCard(new CutNumber(1, 1, 2)).Value!;
        Assert.True(plan.Mount(first.Id, new FilePath(@"C:\work\草稿.png"), null, null, MountSource.Manual).IsSuccess);
        Assert.True(plan.Mount(second.Id, new FilePath(@"C:\work\草稿.png"), null, null, MountSource.Manual, allowAdditionalCards: true).IsSuccess);

        Assert.True(plan.Unmount(first.Id, new FilePath(@"C:\work\草稿.png")).IsSuccess);

        Assert.Empty(first.Mounts);
        Assert.Single(second.Mounts);
        Assert.Empty(plan.UnmountedFiles);
        Assert.DoesNotContain(@"C:\work\草稿.png", plan.ManuallyUnmountedPaths);
    }

    [Fact]
    public void ApplyScan_ShouldCollectFilesWithoutCreatingCardsOrMounting()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var empty = plan.AddCard(new CutNumber(1, 1, 4)).Value!;

        plan.ApplyScan(
            @"C:\work",
            [
                new CutPlanScanItem(new FilePath(@"C:\work\EP01_S01_C004_原画.clip"), new CutNumber(1, 1, 4), "原画", null),
                new CutPlanScanItem(new FilePath(@"C:\work\EP01_S01_C005_原画.clip"), new CutNumber(1, 1, 5), "原画", null),
                new CutPlanScanItem(new FilePath(@"C:\work\草稿.png"), null, null, null)
            ]);

        Assert.Empty(empty.Mounts);
        Assert.Null(plan.FindCard(new CutNumber(1, 1, 5)));
        Assert.Single(plan.Cards);
        Assert.Equal(3, plan.UnmountedFiles.Count);
        Assert.Equal([@"C:\work"], plan.ScannedFolders);

        plan.ApplyScan(
            @"C:\work-2",
            [
                new CutPlanScanItem(new FilePath(@"C:\work-2\EP01_S01_C004_原画.clip"), new CutNumber(1, 1, 4), "原画", null)
            ]);

        Assert.Equal(2, plan.ScannedFolders.Count);
        Assert.Equal(4, plan.UnmountedFiles.Count);
        Assert.Contains(plan.UnmountedFiles, file => file.FilePath.Value.StartsWith(@"C:\work\", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(plan.UnmountedFiles, file => file.FilePath.Value.StartsWith(@"C:\work-2\", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(empty.Mounts);
    }

    [Fact]
    public void ApplyScan_ShouldRememberSubfoldersAndDropThemWhenTheyHaveNoFiles()
    {
        var plan = CutPlan.Create(ProjectId.New());

        plan.ApplyScan(
            @"C:\work",
            [
                new CutPlanScanItem(new FilePath(@"C:\work\root.png"), null, null, null),
                new CutPlanScanItem(new FilePath(@"C:\work\场A\a.png"), new CutNumber(1, 1, 1), "原画", null),
                new CutPlanScanItem(new FilePath(@"C:\work\场B\nested\b.png"), new CutNumber(1, 2, 1), "原画", null)
            ]);

        Assert.Empty(plan.Cards);
        Assert.Contains(@"C:\work", plan.ScannedFolders);
        Assert.Contains(@"C:\work\场A", plan.ScannedFolders);
        Assert.Contains(@"C:\work\场B", plan.ScannedFolders);
        Assert.Contains(@"C:\work\场B\nested", plan.ScannedFolders);
        Assert.Equal(@"C:\work", plan.ResolveScanFolder(@"C:\work\root.png"));
        Assert.Equal(@"C:\work\场A", plan.ResolveScanFolder(@"C:\work\场A\a.png"));
        Assert.Equal(@"C:\work\场B\nested", plan.ResolveScanFolder(@"C:\work\场B\nested\b.png"));
        Assert.Equal(3, plan.UnmountedFiles.Count);

        plan.ApplyScan(
            @"C:\work",
            [
                new CutPlanScanItem(new FilePath(@"C:\work\root.png"), null, null, null),
                new CutPlanScanItem(new FilePath(@"C:\work\场B\nested\b.png"), new CutNumber(1, 2, 1), "原画", null)
            ]);

        Assert.DoesNotContain(@"C:\work\场A", plan.ScannedFolders);
        Assert.Contains(@"C:\work\场B", plan.ScannedFolders);
        Assert.Contains(@"C:\work\场B\nested", plan.ScannedFolders);
        Assert.Empty(plan.Cards);
        Assert.Equal(2, plan.UnmountedFiles.Count);
    }

    [Fact]
    public void ReleaseAllMountsForManualWorkflow_ShouldKeepCardsAndRunOnlyOnce()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var card = plan.AddCard(new CutNumber(1, 1, 1), "开场").Value!;
        Assert.True(plan.Mount(card.Id, new FilePath(@"C:\work\EP01_S01_C001_原画.clip"), "原画", null, MountSource.Automatic).IsSuccess);

        Assert.True(plan.ReleaseAllMountsForManualWorkflow());
        Assert.Empty(card.Mounts);
        Assert.Equal("开场", card.Note);
        Assert.Single(plan.UnmountedFiles);
        Assert.True(plan.ManualMountWorkflowReady);

        Assert.True(plan.Mount(card.Id, new FilePath(@"C:\work\EP01_S01_C001_原画.clip"), "原画", null, MountSource.Manual).IsSuccess);
        Assert.False(plan.ReleaseAllMountsForManualWorkflow());
        Assert.Single(card.Mounts);
    }

    [Fact]
    public void InsertCardAfter_ShouldShiftLaterCardsAndKeepFilesUnchanged()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var first = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
        var second = plan.AddCard(new CutNumber(1, 1, 2), "留下").Value!;
        var insertSuffix = plan.AddCard(new CutNumber(1, 1, 2, "a")).Value!;
        var third = plan.AddCard(new CutNumber(1, 1, 3)).Value!;
        var empty = plan.AddCard(new CutNumber(1, 1, 4)).Value!;
        var otherScene = plan.AddCard(new CutNumber(1, 2, 3)).Value!;
        Assert.True(plan.Mount(second.Id, new FilePath(@"C:\work\EP01_S01_C002_原画.clip"), "原画", null, MountSource.Manual).IsSuccess);

        var inserted = plan.InsertCardAfter(1, 1, 1);

        Assert.True(inserted.IsSuccess);
        Assert.Equal(new CutNumber(1, 1, 2), inserted.Value!.CutNumber);
        Assert.Equal(new CutNumber(1, 1, 1), first.CutNumber);
        Assert.Equal(new CutNumber(1, 1, 3), second.CutNumber);
        Assert.Equal("留下", second.Note);
        Assert.Equal(@"C:\work\EP01_S01_C002_原画.clip", second.Mounts[0].FilePath.Value);
        Assert.Equal(new CutNumber(1, 1, 3, "a"), insertSuffix.CutNumber);
        Assert.Equal(new CutNumber(1, 1, 4), third.CutNumber);
        Assert.Equal(new CutNumber(1, 1, 5), empty.CutNumber);
        Assert.Equal(new CutNumber(1, 2, 3), otherScene.CutNumber);
        Assert.Empty(inserted.Value.Mounts);
    }

    [Fact]
    public void ReorderScene_ShouldRenumberEmptyCardsAndKeepInsertSuffixes()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var first = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
        var second = plan.AddCard(new CutNumber(1, 1, 2)).Value!;
        var suffix = plan.AddCard(new CutNumber(1, 1, 2, "a")).Value!;
        var empty = plan.AddCard(new CutNumber(1, 1, 3)).Value!;

        var moved = plan.ReorderScene(1, 1, 3, 0);

        Assert.True(moved.IsSuccess);
        Assert.Equal(new CutNumber(1, 1, 1), empty.CutNumber);
        Assert.Equal(new CutNumber(1, 1, 2), first.CutNumber);
        Assert.Equal(new CutNumber(1, 1, 3), second.CutNumber);
        Assert.Equal(new CutNumber(1, 1, 3, "a"), suffix.CutNumber);
    }

    [Fact]
    public void AdoptMount_ShouldSwitchTheAdoptedVersionOfTheSameType()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var card = plan.AddCard(new CutNumber(1, 1, 3)).Value!;
        var first = plan.Mount(card.Id, new FilePath(@"C:\work\C003_原画.clip"), "原画", null, MountSource.Manual).Value!;
        var second = plan.Mount(card.Id, new FilePath(@"C:\work\C003_原画_v2.clip"), "原画", new VersionTag("v2"), MountSource.Manual).Value!;

        var adopted = plan.AdoptMount(card.Id, second.Id);

        Assert.True(adopted.IsSuccess);
        Assert.False(first.IsAdopted);
        Assert.True(second.IsAdopted);
    }

    [Fact]
    public void ChangeCutNumber_ShouldMoveInsertSuffixCardsWithTheIntegerCut()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var card = plan.AddCard(new CutNumber(1, 1, 3), "转身").Value!;
        var suffix = plan.AddCard(new CutNumber(1, 1, 3, "a")).Value!;
        Assert.True(plan.Mount(card.Id, new FilePath(@"C:\work\EP01_S01_C003_原画.clip"), "原画", null, MountSource.Manual).IsSuccess);

        var moved = plan.ChangeCutNumber(card.Id, new CutNumber(1, 1, 8));

        Assert.True(moved.IsSuccess);
        Assert.Equal(new CutNumber(1, 1, 8), card.CutNumber);
        Assert.Equal(new CutNumber(1, 1, 8, "a"), suffix.CutNumber);
        Assert.Equal("转身", card.Note);
        Assert.Equal(@"C:\work\EP01_S01_C003_原画.clip", card.Mounts[0].FilePath.Value);
    }

    [Fact]
    public void Clone_ShouldKeepCardIdsAndStayIndependent()
    {
        var plan = CutPlan.Create(ProjectId.New());
        var card = plan.AddCard(new CutNumber(1, 1, 1), "原备注").Value!;
        var clone = plan.Clone();

        Assert.Equal(card.Id, clone.Cards[0].Id);
        Assert.True(clone.UpdateCardNote(card.Id, "改过").IsSuccess);
        Assert.Equal("原备注", card.Note);
        Assert.Equal("改过", clone.Cards[0].Note);
    }
}
