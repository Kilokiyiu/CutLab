namespace CutLab.Application.Reporting.ExportProgressReport;

using CutLab.Application.Common;
using CutLab.Application.Common.Interfaces;
using CutLab.Application.Reporting.CutPlanReport;
using CutLab.Domain.Common;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.Scanning;

public sealed record ExportProgressReportCommand(
    ProjectId ProjectId,
    Guid? SessionId,
    string OutputPath,
    string? VersionTagFilter = null);

public sealed record ExportProgressReportResult(string OutputPath, int RowCount);

public sealed class ExportProgressReportHandler
{
    private readonly ICutPlanRepository _cutPlanRepository;
    private readonly IAnimationProjectRepository _projectRepository;
    private readonly IScanSessionRepository _sessionRepository;
    private readonly IProgressReportExportService _exportService;

    public ExportProgressReportHandler(
        ICutPlanRepository cutPlanRepository,
        IAnimationProjectRepository projectRepository,
        IScanSessionRepository sessionRepository,
        IProgressReportExportService exportService)
    {
        _cutPlanRepository = cutPlanRepository;
        _projectRepository = projectRepository;
        _sessionRepository = sessionRepository;
        _exportService = exportService;
    }

    public async Task<Result<ExportProgressReportResult>> HandleAsync(
        ExportProgressReportCommand command,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(command.OutputPath))
        {
            return Result.Failure<ExportProgressReportResult>("导出路径不能为空。");
        }

        CutPlan? plan;
        try
        {
            plan = await _cutPlanRepository.GetByProjectAsync(command.ProjectId, cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            return Result.Failure<ExportProgressReportResult>(ex.Message);
        }

        if (plan is not null)
        {
            if (plan.Cards.Count == 0)
            {
                return Result.Failure<ExportProgressReportResult>("镜头卡清单为空，没有可导出的进度数据。");
            }

            var project = await _projectRepository.GetByIdAsync(command.ProjectId, cancellationToken);
            if (project is null)
            {
                return Result.Failure<ExportProgressReportResult>("项目不存在。");
            }

            try
            {
                var report = CutPlanReportAnalyzer.Analyze(
                    plan,
                    project.Episode.Value,
                    versionTagFilter: command.VersionTagFilter);
                var rows = report.ProgressRows.Select(MapRow).ToList();
                await _exportService.ExportAsync(command.OutputPath, rows, cancellationToken);
                return Result.Success(new ExportProgressReportResult(command.OutputPath, rows.Count));
            }
            catch (InvalidOperationException ex)
            {
                return Result.Failure<ExportProgressReportResult>(ex.Message);
            }
        }

        if (command.SessionId is null)
        {
            return Result.Failure<ExportProgressReportResult>("扫描会话不存在。");
        }

        var session = await _sessionRepository.GetByIdAsync(command.SessionId.Value, cancellationToken);
        if (session is null)
        {
            return Result.Failure<ExportProgressReportResult>("扫描会话不存在。");
        }

        if (session.ProjectId != command.ProjectId)
        {
            return Result.Failure<ExportProgressReportResult>("扫描会话与项目不匹配。");
        }

        var filteredSession = ScanAssetFilter.CreateFilteredView(session, command.VersionTagFilter);
        var rowsFromSession = CutProgressAnalyzer.Analyze(filteredSession)
            .Select(MapRow)
            .ToList();

        if (rowsFromSession.Count == 0)
        {
            return Result.Failure<ExportProgressReportResult>("没有可导出的进度数据。");
        }

        await _exportService.ExportAsync(command.OutputPath, rowsFromSession, cancellationToken);
        return Result.Success(new ExportProgressReportResult(command.OutputPath, rowsFromSession.Count));
    }

    private static ProgressReportRow MapRow(CutProgressRow row) =>
        new(
            row.CutId,
            row.Episode,
            row.Scene,
            row.Cut,
            row.InsertSuffix ?? string.Empty,
            ToMark(row.HasStoryboard),
            ToMark(row.HasKeyframe),
            ToMark(row.HasInbetween),
            ToMark(row.HasBackground),
            ToMark(row.HasRender),
            row.FileCount,
            row.ProgressStatus);

    private static string ToMark(bool value) => value ? "✓" : "—";
}
