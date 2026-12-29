namespace CutLab.Application.CutPlans;

using CutLab.Application.Common;
using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Common;
using CutLab.Domain.Cuts;
using CutLab.Domain.Operations;
using CutLab.Domain.Projects;
using CutLab.Domain.Scanning;
using CutLab.Domain.ValueObjects;

public sealed record LoadCutPlanQuery(ProjectId ProjectId);

public sealed class LoadCutPlanHandler
{
    private readonly ICutPlanRepository _cutPlanRepository;
    private readonly ILegacyCutCatalogMigrator _migrator;

    public LoadCutPlanHandler(ICutPlanRepository cutPlanRepository, ILegacyCutCatalogMigrator migrator)
    {
        _cutPlanRepository = cutPlanRepository;
        _migrator = migrator;
    }

    public async Task<Result<CutPlan?>> HandleAsync(LoadCutPlanQuery query, CancellationToken cancellationToken = default)
    {
        try
        {
            var plan = await _cutPlanRepository.GetByProjectAsync(query.ProjectId, cancellationToken);
            return Result.Success(plan);
        }
        catch (InvalidDataException ex)
        {
            return Result.Failure<CutPlan?>(ex.Message);
        }
    }

    public bool LegacyCatalogExists(ProjectId projectId) => _migrator.LegacyCatalogExists(projectId);
}

public sealed record MigrateCutPlanCommand(ProjectId ProjectId);

public sealed class MigrateCutPlanHandler
{
    private readonly ICutPlanRepository _cutPlanRepository;
    private readonly ILegacyCutCatalogMigrator _migrator;

    public MigrateCutPlanHandler(ICutPlanRepository cutPlanRepository, ILegacyCutCatalogMigrator migrator)
    {
        _cutPlanRepository = cutPlanRepository;
        _migrator = migrator;
    }

    public async Task<Result<LegacyCutCatalogMigration>> HandleAsync(
        MigrateCutPlanCommand command,
        CancellationToken cancellationToken = default)
    {
        var existing = await _cutPlanRepository.GetByProjectAsync(command.ProjectId, cancellationToken);
        if (existing is not null)
        {
            return Result.Success(new LegacyCutCatalogMigration(existing, existing.Cards.Count, existing.Cards.Sum(card => card.Mounts.Count), existing.UnmountedFiles.Count, 0, []));
        }

        var migrated = _migrator.Migrate(command.ProjectId);
        if (migrated.IsFailure || migrated.Value is null)
        {
            return migrated;
        }

        await _cutPlanRepository.SaveAsync(migrated.Value.Plan, cancellationToken);
        return migrated;
    }
}

public sealed class SaveCutPlanHandler
{
    private readonly ICutPlanRepository _cutPlanRepository;

    public SaveCutPlanHandler(ICutPlanRepository cutPlanRepository)
    {
        _cutPlanRepository = cutPlanRepository;
    }

    public Task HandleAsync(CutPlan plan, CancellationToken cancellationToken = default) =>
        _cutPlanRepository.SaveAsync(plan, cancellationToken);
}

public sealed record ApplyScanToCutPlanCommand(ProjectId ProjectId, Guid SessionId);

public sealed class ApplyScanToCutPlanHandler
{
    private readonly ICutPlanRepository _cutPlanRepository;
    private readonly IScanSessionRepository _sessionRepository;

    public ApplyScanToCutPlanHandler(ICutPlanRepository cutPlanRepository, IScanSessionRepository sessionRepository)
    {
        _cutPlanRepository = cutPlanRepository;
        _sessionRepository = sessionRepository;
    }

    public async Task<Result<CutPlan>> HandleAsync(
        ApplyScanToCutPlanCommand command,
        CancellationToken cancellationToken = default)
    {
        var session = await _sessionRepository.GetByIdAsync(command.SessionId, cancellationToken);
        if (session is null)
        {
            return Result.Failure<CutPlan>("扫描会话不存在。");
        }

        CutPlan plan;
        try
        {
            var existing = await _cutPlanRepository.GetByProjectAsync(command.ProjectId, cancellationToken);
            if (existing is null)
            {
                plan = CutPlan.Create(command.ProjectId);
                plan.ReleaseAllMountsForManualWorkflow();
            }
            else
            {
                plan = existing;
            }
        }
        catch (InvalidDataException ex)
        {
            return Result.Failure<CutPlan>(ex.Message);
        }

        plan.ApplyScan(
            session.SourcePath.Value,
            session.Assets.Select(asset => new CutPlanScanItem(
                asset.OriginalPath,
                asset.ParsedCut,
                AssetTypeDisplay.ToLabel(asset.AssetType),
                asset.VersionTag)));
        await _cutPlanRepository.SaveAsync(plan, cancellationToken);
        return Result.Success(plan);
    }
}

public sealed record FollowMovedFilesCommand(ProjectId ProjectId, IReadOnlyList<(string From, string To)> Moves);

public sealed class FollowMovedFilesHandler
{
    private readonly ICutPlanRepository _cutPlanRepository;
    private readonly IOperationBatchRepository _batchRepository;

    public FollowMovedFilesHandler(ICutPlanRepository cutPlanRepository, IOperationBatchRepository batchRepository)
    {
        _cutPlanRepository = cutPlanRepository;
        _batchRepository = batchRepository;
    }

    public async Task<Result<CutPlan?>> HandleAsync(
        FollowMovedFilesCommand command,
        CancellationToken cancellationToken = default)
    {
        CutPlan? plan;
        try
        {
            plan = await _cutPlanRepository.GetByProjectAsync(command.ProjectId, cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            return Result.Failure<CutPlan?>(ex.Message);
        }

        if (plan is null || command.Moves.Count == 0)
        {
            return Result.Success<CutPlan?>(plan);
        }

        plan.FollowMovedFiles(command.Moves);
        await _cutPlanRepository.SaveAsync(plan, cancellationToken);
        return Result.Success<CutPlan?>(plan);
    }

    public async Task<IReadOnlyList<(string From, string To)>> ReadLatestMovesAsync(
        ProjectId projectId,
        bool reverse,
        CancellationToken cancellationToken = default)
    {
        var batches = await _batchRepository.ListRecentAsync(projectId, 1, cancellationToken);
        var batch = batches.FirstOrDefault();
        if (batch is null)
        {
            return [];
        }

        return batch.Entries
            .Where(entry => entry.Success && entry.Kind is OperationKind.Rename or OperationKind.Move)
            .Select(entry => reverse
                ? (entry.TargetPath.Value, entry.SourcePath.Value)
                : (entry.SourcePath.Value, entry.TargetPath.Value))
            .ToList();
    }
}
