namespace CutLab.Application.Reporting.ExportMissingCuts;

using CutLab.Application.Reporting.CutPlanReport;
using CutLab.Application.Reporting.GetMissingCutsFromSession;
using CutLab.Domain.Common;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;

public sealed record ExportMissingCutsCommand(
    ProjectId ProjectId,
    Guid? SessionId,
    string OutputPath,
    int? ScopeFromCut = null,
    int? ScopeToCut = null,
    string? VersionTagFilter = null);

public sealed record ExportMissingCutsResult(string OutputPath, int RowCount);

public sealed class ExportMissingCutsHandler
{
    private readonly ICutPlanRepository _cutPlanRepository;
    private readonly GetMissingCutsFromCutPlanHandler _getMissingCutsFromCutPlanHandler;
    private readonly GetMissingCutsFromSessionHandler _getMissingCutsHandler;

    public ExportMissingCutsHandler(
        ICutPlanRepository cutPlanRepository,
        GetMissingCutsFromCutPlanHandler getMissingCutsFromCutPlanHandler,
        GetMissingCutsFromSessionHandler getMissingCutsHandler)
    {
        _cutPlanRepository = cutPlanRepository;
        _getMissingCutsFromCutPlanHandler = getMissingCutsFromCutPlanHandler;
        _getMissingCutsHandler = getMissingCutsHandler;
    }

    public async Task<Result<ExportMissingCutsResult>> HandleAsync(
        ExportMissingCutsCommand command,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(command.OutputPath))
        {
            return Result.Failure<ExportMissingCutsResult>("导出路径不能为空。");
        }

        CutPlan? plan;
        try
        {
            plan = await _cutPlanRepository.GetByProjectAsync(command.ProjectId, cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            return Result.Failure<ExportMissingCutsResult>(ex.Message);
        }

        if (plan is not null)
        {
            var cutPlanResult = await _getMissingCutsFromCutPlanHandler.HandleAsync(
                new GetMissingCutsFromCutPlanQuery(
                    command.ProjectId,
                    command.ScopeFromCut,
                    command.ScopeToCut,
                    command.VersionTagFilter),
                cancellationToken);

            if (cutPlanResult.IsFailure || cutPlanResult.Value is null)
            {
                return Result.Failure<ExportMissingCutsResult>(cutPlanResult.Error ?? "缺卡检测失败。");
            }

            var format = MissingCutsReportWriter.ResolveFormat(command.OutputPath);
            await MissingCutsReportWriter.WriteAsync(
                command.OutputPath,
                cutPlanResult.Value,
                format,
                cancellationToken);

            return Result.Success(new ExportMissingCutsResult(
                command.OutputPath,
                cutPlanResult.Value.Issues.Count));
        }

        if (command.SessionId is null)
        {
            return Result.Failure<ExportMissingCutsResult>("扫描会话不存在。");
        }

        var reportResult = await _getMissingCutsHandler.HandleAsync(
            new GetMissingCutsFromSessionQuery(
                command.ProjectId,
                command.SessionId.Value,
                command.ScopeFromCut,
                command.ScopeToCut),
            cancellationToken);

        if (reportResult.IsFailure || reportResult.Value is null)
        {
            return Result.Failure<ExportMissingCutsResult>(reportResult.Error ?? "缺卡检测失败。");
        }

        var sessionFormat = MissingCutsReportWriter.ResolveFormat(command.OutputPath);
        await MissingCutsReportWriter.WriteAsync(command.OutputPath, reportResult.Value, sessionFormat, cancellationToken);

        var rowCount = reportResult.Value.MissingCuts.Count + reportResult.Value.MissingInsertSuffixes.Count;
        return Result.Success(new ExportMissingCutsResult(command.OutputPath, rowCount));
    }
}
