using CutLab.Application.Common;
using CutLab.Application.Common.Interfaces;
using CutLab.Application.Operations.ExecuteArchive;
using CutLab.Application.Operations.IncompleteBatch;
using CutLab.Application.Operations.UndoLastOperation;
using CutLab.Application.Projects.CreateProject;
using CutLab.Domain.Cuts;
using CutLab.Domain.Operations;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;
using CutLab.Infrastructure.Archive;
using CutLab.Infrastructure.FileSystem;
using CutLab.Infrastructure.Naming;
using CutLab.Infrastructure.Persistence;

namespace CutLab.Application.Tests;

public class UndoAndRecoveryTests
{
    [Fact]
    public async Task Undo_ShouldDeleteUnchangedCopiesAndKeepOriginals()
    {
        var fixture = await CreateArchivedFixtureAsync("undo-ok");
        try
        {
            var undo = await fixture.UndoHandler.HandleAsync(new UndoLastOperationCommand(fixture.ProjectId));

            Assert.True(undo.IsSuccess);
            Assert.Contains(undo.Value!.Items, item =>
                item.Kind == OperationKind.Copy && item.Outcome == RevertOutcome.Recovered);
            Assert.Equal(
                undo.Value.Items.Count(item => item.Outcome == RevertOutcome.Recovered),
                undo.Value.RecoveredCount);
            Assert.True(File.Exists(fixture.SourceFile));
            Assert.Empty(Directory.GetFiles(fixture.ArchiveDir, "*.png", SearchOption.AllDirectories));
            Assert.True(Directory.Exists(fixture.ArchiveDir));
            Assert.Empty(Directory.GetFileSystemEntries(fixture.ArchiveDir));
            var undone = await fixture.BatchRepository.GetLastAppliedAsync(fixture.ProjectId);
            Assert.Null(undone);
        }
        finally
        {
            fixture.Dispose();
        }
    }

    [Fact]
    public async Task Undo_ShouldRestoreFilesFromHistoricalRenameBatch()
    {
        var tempDir = CreateTempDir("undo-rename");
        var sourceFile = Path.Combine(tempDir, "1卡原画.png");
        var renamedFile = Path.Combine(tempDir, "EP01_S01_C001_原画.png");
        await File.WriteAllTextAsync(sourceFile, "test");

        try
        {
            var projectRepository = new JsonProjectRepository(Path.Combine(tempDir, "store"));
            var batchRepository = new InMemoryOperationBatchRepository();
            var projectId = (await new CreateProjectHandler(projectRepository, new JsonUnitOfWork()).HandleAsync(
                new CreateProjectCommand(
                    "Undo Rename",
                    1,
                    "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
                    "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}",
                    ["原画"],
                    tempDir))).Value!;

            File.Move(sourceFile, renamedFile);
            var info = new FileInfo(renamedFile);
            var batch = OperationBatch.Create(projectId, BatchOperationType.Rename);
            var entry = batch.AddEntry(OperationKind.Rename, new FilePath(sourceFile), new FilePath(renamedFile));
            entry.MarkSuccess();
            entry.RecordCompletion(info.Length, info.LastWriteTimeUtc.Ticks);
            Assert.True(batch.Complete().IsSuccess);
            await batchRepository.SaveAsync(batch);

            var undo = await new UndoLastOperationHandler(
                batchRepository,
                new LocalFileSystemGateway(),
                new JsonUnitOfWork(),
                projectRepository).HandleAsync(new UndoLastOperationCommand(projectId));

            Assert.True(undo.IsSuccess);
            Assert.Equal(1, undo.Value!.RecoveredCount);
            Assert.True(File.Exists(sourceFile));
            Assert.False(File.Exists(renamedFile));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Undo_ShouldKeepChangedCopyAndNotInflateRecoveredCount()
    {
        var fixture = await CreateArchivedFixtureAsync("undo-changed");
        try
        {
            var archived = Directory.GetFiles(fixture.ArchiveDir, "*.png", SearchOption.AllDirectories).Single();
            await File.WriteAllTextAsync(archived, "changed-after-archive");

            var undo = await fixture.UndoHandler.HandleAsync(new UndoLastOperationCommand(fixture.ProjectId));

            Assert.True(undo.IsSuccess);
            Assert.Equal(0, undo.Value!.RecoveredCount);
            Assert.Contains(undo.Value.Items, item => item.Outcome == RevertOutcome.ChangedNotReverted);
            Assert.True(File.Exists(archived));
            Assert.Equal("changed-after-archive", await File.ReadAllTextAsync(archived));
            Assert.True(File.Exists(fixture.SourceFile));
            var stillApplied = await fixture.BatchRepository.GetLastAppliedAsync(fixture.ProjectId);
            Assert.NotNull(stillApplied);
            Assert.Equal(BatchStatus.Applied, stillApplied!.Status);
        }
        finally
        {
            fixture.Dispose();
        }
    }

    [Fact]
    public async Task Undo_ShouldCountMissingCopyWithoutClaimingRecovery()
    {
        var fixture = await CreateArchivedFixtureAsync("undo-missing");
        try
        {
            var archived = Directory.GetFiles(fixture.ArchiveDir, "*.png", SearchOption.AllDirectories).Single();
            File.Delete(archived);

            var undo = await fixture.UndoHandler.HandleAsync(new UndoLastOperationCommand(fixture.ProjectId));

            Assert.True(undo.IsSuccess);
            Assert.DoesNotContain(undo.Value!.Items, item =>
                item.Kind == OperationKind.Copy && item.Outcome == RevertOutcome.Recovered);
            Assert.Contains(undo.Value.Items, item =>
                item.Kind == OperationKind.Copy && item.Outcome == RevertOutcome.NotFound);
            Assert.Equal(
                undo.Value.Items.Count(item => item.Outcome == RevertOutcome.Recovered),
                undo.Value.RecoveredCount);
            Assert.True(File.Exists(fixture.SourceFile));
        }
        finally
        {
            fixture.Dispose();
        }
    }

    [Fact]
    public async Task Undo_ShouldNotDeleteCopyWhenHistoryHasNoStamp()
    {
        var fixture = await CreateArchivedFixtureAsync("undo-old");
        try
        {
            var archived = Directory.GetFiles(fixture.ArchiveDir, "*.png", SearchOption.AllDirectories).Single();
            var applied = await fixture.BatchRepository.GetLastAppliedAsync(fixture.ProjectId);
            Assert.NotNull(applied);

            var stripped = OperationBatch.Restore(
                applied!.Id,
                applied.ProjectId,
                applied.OperationType,
                applied.Status,
                applied.AppliedAt,
                applied.Entries.Select(entry => FileOperationEntry.Restore(
                    entry.Id,
                    entry.Kind,
                    entry.SourcePath,
                    entry.TargetPath,
                    entry.Success)));
            await fixture.BatchRepository.SaveAsync(stripped);

            var undo = await fixture.UndoHandler.HandleAsync(new UndoLastOperationCommand(fixture.ProjectId));

            Assert.True(undo.IsSuccess);
            Assert.Equal(0, undo.Value!.RecoveredCount);
            Assert.Contains(undo.Value.Items, item => item.Outcome == RevertOutcome.Unverifiable);
            Assert.True(File.Exists(archived));
            var stillApplied = await fixture.BatchRepository.GetLastAppliedAsync(fixture.ProjectId);
            Assert.NotNull(stillApplied);
            Assert.Equal(BatchStatus.Applied, stillApplied!.Status);
        }
        finally
        {
            fixture.Dispose();
        }
    }

    [Fact]
    public async Task ExecuteArchive_ShouldNotWriteWhenPlanCannotBeSaved()
    {
        var tempDir = CreateTempDir("plan-fail");
        try
        {
            var sourceDir = Path.Combine(tempDir, "Assets");
            var archiveDir = Path.Combine(tempDir, "Archive");
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(archiveDir);
            var sourceFile = Path.Combine(sourceDir, "C001.png");
            await File.WriteAllTextAsync(sourceFile, "keep");

            var setup = await CreateProjectWithMountAsync(tempDir, archiveDir, sourceFile);
            var handler = new ExecuteArchiveHandler(
                setup.ProjectRepository,
                setup.SessionRepository,
                setup.CutPlanRepository,
                new FailingBatchRepository(failOnSaveNumber: 1),
                new LocalFileSystemGateway(),
                new TemplateArchivePathResolver(),
                new TemplateNamingService(),
                new JsonUnitOfWork());

            var preview = await handler.HandleAsync(new ExecuteArchiveCommand(
                setup.ProjectId,
                null,
                ArchiveExecutionMode.CopyFiles,
                DryRun: true));
            var result = await handler.HandleAsync(new ExecuteArchiveCommand(
                setup.ProjectId,
                null,
                ArchiveExecutionMode.CopyFiles,
                DryRun: false,
                ExpectedFingerprint: preview.Value!.Fingerprint));

            Assert.True(result.IsFailure);
            Assert.Contains("未开始写入", result.Error);
            Assert.Empty(Directory.GetFiles(archiveDir, "*.png", SearchOption.AllDirectories));
            Assert.True(File.Exists(sourceFile));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Recover_ShouldExplainPartialCopyAndStayIdempotent()
    {
        var tempDir = CreateTempDir("recover");
        try
        {
            var sourceDir = Path.Combine(tempDir, "Assets");
            var archiveDir = Path.Combine(tempDir, "Archive");
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(archiveDir);
            var sourceFile = Path.Combine(sourceDir, "C001.png");
            await File.WriteAllTextAsync(sourceFile, "partial");

            var setup = await CreateProjectWithMountAsync(tempDir, archiveDir, sourceFile);
            var targetDir = Path.Combine(archiveDir, "EP01", "S01", "C001", "原画");
            Directory.CreateDirectory(targetDir);
            var targetFile = Path.Combine(targetDir, "EP01_S01_C001_原画.png");
            File.Copy(sourceFile, targetFile);
            var info = new FileInfo(targetFile);

            var batch = OperationBatch.Create(setup.ProjectId, BatchOperationType.Copy);
            var entry = batch.AddEntry(OperationKind.Copy, new FilePath(sourceFile), new FilePath(targetFile));
            entry.MarkSuccess();
            entry.RecordCompletion(info.Length, info.LastWriteTimeUtc.Ticks);
            await setup.BatchRepository.SaveAsync(batch);

            var inspect = await new InspectIncompleteBatchesHandler(setup.BatchRepository, new LocalFileSystemGateway())
                .HandleAsync(new InspectIncompleteBatchesQuery(setup.ProjectId));
            Assert.True(inspect.IsSuccess);
            Assert.Single(inspect.Value!);
            Assert.Contains(inspect.Value![0].Items, item => item.CanSafelyRollback);

            var recoverHandler = new RecoverIncompleteBatchHandler(
                setup.BatchRepository,
                new LocalFileSystemGateway(),
                setup.CutPlanRepository,
                setup.ProjectRepository,
                new JsonUnitOfWork());
            var first = await recoverHandler.HandleAsync(new RecoverIncompleteBatchCommand(
                setup.ProjectId,
                batch.Id,
                IncompleteBatchChoice.RollbackSafeItems));
            var second = await recoverHandler.HandleAsync(new RecoverIncompleteBatchCommand(
                setup.ProjectId,
                batch.Id,
                IncompleteBatchChoice.RollbackSafeItems));

            Assert.True(first.IsSuccess);
            Assert.Equal(1, first.Value!.RecoveredCount);
            Assert.False(File.Exists(targetFile));
            Assert.True(File.Exists(sourceFile));
            Assert.True(Directory.Exists(archiveDir));
            Assert.Empty(Directory.GetFileSystemEntries(archiveDir));
            Assert.True(second.IsSuccess);
            Assert.Equal(0, second.Value!.RecoveredCount);
            Assert.Empty(await setup.BatchRepository.ListPendingAsync(setup.ProjectId));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteArchive_ShouldRemoveEmptyDirectoriesAfterMidBatchFailure()
    {
        var tempDir = CreateTempDir("mid-fail-dirs");
        try
        {
            var sourceDir = Path.Combine(tempDir, "Assets");
            var archiveDir = Path.Combine(tempDir, "Archive");
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(archiveDir);
            var firstSource = Path.Combine(sourceDir, "EP01_S01_C001_原画.png");
            var secondSource = Path.Combine(sourceDir, "EP01_S01_C002_原画.png");
            await File.WriteAllTextAsync(firstSource, "first");
            await File.WriteAllTextAsync(secondSource, "second");

            var projectRepository = new JsonProjectRepository(Path.Combine(tempDir, "store"));
            var sessionRepository = new InMemoryScanSessionRepository();
            var cutPlanRepository = new JsonCutPlanRepository(Path.Combine(tempDir, "cutplans"));
            var batchRepository = new InMemoryOperationBatchRepository();
            var projectId = (await new CreateProjectHandler(projectRepository, new JsonUnitOfWork()).HandleAsync(
                new CreateProjectCommand(
                    "Mid Fail",
                    1,
                    "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
                    "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}",
                    ["原画"],
                    archiveDir))).Value!;

            var plan = CutPlan.Create(projectId);
            var first = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
            var second = plan.AddCard(new CutNumber(1, 1, 2)).Value!;
            Assert.True(plan.Mount(first.Id, new FilePath(firstSource), "原画", null, MountSource.Manual).IsSuccess);
            Assert.True(plan.Mount(second.Id, new FilePath(secondSource), "原画", null, MountSource.Manual).IsSuccess);
            await cutPlanRepository.SaveAsync(plan);

            var blockedDir = Path.Combine(archiveDir, "EP01", "S01", "C002");
            Directory.CreateDirectory(Path.GetDirectoryName(blockedDir)!);
            await File.WriteAllTextAsync(blockedDir, "not-a-directory");

            var handler = new ExecuteArchiveHandler(
                projectRepository,
                sessionRepository,
                cutPlanRepository,
                batchRepository,
                new LocalFileSystemGateway(),
                new TemplateArchivePathResolver(),
                new TemplateNamingService(),
                new JsonUnitOfWork());
            var preview = await handler.HandleAsync(new ExecuteArchiveCommand(
                projectId,
                null,
                ArchiveExecutionMode.CopyFiles,
                DryRun: true));
            var result = await handler.HandleAsync(new ExecuteArchiveCommand(
                projectId,
                null,
                ArchiveExecutionMode.CopyFiles,
                DryRun: false,
                ExpectedFingerprint: preview.Value!.Fingerprint));

            Assert.True(result.IsFailure);
            Assert.Contains("回滚", result.Error);
            Assert.True(File.Exists(firstSource));
            Assert.True(File.Exists(secondSource));
            Assert.Empty(Directory.GetFiles(archiveDir, "*.png", SearchOption.AllDirectories));
            Assert.False(Directory.Exists(Path.Combine(archiveDir, "EP01", "S01", "C001")));
            Assert.True(File.Exists(blockedDir));
            Assert.True(Directory.Exists(archiveDir));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteArchive_ShouldLeavePendingBatchWhenAppliedHistoryCannotBeSaved()
    {
        var tempDir = CreateTempDir("history-fail");
        try
        {
            var sourceDir = Path.Combine(tempDir, "Assets");
            var archiveDir = Path.Combine(tempDir, "Archive");
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(archiveDir);
            var sourceFile = Path.Combine(sourceDir, "C001.png");
            await File.WriteAllTextAsync(sourceFile, "copied");

            var setup = await CreateProjectWithMountAsync(tempDir, archiveDir, sourceFile);
            var batchRepository = new FailingBatchRepository(failOnSaveNumber: 3);
            var handler = new ExecuteArchiveHandler(
                setup.ProjectRepository,
                setup.SessionRepository,
                setup.CutPlanRepository,
                batchRepository,
                new LocalFileSystemGateway(),
                new TemplateArchivePathResolver(),
                new TemplateNamingService(),
                new JsonUnitOfWork());

            var preview = await handler.HandleAsync(new ExecuteArchiveCommand(
                setup.ProjectId,
                null,
                ArchiveExecutionMode.CopyFiles,
                DryRun: true));
            var result = await handler.HandleAsync(new ExecuteArchiveCommand(
                setup.ProjectId,
                null,
                ArchiveExecutionMode.CopyFiles,
                DryRun: false,
                ExpectedFingerprint: preview.Value!.Fingerprint));

            Assert.True(result.IsFailure);
            Assert.NotEmpty(Directory.GetFiles(archiveDir, "*.png", SearchOption.AllDirectories));
            Assert.True(File.Exists(sourceFile));

            var inspect = await new InspectIncompleteBatchesHandler(batchRepository, new LocalFileSystemGateway())
                .HandleAsync(new InspectIncompleteBatchesQuery(setup.ProjectId));
            Assert.True(inspect.IsSuccess);
            Assert.Single(inspect.Value!);
            Assert.Contains(inspect.Value![0].Items, item =>
                item.Kind == OperationKind.Copy && item.CanSafelyRollback);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task<ArchiveFixture> CreateArchivedFixtureAsync(string name)
    {
        var tempDir = CreateTempDir(name);
        var sourceDir = Path.Combine(tempDir, "Assets");
        var archiveDir = Path.Combine(tempDir, "Archive");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(archiveDir);
        var sourceFile = Path.Combine(sourceDir, "C001.png");
        await File.WriteAllTextAsync(sourceFile, "original");

        var setup = await CreateProjectWithMountAsync(tempDir, archiveDir, sourceFile);
        var handler = new ExecuteArchiveHandler(
            setup.ProjectRepository,
            setup.SessionRepository,
            setup.CutPlanRepository,
            setup.BatchRepository,
            new LocalFileSystemGateway(),
            new TemplateArchivePathResolver(),
            new TemplateNamingService(),
            new JsonUnitOfWork());
        var preview = await handler.HandleAsync(new ExecuteArchiveCommand(
            setup.ProjectId,
            null,
            ArchiveExecutionMode.CopyFiles,
            DryRun: true));
        var archived = await handler.HandleAsync(new ExecuteArchiveCommand(
            setup.ProjectId,
            null,
            ArchiveExecutionMode.CopyFiles,
            DryRun: false,
            ExpectedFingerprint: preview.Value!.Fingerprint));
        Assert.True(archived.IsSuccess);

        return new ArchiveFixture(
            tempDir,
            archiveDir,
            sourceFile,
            setup.ProjectId,
            setup.BatchRepository,
            new UndoLastOperationHandler(
                setup.BatchRepository,
                new LocalFileSystemGateway(),
                new JsonUnitOfWork(),
                setup.ProjectRepository));
    }

    private static async Task<ProjectSetup> CreateProjectWithMountAsync(
        string tempDir,
        string archiveDir,
        string sourceFile)
    {
        var projectRepository = new JsonProjectRepository(Path.Combine(tempDir, "store"));
        var sessionRepository = new InMemoryScanSessionRepository();
        var cutPlanRepository = new JsonCutPlanRepository(Path.Combine(tempDir, "cutplans"));
        var batchRepository = new InMemoryOperationBatchRepository();
        var projectId = (await new CreateProjectHandler(projectRepository, new JsonUnitOfWork()).HandleAsync(
            new CreateProjectCommand(
                "Undo Recovery",
                1,
                "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
                "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}",
                ["原画"],
                archiveDir))).Value!;

        var plan = CutPlan.Create(projectId);
        var card = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
        Assert.True(plan.Mount(card.Id, new FilePath(sourceFile), "原画", null, MountSource.Manual).IsSuccess);
        await cutPlanRepository.SaveAsync(plan);

        return new ProjectSetup(
            projectId,
            projectRepository,
            sessionRepository,
            cutPlanRepository,
            batchRepository);
    }

    private static string CreateTempDir(string name)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CutLabTests", Guid.NewGuid().ToString("N"), name);
        Directory.CreateDirectory(tempDir);
        return tempDir;
    }

    private sealed record ProjectSetup(
        ProjectId ProjectId,
        JsonProjectRepository ProjectRepository,
        InMemoryScanSessionRepository SessionRepository,
        JsonCutPlanRepository CutPlanRepository,
        InMemoryOperationBatchRepository BatchRepository);

    private sealed class ArchiveFixture : IDisposable
    {
        public ArchiveFixture(
            string tempDir,
            string archiveDir,
            string sourceFile,
            ProjectId projectId,
            InMemoryOperationBatchRepository batchRepository,
            UndoLastOperationHandler undoHandler)
        {
            TempDir = tempDir;
            ArchiveDir = archiveDir;
            SourceFile = sourceFile;
            ProjectId = projectId;
            BatchRepository = batchRepository;
            UndoHandler = undoHandler;
        }

        public string TempDir { get; }
        public string ArchiveDir { get; }
        public string SourceFile { get; }
        public ProjectId ProjectId { get; }
        public InMemoryOperationBatchRepository BatchRepository { get; }
        public UndoLastOperationHandler UndoHandler { get; }

        public void Dispose()
        {
            if (Directory.Exists(TempDir))
            {
                Directory.Delete(TempDir, recursive: true);
            }
        }
    }

    private sealed class FailingBatchRepository : IOperationBatchRepository
    {
        private readonly InMemoryOperationBatchRepository _inner = new();
        private readonly int _failOnSaveNumber;
        private int _saveCount;

        public FailingBatchRepository(int failOnSaveNumber)
        {
            _failOnSaveNumber = failOnSaveNumber;
        }

        public Task SaveAsync(OperationBatch batch, CancellationToken cancellationToken = default)
        {
            _saveCount++;
            if (_saveCount == _failOnSaveNumber)
            {
                throw new IOException("模拟操作历史保存失败。");
            }

            return _inner.SaveAsync(batch, cancellationToken);
        }

        public Task<OperationBatch?> GetLastAppliedAsync(
            ProjectId projectId,
            CancellationToken cancellationToken = default) =>
            _inner.GetLastAppliedAsync(projectId, cancellationToken);

        public Task<IReadOnlyList<OperationBatch>> ListRecentAsync(
            ProjectId projectId,
            int limit = 20,
            CancellationToken cancellationToken = default) =>
            _inner.ListRecentAsync(projectId, limit, cancellationToken);

        public Task<IReadOnlyList<OperationBatch>> ListPendingAsync(
            ProjectId projectId,
            CancellationToken cancellationToken = default) =>
            _inner.ListPendingAsync(projectId, cancellationToken);

        public Task<OperationBatch?> GetByIdAsync(
            ProjectId projectId,
            Guid batchId,
            CancellationToken cancellationToken = default) =>
            _inner.GetByIdAsync(projectId, batchId, cancellationToken);
    }
}
