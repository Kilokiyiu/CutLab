namespace CutLab.Application.Operations.IncompleteBatch;

using CutLab.Application.Common;
using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Common;
using CutLab.Domain.Cuts;
using CutLab.Domain.Operations;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;

public sealed record InspectIncompleteBatchesQuery(ProjectId ProjectId);

public sealed class InspectIncompleteBatchesHandler
{
    private readonly IOperationBatchRepository _batchRepository;
    private readonly IFileSystemGateway _fileSystemGateway;

    public InspectIncompleteBatchesHandler(
        IOperationBatchRepository batchRepository,
        IFileSystemGateway fileSystemGateway)
    {
        _batchRepository = batchRepository;
        _fileSystemGateway = fileSystemGateway;
    }

    public async Task<Result<IReadOnlyList<IncompleteBatchReport>>> HandleAsync(
        InspectIncompleteBatchesQuery query,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var pending = await _batchRepository.ListPendingAsync(query.ProjectId, cancellationToken);
            var reports = pending
                .Select(batch => new IncompleteBatchReport(
                    batch.Id,
                    batch.OperationType,
                    _fileSystemGateway.InspectIncompleteBatch(batch)))
                .ToList();
            return Result.Success<IReadOnlyList<IncompleteBatchReport>>(reports);
        }
        catch (InvalidDataException ex)
        {
            return Result.Failure<IReadOnlyList<IncompleteBatchReport>>(ex.Message);
        }
    }
}

public sealed record RecoverIncompleteBatchCommand(
    ProjectId ProjectId,
    Guid BatchId,
    IncompleteBatchChoice Choice);

public sealed record RecoverIncompleteBatchResult(
    Guid BatchId,
    int RecoveredCount,
    int LeftCount,
    IReadOnlyList<FileOperationRevertResult> Items);

public sealed class RecoverIncompleteBatchHandler
{
    private readonly IOperationBatchRepository _batchRepository;
    private readonly IFileSystemGateway _fileSystemGateway;
    private readonly ICutPlanRepository _cutPlanRepository;
    private readonly IAnimationProjectRepository _projectRepository;
    private readonly IUnitOfWork _unitOfWork;

    public RecoverIncompleteBatchHandler(
        IOperationBatchRepository batchRepository,
        IFileSystemGateway fileSystemGateway,
        ICutPlanRepository cutPlanRepository,
        IAnimationProjectRepository projectRepository,
        IUnitOfWork unitOfWork)
    {
        _batchRepository = batchRepository;
        _fileSystemGateway = fileSystemGateway;
        _cutPlanRepository = cutPlanRepository;
        _projectRepository = projectRepository;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result<RecoverIncompleteBatchResult>> HandleAsync(
        RecoverIncompleteBatchCommand command,
        CancellationToken cancellationToken = default)
    {
        var batch = await _batchRepository.GetByIdAsync(command.ProjectId, command.BatchId, cancellationToken);
        if (batch is null)
        {
            return Result.Failure<RecoverIncompleteBatchResult>("找不到未完成批次。");
        }

        if (batch.Status != BatchStatus.Pending)
        {
            return Result.Success(new RecoverIncompleteBatchResult(batch.Id, 0, 0, []));
        }

        IReadOnlyList<FileOperationRevertResult> items = [];
        if (command.Choice == IncompleteBatchChoice.RollbackSafeItems)
        {
            items = await _fileSystemGateway.RevertSafeIncompleteEntriesAsync(batch, cancellationToken);
            await TryRemoveEmptyCopyDirectoriesAsync(batch, cancellationToken);
        }
        else
        {
            items = _fileSystemGateway.InspectIncompleteBatch(batch)
                .Select(item => new FileOperationRevertResult(
                    item.EntryId,
                    item.Kind,
                    item.SourcePath,
                    item.TargetPath,
                    item.DiskState,
                    item.Message))
                .ToList();
            await TryRecordKeptArchivesAsync(command.ProjectId, batch, cancellationToken);
        }

        var closeResult = batch.CloseIncomplete();
        if (closeResult.IsFailure)
        {
            return Result.Failure<RecoverIncompleteBatchResult>(closeResult.Error ?? "未完成批次未能结束。");
        }

        await _batchRepository.SaveAsync(batch, cancellationToken);
        await _unitOfWork.CommitAsync(cancellationToken);

        var recoveredCount = command.Choice == IncompleteBatchChoice.RollbackSafeItems
            ? items.Count(item => item.Outcome == RevertOutcome.Recovered)
            : 0;
        return Result.Success(new RecoverIncompleteBatchResult(
            batch.Id,
            recoveredCount,
            items.Count - recoveredCount,
            items));
    }

    private async Task TryRemoveEmptyCopyDirectoriesAsync(
        OperationBatch batch,
        CancellationToken cancellationToken)
    {
        if (batch.OperationType != BatchOperationType.Copy)
        {
            return;
        }

        var project = await _projectRepository.GetByIdAsync(batch.ProjectId, cancellationToken);
        if (project is null)
        {
            return;
        }

        _fileSystemGateway.RemoveEmptyCopyAncestors(batch, project.RootPath.Value);
    }

    private async Task TryRecordKeptArchivesAsync(
        ProjectId projectId,
        OperationBatch batch,
        CancellationToken cancellationToken)
    {
        if (batch.OperationType != BatchOperationType.Copy)
        {
            return;
        }

        CutPlan? plan;
        try
        {
            plan = await _cutPlanRepository.GetByProjectAsync(projectId, cancellationToken);
        }
        catch (InvalidDataException)
        {
            return;
        }

        if (plan is null)
        {
            return;
        }

        var changed = false;
        foreach (var entry in batch.Entries.Where(item => item.Kind == OperationKind.Copy))
        {
            if (!File.Exists(entry.TargetPath.Value))
            {
                continue;
            }

            var mount = plan.Cards
                .SelectMany(card => card.Mounts)
                .FirstOrDefault(item =>
                    string.Equals(item.FilePath.Value, entry.SourcePath.Value, StringComparison.OrdinalIgnoreCase));
            if (mount is null)
            {
                continue;
            }

            if (plan.RecordMountArchive(mount.Id, entry.TargetPath).IsSuccess)
            {
                changed = true;
            }
        }

        if (changed)
        {
            await _cutPlanRepository.SaveAsync(plan, cancellationToken);
        }
    }
}
