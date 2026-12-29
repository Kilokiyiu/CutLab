using CutLab.Application.Projects.CreateProject;
using CutLab.Application.Projects.DeleteProject;
using CutLab.Application.Projects.ProjectFolder;
using CutLab.Domain.Cuts;
using CutLab.Infrastructure.Persistence;

namespace CutLab.Application.Tests;

public class ProjectFolderTests
{
    [Fact]
    public async Task Create_ShouldWriteEnglishFoldersAndProjectData()
    {
        var tempDir = CreateTempDir();
        try
        {
            var harness = CreateHarness(tempDir);
            var result = await harness.CreateHandler.HandleAsync(DefaultCommand(tempDir, "EP01"));

            Assert.True(result.IsSuccess);
            Assert.NotNull(result.Value);

            var projectFolder = Path.Combine(tempDir, "EP01");
            Assert.True(Directory.Exists(Path.Combine(projectFolder, "Assets")));
            Assert.True(Directory.Exists(Path.Combine(projectFolder, "Archive")));
            Assert.True(File.Exists(Path.Combine(projectFolder, "ProjectData", "project.json")));
            Assert.True(File.Exists(Path.Combine(projectFolder, "ProjectData", "cutplan.json")));
            Assert.False(File.Exists(Path.Combine(tempDir, "store", $"{result.Value!.ProjectId.Value}.json")));

            var loaded = await harness.ProjectRepository.GetByIdAsync(result.Value.ProjectId);
            Assert.NotNull(loaded);
            Assert.Equal(Path.Combine(projectFolder, "Archive"), loaded!.RootPath.Value);

            var plan = await harness.CutPlanRepository.GetByProjectAsync(result.Value.ProjectId);
            Assert.NotNull(plan);
            Assert.Equal(Path.Combine(projectFolder, "Assets"), plan!.SourcePath);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Repositories_WithoutIndex_ShouldKeepLocalAppDataLayout()
    {
        var tempDir = CreateTempDir();
        try
        {
            var storeDir = Path.Combine(tempDir, "store");
            var cutPlanDir = Path.Combine(tempDir, "cutplans");
            var projectRepository = new JsonProjectRepository(storeDir);
            var cutPlanRepository = new JsonCutPlanRepository(cutPlanDir);
            var createHandler = new CreateProjectHandler(projectRepository, new JsonUnitOfWork());

            var projectId = (await createHandler.HandleAsync(new CreateProjectCommand(
                "Legacy",
                1,
                "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
                "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}",
                ["分镜"],
                tempDir))).Value!;

            var plan = CutPlan.Create(projectId);
            plan.SetSourcePath(tempDir);
            await cutPlanRepository.SaveAsync(plan);

            Assert.True(File.Exists(Path.Combine(storeDir, $"{projectId.Value}.json")));
            Assert.True(File.Exists(Path.Combine(cutPlanDir, $"{projectId.Value}.json")));
            Assert.NotNull(await projectRepository.GetByIdAsync(projectId));
            Assert.NotNull(await cutPlanRepository.GetByProjectAsync(projectId));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ListRecent_ShouldIncludeFolderProjectAndLegacyProject()
    {
        var tempDir = CreateTempDir();
        try
        {
            var harness = CreateHarness(tempDir);
            var created = await harness.CreateHandler.HandleAsync(DefaultCommand(tempDir, "FolderShow"));
            Assert.True(created.IsSuccess);

            var legacyHandler = new CreateProjectHandler(harness.ProjectRepository, new JsonUnitOfWork());
            var legacyId = (await legacyHandler.HandleAsync(new CreateProjectCommand(
                "LegacyShow",
                1,
                "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
                "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}",
                ["分镜"],
                tempDir))).Value!;

            var recent = await harness.ProjectRepository.ListRecentAsync(10);
            Assert.Contains(recent, project => project.Id == created.Value!.ProjectId);
            Assert.Contains(recent, project => project.Id == legacyId);
            Assert.True(File.Exists(Path.Combine(tempDir, "store", $"{legacyId.Value}.json")));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Import_ShouldCopyAndSkipExistingNamesWithoutChangingOriginals()
    {
        var tempDir = CreateTempDir();
        try
        {
            var harness = CreateHarness(tempDir);
            var created = await harness.CreateHandler.HandleAsync(DefaultCommand(tempDir, "ImportShow"));
            Assert.True(created.IsSuccess);

            var sourceDir = Path.Combine(tempDir, "incoming");
            Directory.CreateDirectory(sourceDir);
            var originalFile = Path.Combine(sourceDir, "shot.png");
            await File.WriteAllTextAsync(originalFile, "original");
            var nestedDir = Path.Combine(sourceDir, "clips");
            Directory.CreateDirectory(nestedDir);
            var nestedFile = Path.Combine(nestedDir, "take.clip");
            await File.WriteAllTextAsync(nestedFile, "clip");

            var first = await harness.ImportHandler.HandleAsync(new ImportProjectAssetsCommand(
                created.Value!.ProjectId,
                [originalFile, nestedDir]));
            Assert.True(first.IsSuccess);
            Assert.Equal(2, first.Value!.CopiedCount);
            Assert.Empty(first.Value.SkippedNames);
            Assert.Equal("original", await File.ReadAllTextAsync(originalFile));
            Assert.True(File.Exists(Path.Combine(created.Value.AssetsPath, "shot.png")));
            Assert.True(File.Exists(Path.Combine(created.Value.AssetsPath, "clips", "take.clip")));

            var second = await harness.ImportHandler.HandleAsync(new ImportProjectAssetsCommand(
                created.Value.ProjectId,
                [originalFile, nestedDir]));
            Assert.True(second.IsSuccess);
            Assert.Equal(0, second.Value!.CopiedCount);
            Assert.Contains("shot.png", second.Value.SkippedNames);
            Assert.Contains("clips", second.Value.SkippedNames);
            Assert.Equal("original", await File.ReadAllTextAsync(Path.Combine(created.Value.AssetsPath, "shot.png")));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Delete_ShouldRemoveProjectDataAndKeepAssets()
    {
        var tempDir = CreateTempDir();
        try
        {
            var harness = CreateHarness(tempDir);
            var created = await harness.CreateHandler.HandleAsync(DefaultCommand(tempDir, "KeepAssets"));
            Assert.True(created.IsSuccess);

            var assetPath = Path.Combine(created.Value!.AssetsPath, "keep.png");
            await File.WriteAllTextAsync(assetPath, "keep");

            var deleteHandler = new DeleteProjectHandler(harness.ProjectRepository, new JsonUnitOfWork());
            var deleted = await deleteHandler.HandleAsync(new DeleteProjectCommand(created.Value.ProjectId));
            Assert.True(deleted.IsSuccess);
            Assert.Null(await harness.ProjectRepository.GetByIdAsync(created.Value.ProjectId));
            Assert.False(harness.FolderStore.TryGetFolder(created.Value.ProjectId, out _));
            Assert.False(File.Exists(Path.Combine(created.Value.ProjectFolder, "ProjectData", "project.json")));
            Assert.True(File.Exists(assetPath));
            Assert.True(Directory.Exists(Path.Combine(created.Value.ProjectFolder, "Archive")));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static CreateProjectFolderCommand DefaultCommand(string parent, string name) =>
        new(
            parent,
            name,
            1,
            "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
            "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}",
            ["分镜", "原画"]);

    private static Harness CreateHarness(string tempDir)
    {
        var folderStore = new JsonProjectFolderStore(Path.Combine(tempDir, "project-folders.json"));
        var projectRepository = new JsonProjectRepository(Path.Combine(tempDir, "store"), folderStore);
        var cutPlanRepository = new JsonCutPlanRepository(Path.Combine(tempDir, "cutplans"), folderStore);
        return new Harness(
            folderStore,
            projectRepository,
            cutPlanRepository,
            new CreateProjectFolderHandler(projectRepository, cutPlanRepository, folderStore, new JsonUnitOfWork()),
            new ImportProjectAssetsHandler(folderStore));
    }

    private static string CreateTempDir()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CutLabTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        return tempDir;
    }

    private sealed record Harness(
        JsonProjectFolderStore FolderStore,
        JsonProjectRepository ProjectRepository,
        JsonCutPlanRepository CutPlanRepository,
        CreateProjectFolderHandler CreateHandler,
        ImportProjectAssetsHandler ImportHandler);
}
