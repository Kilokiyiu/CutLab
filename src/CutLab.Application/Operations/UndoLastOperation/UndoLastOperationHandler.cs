namespace CutLab.Application.Operations.UndoLastOperation;

using CutLab.Application.Common;
using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Common;
using CutLab.Domain.Operations;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;

public sealed record UndoLastOperationCommand(ProjectId ProjectId);

public sealed record UndoLastOperationResult(
    Guid BatchId,
    int RecoveredCount,
    int ChangedCount,
    int MissingCount,
    int FailedCount,
    int UnverifiableCount,
    IReadOnlyList<FileOperationRevertResult> Items);

public sealed class UndoLastOperationHandler
{
    private readonly IOperationBatchRepository _batchRepository;
    private readonly IFileSystemGateway _fileSystemGateway;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAnimationProjectRepository _projectRepository;

    public UndoLastOperationHandler(
        IOperationBatchRepository batchRepository,
        IFileSystemGateway fileSystemGateway,
        IUnitOfWork unitOfWork,
        IAnimationProjectRepository projectRepository)
    {
        _batchRepository = batchRepository;
        _fileSystemGateway = fileSystemGateway;
        _unitOfWork = unitOfWork;
        _projectRepository = projectRepository;
    }

    public async Task<Result<UndoLastOperationResult>> HandleAsync(
        UndoLastOperationCommand command,
        CancellationToken cancellationToken = default)
    {
        var batch = await _batchRepository.GetLastAppliedAsync(command.ProjectId, cancellationToken);
        if (batch is null || !batch.CanUndo())
        {
            return Result.Failure<UndoLastOperationResult>("没有可撤销的操作。");
        }

        var items = await _fileSystemGateway.RevertOperationsAsync(batch, cancellationToken);
        await TryRemoveEmptyCopyDirectoriesAsync(batch, cancellationToken);

        // 已改动、失败或无法核对的项还留在磁盘上，批次继续保持可撤销。找不到的项视为已经处理完。
        var hasUnsettledItems = items.Any(item =>
            item.Outcome is RevertOutcome.ChangedNotReverted
                or RevertOutcome.Failed
                or RevertOutcome.Unverifiable);
        if (!hasUnsettledItems)
        {
            var undoResult = batch.Undo();
            if (undoResult.IsFailure)
            {
                return Result.Failure<UndoLastOperationResult>(undoResult.Error ?? "撤销失败。");
            }

            await _batchRepository.SaveAsync(batch, cancellationToken);
            await _unitOfWork.CommitAsync(cancellationToken);
        }

        return Result.Success(new UndoLastOperationResult(
            batch.Id,
            items.Count(item => item.Outcome == RevertOutcome.Recovered),
            items.Count(item => item.Outcome == RevertOutcome.ChangedNotReverted),
            items.Count(item => item.Outcome == RevertOutcome.NotFound),
            items.Count(item => item.Outcome == RevertOutcome.Failed),
            items.Count(item => item.Outcome == RevertOutcome.Unverifiable),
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
}
