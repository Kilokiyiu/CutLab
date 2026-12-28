using CutLab.Application.Operations.ReorderCuts;
using CutLab.Application.Projects.CreateProject;
using CutLab.Application.Scanning.ScanFolder;
using CutLab.Domain.ValueObjects;
using CutLab.Infrastructure.FileSystem;
using CutLab.Infrastructure.Naming;
using CutLab.Infrastructure.Persistence;
using CutLab.Infrastructure.Recognition;

namespace CutLab.Application.Tests;

public class ReorderCutsHandlerTests
{
    [Fact]
    public async Task HandleAsync_ShouldRenumberCutsWhenMovedEarlier()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CutLabTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            await File.WriteAllTextAsync(Path.Combine(tempDir, "EP01_S01_C001_原画.png"), "a");
            await File.WriteAllTextAsync(Path.Combine(tempDir, "EP01_S01_C002_原画.png"), "b");
            await File.WriteAllTextAsync(Path.Combine(tempDir, "EP01_S01_C003_原画.png"), "c");

            var projectRepository = new JsonProjectRepository(Path.Combine(tempDir, "store"));
            var sessionRepository = new InMemoryScanSessionRepository();
            var batchRepository = new InMemoryOperationBatchRepository();
            var fileSystem = new LocalFileSystemGateway();
            var naming = new TemplateNamingService();
            var unitOfWork = new JsonUnitOfWork();

            var createHandler = new CreateProjectHandler(projectRepository, unitOfWork);
            var projectId = (await createHandler.HandleAsync(new CreateProjectCommand(
                "Reorder Test",
                1,
                "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
                "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}",
                ["原画"],
                tempDir))).Value!;

            var scanHandler = new ScanFolderHandler(
                projectRepository,
                sessionRepository,
                fileSystem,
                new RegexRecognitionService(),
                naming);

            var scanResult = await scanHandler.HandleAsync(new ScanFolderCommand(projectId, tempDir, false));
            var handler = new ReorderCutsHandler(
                projectRepository,
                sessionRepository,
                batchRepository,
                fileSystem,
                naming,
                unitOfWork);

            var result = await handler.HandleAsync(new ReorderCutsCommand(
                projectId,
                scanResult.Value!.SessionId,
                Episode: 1,
                Scene: 1,
                MovedCut: 3,
                TargetIndex: 0,
                DryRun: false));

            Assert.True(result.IsSuccess);
            Assert.Equal(3, result.Value!.RenamedCount);
            Assert.True(File.Exists(Path.Combine(tempDir, "EP01_S01_C001_原画.png")));
            Assert.True(File.Exists(Path.Combine(tempDir, "EP01_S01_C002_原画.png")));
            Assert.True(File.Exists(Path.Combine(tempDir, "EP01_S01_C003_原画.png")));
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
    public async Task HandleAsync_ShouldOnlyRenumberRequestedSceneWhenAnotherSceneHasMoreFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CutLabTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            string[] sceneOne =
            [
                "EP01_S01_C001_原画.png",
                "EP01_S01_C002_原画.png",
                "EP01_S01_C003_原画.png",
                "EP01_S01_C004_原画.png",
                "EP01_S01_C005_原画.png"
            ];
            string[] sceneTwo =
            [
                "EP01_S02_C001_原画.png",
                "EP01_S02_C002_原画.png",
                "EP01_S02_C002a_原画.png",
                "EP01_S02_C003_原画.png"
            ];
            foreach (var name in sceneOne.Concat(sceneTwo))
            {
                await File.WriteAllTextAsync(Path.Combine(tempDir, name), name);
            }

            var projectRepository = new JsonProjectRepository(Path.Combine(tempDir, "store"));
            var sessionRepository = new InMemoryScanSessionRepository();
            var batchRepository = new InMemoryOperationBatchRepository();
            var fileSystem = new LocalFileSystemGateway();
            var naming = new TemplateNamingService();
            var unitOfWork = new JsonUnitOfWork();

            var createHandler = new CreateProjectHandler(projectRepository, unitOfWork);
            var projectId = (await createHandler.HandleAsync(new CreateProjectCommand(
                "Scene Reorder Test",
                1,
                "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
                "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}",
                ["原画"],
                tempDir))).Value!;

            var scanHandler = new ScanFolderHandler(
                projectRepository,
                sessionRepository,
                fileSystem,
                new RegexRecognitionService(),
                naming);

            var scanResult = await scanHandler.HandleAsync(new ScanFolderCommand(projectId, tempDir, false));
            var handler = new ReorderCutsHandler(
                projectRepository,
                sessionRepository,
                batchRepository,
                fileSystem,
                naming,
                unitOfWork);

            var result = await handler.HandleAsync(new ReorderCutsCommand(
                projectId,
                scanResult.Value!.SessionId,
                Episode: 1,
                Scene: 2,
                MovedCut: 2,
                TargetIndex: 0,
                DryRun: false));

            Assert.True(result.IsSuccess);
            Assert.All(result.Value!.Items, item => Assert.Contains("_S02_", item.SourcePath.Value));
            foreach (var name in sceneOne)
            {
                Assert.Equal(name, await File.ReadAllTextAsync(Path.Combine(tempDir, name)));
            }

            Assert.Equal("EP01_S02_C002_原画.png", await File.ReadAllTextAsync(Path.Combine(tempDir, "EP01_S02_C001_原画.png")));
            Assert.Equal("EP01_S02_C002a_原画.png", await File.ReadAllTextAsync(Path.Combine(tempDir, "EP01_S02_C001a_原画.png")));
            Assert.Equal("EP01_S02_C001_原画.png", await File.ReadAllTextAsync(Path.Combine(tempDir, "EP01_S02_C002_原画.png")));
            Assert.Equal("EP01_S02_C003_原画.png", await File.ReadAllTextAsync(Path.Combine(tempDir, "EP01_S02_C003_原画.png")));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
