using System.Security.Cryptography;
using CutLab.Application.Common;
using CutLab.Application.CutPlans;
using CutLab.Application.Operations.ExecuteArchive;
using CutLab.Application.Projects.CreateProject;
using CutLab.Application.Scanning.ScanFolder;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;
using CutLab.Infrastructure.Archive;
using CutLab.Infrastructure.FileSystem;
using CutLab.Infrastructure.Naming;
using CutLab.Infrastructure.Persistence;
using CutLab.Infrastructure.Recognition;

namespace CutLab.Application.Tests;

public class CutPlanArchiveTests
{
    [Fact]
    public async Task HandleAsync_ShouldCopyAdoptedFilesAndLeaveOriginalsUnchanged()
    {
        var tempDir = CreateTempDir("归档 样本");
        try
        {
            var sourceDir = Path.Combine(tempDir, "Assets");
            var archiveDir = Path.Combine(tempDir, "Archive");
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(archiveDir);

            var sourceFile = Path.Combine(sourceDir, "草稿 原画.png");
            await File.WriteAllTextAsync(sourceFile, "original-bytes");
            var originalHash = HashFile(sourceFile);

            var (projectId, handler, cutPlanRepository) = await CreateCutPlanArchiveHandlerAsync(
                tempDir,
                archiveDir,
                sourceDir,
                sourceFile);

            var preview = await handler.HandleAsync(new ExecuteArchiveCommand(
                projectId,
                SessionId: null,
                ArchiveExecutionMode.CopyFiles,
                DryRun: true));
            Assert.True(preview.IsSuccess);
            Assert.Contains(preview.Value!.Items, item => item.Status == ArchivePlanStatus.Ready);

            var result = await handler.HandleAsync(new ExecuteArchiveCommand(
                projectId,
                SessionId: null,
                ArchiveExecutionMode.CopyFiles,
                DryRun: false,
                ExpectedFingerprint: preview.Value.Fingerprint));

            Assert.True(result.IsSuccess);
            Assert.True(File.Exists(sourceFile));
            Assert.Equal(originalHash, HashFile(sourceFile));

            var archived = Directory.GetFiles(archiveDir, "*.png", SearchOption.AllDirectories);
            Assert.Single(archived);
            Assert.Equal(originalHash, HashFile(archived[0]));
            Assert.Contains("C001", Path.GetFileName(archived[0]), StringComparison.OrdinalIgnoreCase);

            var plan = await cutPlanRepository.GetByProjectAsync(projectId);
            Assert.Equal(
                Path.GetFullPath(archived[0]),
                Path.GetFullPath(plan!.Cards[0].Mounts[0].ArchivedPath!.Value.Value));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task HandleAsync_ShouldListOccupiedTargetAsConflict()
    {
        var tempDir = CreateTempDir("conflict");
        try
        {
            var sourceDir = Path.Combine(tempDir, "Assets");
            var archiveDir = Path.Combine(tempDir, "Archive");
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(archiveDir);

            var sourceFile = Path.Combine(sourceDir, "C001.png");
            await File.WriteAllTextAsync(sourceFile, "keep");

            var occupiedDir = Path.Combine(archiveDir, "EP01", "S01", "C001", "原画");
            Directory.CreateDirectory(occupiedDir);
            var occupiedFile = Path.Combine(occupiedDir, "EP01_S01_C001_原画.png");
            await File.WriteAllTextAsync(occupiedFile, "occupied");

            var (projectId, handler, _) = await CreateCutPlanArchiveHandlerAsync(
                tempDir,
                archiveDir,
                sourceDir,
                sourceFile);

            var preview = await handler.HandleAsync(new ExecuteArchiveCommand(
                projectId,
                SessionId: null,
                ArchiveExecutionMode.CopyFiles,
                DryRun: true,
                ConflictStrategy: ConflictResolutionStrategy.Fail));

            Assert.True(preview.IsSuccess);
            Assert.Contains(preview.Value!.Items, item =>
                item.OperationKind == ArchiveOperationKind.CopyFile
                && item.Status == ArchivePlanStatus.Conflict);
            Assert.Equal("occupied", await File.ReadAllTextAsync(occupiedFile));
            Assert.True(File.Exists(sourceFile));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task HandleAsync_ShouldRejectExecuteWhenPreviewIsStale()
    {
        var tempDir = CreateTempDir("stale");
        try
        {
            var sourceDir = Path.Combine(tempDir, "Assets");
            var archiveDir = Path.Combine(tempDir, "Archive");
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(archiveDir);

            var sourceFile = Path.Combine(sourceDir, "C001.png");
            await File.WriteAllTextAsync(sourceFile, "before");

            var (projectId, handler, _) = await CreateCutPlanArchiveHandlerAsync(
                tempDir,
                archiveDir,
                sourceDir,
                sourceFile);

            var preview = await handler.HandleAsync(new ExecuteArchiveCommand(
                projectId,
                SessionId: null,
                ArchiveExecutionMode.CopyFiles,
                DryRun: true));
            Assert.True(preview.IsSuccess);

            await File.WriteAllTextAsync(sourceFile, "after-change");
            File.SetLastWriteTimeUtc(sourceFile, DateTime.UtcNow.AddMinutes(1));

            var result = await handler.HandleAsync(new ExecuteArchiveCommand(
                projectId,
                SessionId: null,
                ArchiveExecutionMode.CopyFiles,
                DryRun: false,
                ExpectedFingerprint: preview.Value!.Fingerprint));

            Assert.True(result.IsFailure);
            Assert.Contains("重新核对", result.Error);
            Assert.Empty(Directory.GetFiles(archiveDir, "*.png", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task HandleAsync_ShouldKeepMountsAfterRescan()
    {
        var tempDir = CreateTempDir("rescan");
        try
        {
            var sourceDir = Path.Combine(tempDir, "Assets");
            var archiveDir = Path.Combine(tempDir, "Archive");
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(archiveDir);

            var sourceFile = Path.Combine(sourceDir, "C001.png");
            await File.WriteAllTextAsync(sourceFile, "keep-mount");

            var projectRepository = new JsonProjectRepository(Path.Combine(tempDir, "store"));
            var sessionRepository = new InMemoryScanSessionRepository();
            var cutPlanRepository = new JsonCutPlanRepository(Path.Combine(tempDir, "cutplans"));
            var (projectId, handler, _) = await CreateCutPlanArchiveHandlerAsync(
                tempDir,
                archiveDir,
                sourceDir,
                sourceFile,
                projectRepository,
                sessionRepository,
                cutPlanRepository);

            var preview = await handler.HandleAsync(new ExecuteArchiveCommand(
                projectId,
                SessionId: null,
                ArchiveExecutionMode.CopyFiles,
                DryRun: true));
            var archived = await handler.HandleAsync(new ExecuteArchiveCommand(
                projectId,
                SessionId: null,
                ArchiveExecutionMode.CopyFiles,
                DryRun: false,
                ExpectedFingerprint: preview.Value!.Fingerprint));
            Assert.True(archived.IsSuccess);

            var scanHandler = new ScanFolderHandler(
                projectRepository,
                sessionRepository,
                new LocalFileSystemGateway(),
                new RegexRecognitionService(),
                new TemplateNamingService());
            var scan = await scanHandler.HandleAsync(new ScanFolderCommand(projectId, sourceDir, false));
            var apply = await new ApplyScanToCutPlanHandler(cutPlanRepository, sessionRepository)
                .HandleAsync(new ApplyScanToCutPlanCommand(projectId, scan.Value!.SessionId));

            Assert.True(apply.IsSuccess);
            Assert.Single(apply.Value!.Cards);
            Assert.Single(apply.Value.Cards[0].Mounts);
            Assert.Equal(sourceFile, apply.Value.Cards[0].Mounts[0].FilePath.Value);
            Assert.DoesNotContain(apply.Value.UnmountedFiles, file =>
                string.Equals(file.FilePath.Value, sourceFile, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task MountAssetTypeResolver_ShouldReadTypeFromRecognizedFileName()
    {
        var tempDir = CreateTempDir("type-resolve");
        try
        {
            var archiveDir = Path.Combine(tempDir, "Archive");
            Directory.CreateDirectory(archiveDir);
            var projectRepository = new JsonProjectRepository(Path.Combine(tempDir, "store"));
            var projectId = (await new CreateProjectHandler(projectRepository, new JsonUnitOfWork()).HandleAsync(
                new CreateProjectCommand(
                    "Type Resolve",
                    1,
                    "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
                    "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}",
                    ["原画"],
                    archiveDir))).Value!;
            var project = await projectRepository.GetByIdAsync(projectId);
            var recognition = new RegexRecognitionService();

            Assert.Equal(
                "原画",
                MountAssetTypeResolver.FromFileName(recognition, project!, @"C:\work\EP01_S01_C001_原画.png"));
            Assert.Null(MountAssetTypeResolver.FromFileName(recognition, project!, @"C:\work\C001.png"));
            Assert.Null(MountAssetTypeResolver.FromFileName(recognition, project!, @"C:\work\草稿 原画.png"));

            var versioned = MountAssetTypeResolver.Recognize(
                recognition,
                project!,
                @"C:\work\EP01_S01_C001_原画_v2.png");
            Assert.Equal("原画", versioned.AssetTypeLabel);
            Assert.Equal(new VersionTag("v2"), versioned.VersionTag);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task HandleAsync_ShouldSkipMountWithoutAssetType()
    {
        var tempDir = CreateTempDir("skip-untyped");
        try
        {
            var sourceDir = Path.Combine(tempDir, "Assets");
            var archiveDir = Path.Combine(tempDir, "Archive");
            Directory.CreateDirectory(sourceDir);
            Directory.CreateDirectory(archiveDir);
            var sourceFile = Path.Combine(sourceDir, "C001.png");
            await File.WriteAllTextAsync(sourceFile, "untyped");

            var projectRepository = new JsonProjectRepository(Path.Combine(tempDir, "store"));
            var sessionRepository = new InMemoryScanSessionRepository();
            var cutPlanRepository = new JsonCutPlanRepository(Path.Combine(tempDir, "cutplans"));
            var batchRepository = new InMemoryOperationBatchRepository();
            var projectId = (await new CreateProjectHandler(projectRepository, new JsonUnitOfWork()).HandleAsync(
                new CreateProjectCommand(
                    "Skip Untyped",
                    1,
                    "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
                    "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}",
                    ["原画"],
                    archiveDir))).Value!;
            var plan = CutPlan.Create(projectId);
            var card = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
            Assert.True(plan.Mount(card.Id, new FilePath(sourceFile), "—", null, MountSource.Manual).IsSuccess);
            Assert.Null(plan.Cards[0].Mounts[0].AssetTypeLabel);
            await cutPlanRepository.SaveAsync(plan);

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

            Assert.True(preview.IsSuccess);
            Assert.Contains(preview.Value!.Items, item =>
                item.Status == ArchivePlanStatus.Skipped
                && item.Message == "挂载没有可归档的素材类型。");
            Assert.Empty(Directory.GetFiles(archiveDir, "*.png", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task<(ProjectId ProjectId, ExecuteArchiveHandler Handler, JsonCutPlanRepository CutPlanRepository)> CreateCutPlanArchiveHandlerAsync(
        string tempDir,
        string archiveDir,
        string sourceDir,
        string sourceFile,
        JsonProjectRepository? projectRepository = null,
        InMemoryScanSessionRepository? sessionRepository = null,
        JsonCutPlanRepository? cutPlanRepository = null)
    {
        projectRepository ??= new JsonProjectRepository(Path.Combine(tempDir, "store"));
        sessionRepository ??= new InMemoryScanSessionRepository();
        cutPlanRepository ??= new JsonCutPlanRepository(Path.Combine(tempDir, "cutplans"));
        var batchRepository = new InMemoryOperationBatchRepository();
        var unitOfWork = new JsonUnitOfWork();

        var projectId = (await new CreateProjectHandler(projectRepository, unitOfWork).HandleAsync(
            new CreateProjectCommand(
                "Cut Plan Archive",
                1,
                "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
                "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}",
                ["原画"],
                archiveDir))).Value!;

        var plan = CutPlan.Create(projectId);
        var card = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
        Assert.True(plan.Mount(card.Id, new FilePath(sourceFile), "原画", null, MountSource.Manual).IsSuccess);
        await cutPlanRepository.SaveAsync(plan);

        var handler = new ExecuteArchiveHandler(
            projectRepository,
            sessionRepository,
            cutPlanRepository,
            batchRepository,
            new LocalFileSystemGateway(),
            new TemplateArchivePathResolver(),
            new TemplateNamingService(),
            unitOfWork);

        return (projectId, handler, cutPlanRepository);
    }

    private static string CreateTempDir(string name)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CutLabTests", Guid.NewGuid().ToString("N"), name);
        Directory.CreateDirectory(tempDir);
        return tempDir;
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
