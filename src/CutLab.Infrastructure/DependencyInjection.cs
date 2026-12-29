namespace CutLab.Infrastructure;

using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Cuts;
using CutLab.Domain.Operations;
using CutLab.Domain.Projects;
using CutLab.Domain.Scanning;
using CutLab.Domain.Services;
using CutLab.Infrastructure.Archive;
using CutLab.Infrastructure.Clip;
using CutLab.Infrastructure.Export;
using CutLab.Infrastructure.FileSystem;
using CutLab.Infrastructure.Naming;
using CutLab.Infrastructure.Persistence;
using CutLab.Infrastructure.Recognition;
using CutLab.Infrastructure.Video;
using Microsoft.Extensions.DependencyInjection;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        string? dataDirectory = null)
    {
        var storeDirectory = dataDirectory
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CutLab",
                "projects");

        var dataRoot = Path.GetDirectoryName(Path.GetFullPath(storeDirectory)) ?? storeDirectory;
        var folderIndexPath = Path.Combine(dataRoot, "project-folders.json");
        services.AddSingleton<IProjectFolderStore>(_ => new JsonProjectFolderStore(folderIndexPath));
        services.AddSingleton<IAnimationProjectRepository>(sp =>
            new JsonProjectRepository(storeDirectory, sp.GetRequiredService<IProjectFolderStore>()));
        var cutPlanStoreDirectory = Path.Combine(dataRoot, "cutplans");
        services.AddSingleton<ICutPlanRepository>(sp =>
            new JsonCutPlanRepository(cutPlanStoreDirectory, sp.GetRequiredService<IProjectFolderStore>()));
        var legacyCatalogDirectory = Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(storeDirectory)) ?? storeDirectory,
            "catalogs");
        services.AddSingleton<ILegacyCutCatalogMigrator>(_ => new LegacyCutCatalogMigratorAdapter(legacyCatalogDirectory));
        services.AddSingleton<ICutRegistryRepository, InMemoryCutRegistryRepository>();
        services.AddSingleton<IScanSessionRepository, InMemoryScanSessionRepository>();
        var operationStoreDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CutLab",
            "operations");
        services.AddSingleton<IOperationBatchRepository>(_ => new JsonOperationBatchRepository(operationStoreDirectory));
        services.AddSingleton<IUnitOfWork, JsonUnitOfWork>();
        services.AddSingleton<IFileSystemGateway, LocalFileSystemGateway>();
        services.AddSingleton<IClipPreviewService>(_ => new ClipStudioClipReader());
        services.AddSingleton<INamingService, TemplateNamingService>();
        services.AddSingleton<IRecognitionService, RegexRecognitionService>();
        services.AddSingleton<IFrameSequenceAnalyzer, FrameSequenceAnalyzer>();
        services.AddSingleton<IFrameSequenceFileParser, FrameSequenceFileParser>();
        services.AddSingleton<IArchivePathResolver, TemplateArchivePathResolver>();
        services.AddSingleton<ICutListExportService, MiniExcelCutListExportService>();
        services.AddSingleton<IProgressReportExportService, MiniExcelProgressReportExportService>();
        services.AddSingleton<IPreviewVideoGenerator, FfmpegPreviewVideoGenerator>();
        return services;
    }
}
