using CutLab.Domain.Operations;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;
using CutLab.Infrastructure.FileSystem;
using CutLab.Infrastructure.Naming;
using CutLab.Infrastructure.Recognition;

namespace CutLab.Application.Tests;

public class SafetyAndClipRecognitionTests
{
    [Fact]
    public void NamingConvention_ShouldRejectUnsupportedCutTokenWidth()
    {
        var result = NamingConvention.Create(
            "EP{EP:02}_S{SC:02}_C{CUT:02}_{TYPE}",
            "_",
            new Dictionary<AssetType, string> { [AssetType.Keyframe] = "原画" });

        Assert.True(result.IsFailure);
    }

    [Fact]
    public void ArchiveTemplate_ShouldRejectPathTraversal()
    {
        var result = ArchiveTemplate.Create("../escape/{CUT}", ["原画"]);
        Assert.True(result.IsFailure);
    }

    [Fact]
    public void TemplateNamingService_ShouldHonorSeparator()
    {
        var service = new TemplateNamingService();
        var convention = NamingConvention.Create(
            "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
            "-",
            new Dictionary<AssetType, string> { [AssetType.Keyframe] = "原画" }).Value!;

        var result = service.GenerateFileName(
            convention,
            new CutNumber(1, 2, 3),
            AssetType.Keyframe,
            ".png");

        Assert.True(result.IsSuccess);
        Assert.Equal("EP01-S02-C003-原画.png", result.Value!.Value);
    }

    [Fact]
    public void Recognition_ShouldUseFallbackEpisodeForSimpleNames()
    {
        var service = new RegexRecognitionService();
        var convention = NamingConvention.Create(
            "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
            "_",
            new Dictionary<AssetType, string> { [AssetType.Keyframe] = "原画" }).Value!;

        var result = service.TryParse("C003_原画.png", [], convention, fallbackEpisode: 7, fallbackScene: 2);

        Assert.Equal(RecognitionStatus.Recognized, result.Status);
        Assert.Equal(7, result.CutNumber!.Value.Episode);
        Assert.Equal(2, result.CutNumber.Value.Scene);
        Assert.Equal(3, result.CutNumber.Value.Cut);
    }

    [Fact]
    public async Task LocalFileSystemGateway_ShouldEnumerateClipFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CutLabTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var clipPath = Path.Combine(tempDir, "C001_原画.clip");
            await File.WriteAllTextAsync(clipPath, "CSFCHUNK-placeholder");
            var gateway = new LocalFileSystemGateway();
            var files = new List<string>();
            await foreach (var file in gateway.EnumerateFilesAsync(new WorkspacePath(tempDir), false))
            {
                files.Add(file.Value);
            }

            Assert.Contains(clipPath, files);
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
    public void OperationBatch_Complete_ShouldFailWhenEntriesNotSuccessful()
    {
        var batch = OperationBatch.Create(new ProjectId(Guid.NewGuid()), BatchOperationType.Rename);
        var entry = batch.AddEntry(
            OperationKind.Rename,
            new FilePath("a.png"),
            new FilePath("b.png"));
        entry.MarkFailed();

        var result = batch.Complete();
        Assert.True(result.IsFailure);
        Assert.Equal(BatchStatus.Pending, batch.Status);
    }
}
