namespace CutLab.Application.Common;

using CutLab.Domain.ValueObjects;

public enum RevertOutcome
{
    Recovered,
    ChangedNotReverted,
    NotFound,
    Failed,
    Unverifiable
}

public sealed record FileOperationRevertResult(
    Guid EntryId,
    OperationKind Kind,
    string SourcePath,
    string TargetPath,
    RevertOutcome Outcome,
    string Message);

public enum IncompleteBatchChoice
{
    RollbackSafeItems,
    KeepAndClose
}

public sealed record IncompleteBatchItemReport(
    Guid EntryId,
    OperationKind Kind,
    string SourcePath,
    string TargetPath,
    RevertOutcome DiskState,
    bool CanSafelyRollback,
    string Message);

public sealed record IncompleteBatchReport(
    Guid BatchId,
    BatchOperationType OperationType,
    IReadOnlyList<IncompleteBatchItemReport> Items);
