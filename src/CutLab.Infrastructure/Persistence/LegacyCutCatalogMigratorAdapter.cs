namespace CutLab.Infrastructure.Persistence;

using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Common;
using CutLab.Domain.Projects;

internal sealed class LegacyCutCatalogMigratorAdapter : ILegacyCutCatalogMigrator
{
    private readonly LegacyCutCatalogMigrator _migrator;

    public LegacyCutCatalogMigratorAdapter(string legacyCatalogDirectory)
    {
        _migrator = new LegacyCutCatalogMigrator(legacyCatalogDirectory);
    }

    public bool LegacyCatalogExists(ProjectId projectId) =>
        File.Exists(_migrator.GetLegacyPath(projectId));

    public Result<LegacyCutCatalogMigration> Migrate(ProjectId projectId)
    {
        var result = _migrator.Migrate(projectId);
        if (result.IsFailure || result.Value is null)
        {
            return Result.Failure<LegacyCutCatalogMigration>(result.Error ?? "旧卡目录迁移失败。");
        }

        var value = result.Value;
        return Result.Success(new LegacyCutCatalogMigration(
            value.Plan,
            value.CardCount,
            value.MountCount,
            value.UnmountedFileCount,
            value.SkippedMissingCutRows,
            value.Warnings));
    }
}
