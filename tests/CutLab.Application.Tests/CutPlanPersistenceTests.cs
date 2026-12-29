using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;
using CutLab.Infrastructure.Persistence;

namespace CutLab.Application.Tests;

public class CutPlanPersistenceTests
{
    [Fact]
    public async Task Repository_ShouldRoundTripCardsMountsAndUnmountedFiles()
    {
        var tempDir = CreateTempDir();
        try
        {
            var repository = new JsonCutPlanRepository(Path.Combine(tempDir, "cutplans"));
            var projectId = ProjectId.New();
            var archivedMount = CutMount.Restore(
                Guid.NewGuid(),
                new FilePath(@"C:\work\EP01_S01_C001_原画.clip"),
                "原画",
                new VersionTag("v2"),
                MountSource.Manual,
                isAdopted: true,
                new FilePath(@"D:\archive\EP01_S01_C001_原画.clip"));
            var card = CutCard.Restore(
                Guid.NewGuid(),
                new CutNumber(1, 1, 1, "a"),
                "第一行\n第二行",
                CutProductionStatus.InProgress,
                [archivedMount]);
            var plan = CutPlan.Restore(
                Guid.NewGuid(),
                projectId,
                [card],
                [@"C:\work\旧原画.clip"],
                [new UnmountedFile(new FilePath(@"C:\work\草稿.png"), "待查")],
                @"C:\work",
                [@"C:\work", @"C:\work-2"],
                manualMountWorkflowReady: true);

            await repository.SaveAsync(plan);
            var loaded = await repository.GetByProjectAsync(projectId);

            Assert.NotNull(loaded);
            Assert.Equal(plan.Id, loaded!.Id);
            Assert.Equal(@"C:\work", loaded.SourcePath);
            Assert.Equal([@"C:\work", @"C:\work-2"], loaded.ScannedFolders);
            Assert.True(loaded.ManualMountWorkflowReady);
            var loadedCard = Assert.Single(loaded.Cards);
            Assert.Equal(card.Id, loadedCard.Id);
            Assert.Equal(new CutNumber(1, 1, 1, "a"), loadedCard.CutNumber);
            Assert.Equal("第一行\n第二行", loadedCard.Note);
            Assert.Equal(CutProductionStatus.InProgress, loadedCard.Status);
            var loadedMount = Assert.Single(loadedCard.Mounts);
            Assert.Equal(archivedMount.Id, loadedMount.Id);
            Assert.Equal(archivedMount.FilePath, loadedMount.FilePath);
            Assert.Equal("原画", loadedMount.AssetTypeLabel);
            Assert.Equal(new VersionTag("v2"), loadedMount.VersionTag);
            Assert.Equal(MountSource.Manual, loadedMount.Source);
            Assert.True(loadedMount.IsAdopted);
            Assert.Equal(archivedMount.ArchivedPath, loadedMount.ArchivedPath);
            Assert.Equal([@"C:\work\旧原画.clip"], loaded.ManuallyUnmountedPaths);
            var unmounted = Assert.Single(loaded.UnmountedFiles);
            Assert.Equal(@"C:\work\草稿.png", unmounted.FilePath.Value);
            Assert.Equal("待查", unmounted.Note);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Repository_ShouldReturnNullWhenMissingAndThrowWhenCorrupted()
    {
        var tempDir = CreateTempDir();
        try
        {
            var storeDir = Path.Combine(tempDir, "cutplans");
            var repository = new JsonCutPlanRepository(storeDir);
            var projectId = ProjectId.New();

            Assert.Null(await repository.GetByProjectAsync(projectId));

            var legacyId = ProjectId.New();
            var legacyJson =
                "{\n" +
                "  \"SchemaVersion\": 1,\n" +
                "  \"Id\": \"" + Guid.NewGuid() + "\",\n" +
                "  \"ProjectId\": \"" + legacyId.Value + "\",\n" +
                "  \"SourcePath\": \"C:\\\\work\",\n" +
                "  \"Cards\": [],\n" +
                "  \"ManuallyUnmountedPaths\": [],\n" +
                "  \"UnmountedFiles\": []\n" +
                "}";
            File.WriteAllText(Path.Combine(storeDir, $"{legacyId.Value:D}.json"), legacyJson);
            var legacy = await repository.GetByProjectAsync(legacyId);
            Assert.NotNull(legacy);
            Assert.False(legacy!.ManualMountWorkflowReady);
            Assert.Equal([@"C:\work"], legacy.ScannedFolders);

            File.WriteAllText(Path.Combine(storeDir, $"{projectId.Value}.json"), "{ not json");

            await Assert.ThrowsAsync<InvalidDataException>(() => repository.GetByProjectAsync(projectId));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Migrate_ShouldGroupRowsIntoCardsAndLeaveTheLegacyFileUntouched()
    {
        var tempDir = CreateTempDir();
        try
        {
            var projectId = ProjectId.New();
            var migrator = new LegacyCutCatalogMigrator(tempDir);
            var legacyPath = migrator.GetLegacyPath(projectId);
            File.WriteAllText(legacyPath, """
                {
                  "projectId": "00000000-0000-0000-0000-000000000000",
                  "sourcePath": "C:\\work",
                  "entries": [
                    { "cutId": "EP01_S01_C001", "episode": 1, "scene": 1, "cut": 1, "sourcePath": "C:\\work\\EP01_S01_C001_原画.clip", "assetTypeLabel": "原画", "note": "第一行" },
                    { "cutId": "EP01_S01_C001", "episode": 1, "scene": 1, "cut": 1, "sourcePath": "C:\\work\\EP01_S01_C001_原画_v2.clip", "assetTypeLabel": "原画", "note": "第二行", "isManuallyEdited": true },
                    { "cutId": "EP01_S02_C001", "episode": 1, "scene": 2, "cut": 1, "sourcePath": "C:\\work\\EP01_S02_C001_原画.clip", "assetTypeLabel": "原画", "note": "" },
                    { "cutId": "EP01_S01_C004", "episode": 1, "scene": 1, "cut": 4, "sourcePath": "", "assetTypeLabel": "动画", "note": "待画", "isPlaceholder": true },
                    { "cutId": "EP01_S01_C002", "episode": 1, "scene": 1, "cut": 2, "sourcePath": "", "status": "MissingCut", "isMissingCut": true },
                    { "cutId": "", "sourcePath": "C:\\work\\草稿.png", "assetTypeLabel": "—", "note": "待查" },
                    { "cutId": "EP01_S01_C001", "episode": 1, "scene": 1, "cut": 1, "sourcePath": "C:\\work\\EP01_S01_C001_原画.clip", "assetTypeLabel": "原画", "note": "第一行" }
                  ]
                }
                """);
            var before = File.ReadAllBytes(legacyPath);

            var result = migrator.Migrate(projectId);

            Assert.True(result.IsSuccess, result.Error);
            var migration = result.Value!;
            Assert.Equal(3, migration.CardCount);
            Assert.Equal(3, migration.MountCount);
            Assert.Equal(1, migration.UnmountedFileCount);
            Assert.Equal(1, migration.SkippedMissingCutRows);
            Assert.Single(migration.Warnings);

            var plan = migration.Plan;
            var c001 = plan.FindCard(new CutNumber(1, 1, 1))!;
            Assert.Equal("第一行\n第二行", c001.Note);
            Assert.Equal(2, c001.Mounts.Count);
            Assert.True(c001.Mounts[0].IsAdopted);
            Assert.False(c001.Mounts[1].IsAdopted);
            Assert.Equal(MountSource.Automatic, c001.Mounts[0].Source);
            Assert.Equal(MountSource.Manual, c001.Mounts[1].Source);

            var otherScene = plan.FindCard(new CutNumber(1, 2, 1))!;
            Assert.Single(otherScene.Mounts);
            Assert.NotEqual(c001.Id, otherScene.Id);

            var placeholder = plan.FindCard(new CutNumber(1, 1, 4))!;
            Assert.Empty(placeholder.Mounts);
            Assert.Equal("待画", placeholder.Note);

            Assert.Null(plan.FindCard(new CutNumber(1, 1, 2)));
            var unmounted = Assert.Single(plan.UnmountedFiles);
            Assert.Equal("待查", unmounted.Note);

            Assert.Equal(before, File.ReadAllBytes(legacyPath));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Migrate_ShouldFailWithoutChangingACorruptedLegacyFile()
    {
        var tempDir = CreateTempDir();
        try
        {
            var projectId = ProjectId.New();
            var migrator = new LegacyCutCatalogMigrator(tempDir);
            var legacyPath = migrator.GetLegacyPath(projectId);
            File.WriteAllText(legacyPath, "{ \"entries\": [ { \"episode\": ");
            var before = File.ReadAllBytes(legacyPath);

            var result = migrator.Migrate(projectId);

            Assert.True(result.IsFailure);
            Assert.Contains("无法读取", result.Error);
            Assert.Equal(before, File.ReadAllBytes(legacyPath));
            Assert.Single(Directory.GetFiles(tempDir));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static string CreateTempDir()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CutLabTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        return tempDir;
    }
}
