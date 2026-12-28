namespace CutLab.Application.Common.Interfaces;

using CutLab.Domain.Common;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;

public sealed record LegacyCutCatalogMigration(
    CutPlan Plan,
    int CardCount,
    int MountCount,
    int UnmountedFileCount,
    int SkippedMissingCutRows,
    IReadOnlyList<string> Warnings);

public interface ILegacyCutCatalogMigrator
{
    bool LegacyCatalogExists(ProjectId projectId);

    Result<LegacyCutCatalogMigration> Migrate(ProjectId projectId);
}
