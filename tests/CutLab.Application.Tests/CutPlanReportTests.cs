using CutLab.Application.Projects.CreateProject;
using CutLab.Application.Reporting.CutPlanReport;
using CutLab.Application.Reporting.ExportCutList;
using CutLab.Application.Reporting.ExportMissingCuts;
using CutLab.Application.Reporting.ExportProgressReport;
using CutLab.Application.Reporting.GetMissingCutsFromSession;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;
using CutLab.Infrastructure.Export;
using CutLab.Infrastructure.Persistence;

namespace CutLab.Application.Tests;

public class CutPlanReportTests
{
    [Fact]
    public void Analyze_ShouldKeepSameCutNumbersSeparateAcrossScenes()
    {
        var plan = CutPlan.Create(ProjectId.New());
        plan.AddCard(new CutNumber(1, 1, 1));
        plan.AddCard(new CutNumber(1, 1, 3));
        plan.AddCard(new CutNumber(1, 1, 1, "a"));
        plan.AddCard(new CutNumber(1, 2, 1));
        plan.AddCard(new CutNumber(1, 2, 2));
        plan.AddCard(new CutNumber(1, 2, 3));
        plan.AddCard(new CutNumber(1, 2, 2, "a"));

        var report = CutPlanReportAnalyzer.Analyze(plan, preferredEpisode: 1);

        Assert.Contains(report.Issues, issue =>
            issue.IssueType == CutPlanCardStatus.MissingCard
            && issue.CutNumber == new CutNumber(1, 1, 2));
        Assert.DoesNotContain(report.Issues, issue =>
            issue.IssueType == CutPlanCardStatus.MissingCard
            && issue.CutNumber.Scene == 2
            && issue.CutNumber.Cut == 2);
        Assert.Contains(report.Issues, issue =>
            issue.IssueType == CutPlanCardStatus.Unmounted
            && issue.CutNumber == new CutNumber(1, 2, 2));
    }

    [Fact]
    public void Analyze_ShouldReportUnmountedCardSeparatelyFromMissingCard()
    {
        var plan = CutPlan.Create(ProjectId.New());
        plan.AddCard(new CutNumber(1, 1, 1));
        plan.AddCard(new CutNumber(1, 1, 3));

        var report = CutPlanReportAnalyzer.Analyze(plan, preferredEpisode: 1);

        Assert.Contains(report.Issues, issue =>
            issue.IssueType == CutPlanCardStatus.MissingCard
            && issue.CutNumber.Cut == 2);
        Assert.Contains(report.Issues, issue =>
            issue.IssueType == CutPlanCardStatus.Unmounted
            && issue.CutNumber.Cut == 1);
        Assert.Contains(report.CutListRows, row =>
            row.Cut == 1 && row.RecognitionStatus == CutPlanCardStatus.Unmounted);
        Assert.Contains(report.ProgressRows, row =>
            row.Cut == 1 && row.ProgressStatus == CutPlanCardStatus.Unmounted);
    }

    [Fact]
    public void Analyze_ShouldReportMissingFileAndClearItWhenTheFileReturns()
    {
        var tempDir = CreateTempDir();
        try
        {
            var filePath = Path.Combine(tempDir, "C002.png");
            File.WriteAllText(filePath, "c002");

            var plan = CutPlan.Create(ProjectId.New());
            plan.AddCard(new CutNumber(1, 1, 1));
            var card = plan.AddCard(new CutNumber(1, 1, 2)).Value!;
            plan.AddCard(new CutNumber(1, 1, 3));
            Assert.True(plan.Mount(card.Id, new FilePath(filePath), "原画", null, MountSource.Manual).IsSuccess);

            File.Delete(filePath);
            var missingReport = CutPlanReportAnalyzer.Analyze(plan, preferredEpisode: 1);
            Assert.Contains(missingReport.Issues, issue =>
                issue.IssueType == CutPlanCardStatus.MissingFile
                && issue.CutNumber.Cut == 2);
            Assert.Contains(missingReport.CutListRows, row =>
                row.Cut == 2 && row.RecognitionStatus == CutPlanCardStatus.MissingFile);
            Assert.Contains(missingReport.ProgressRows, row =>
                row.Cut == 2 && row.ProgressStatus == CutPlanCardStatus.MissingFile);

            File.WriteAllText(filePath, "c002");
            var restoredReport = CutPlanReportAnalyzer.Analyze(plan, preferredEpisode: 1);
            Assert.DoesNotContain(restoredReport.Issues, issue =>
                issue.IssueType == CutPlanCardStatus.MissingFile
                && issue.CutNumber.Cut == 2);
            Assert.Contains(restoredReport.ProgressRows, row =>
                row.Cut == 2 && row.HasKeyframe && row.ProgressStatus == "有原画");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Analyze_ShouldKeepListLedgerAndIssuesConsistentForEachCard()
    {
        var tempDir = CreateTempDir();
        try
        {
            var mountedPath = Path.Combine(tempDir, "C001.png");
            File.WriteAllText(mountedPath, "c001");

            var plan = CutPlan.Create(ProjectId.New());
            var mounted = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
            plan.AddCard(new CutNumber(1, 1, 3));
            Assert.True(plan.Mount(mounted.Id, new FilePath(mountedPath), "原画", null, MountSource.Manual).IsSuccess);

            var report = CutPlanReportAnalyzer.Analyze(plan, preferredEpisode: 1);
            var unmountedIssue = report.Issues.Single(issue =>
                issue.IssueType == CutPlanCardStatus.Unmounted && issue.CutNumber.Cut == 3);
            var listRow = report.CutListRows.Single(row => row.Cut == 3);
            var progressRow = report.ProgressRows.Single(row => row.Cut == 3);

            Assert.Equal(CutPlanCardStatus.Unmounted, listRow.RecognitionStatus);
            Assert.Equal(CutPlanCardStatus.Unmounted, progressRow.ProgressStatus);
            Assert.Equal(unmountedIssue.CutNumber.ToString(), listRow.CutId);
            Assert.Equal(unmountedIssue.CutNumber.ToString(), progressRow.CutId);
            Assert.DoesNotContain(report.Issues, issue => issue.CutNumber.Cut == 1);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Analyze_ShouldApplyVersionFilterToMounts()
    {
        var tempDir = CreateTempDir();
        try
        {
            var v1 = Path.Combine(tempDir, "C001_v1.png");
            var v2 = Path.Combine(tempDir, "C001_v2.png");
            File.WriteAllText(v1, "v1");
            File.WriteAllText(v2, "v2");

            var plan = CutPlan.Create(ProjectId.New());
            var card = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
            Assert.True(plan.Mount(card.Id, new FilePath(v1), "原画", new VersionTag("v1"), MountSource.Manual).IsSuccess);
            Assert.True(plan.Mount(card.Id, new FilePath(v2), "原画", new VersionTag("v2"), MountSource.Manual).IsSuccess);

            var report = CutPlanReportAnalyzer.Analyze(plan, preferredEpisode: 1, versionTagFilter: "v2");

            Assert.Single(report.CutListRows);
            Assert.Equal("v2", report.CutListRows[0].VersionTag);
            Assert.Equal(1, report.ProgressRows[0].FileCount);
            Assert.DoesNotContain(report.Issues, issue => issue.IssueType == CutPlanCardStatus.Unmounted);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Handlers_ShouldExportCutPlanReportsWithoutAScanSession()
    {
        var tempDir = CreateTempDir();
        try
        {
            var projectRepository = new JsonProjectRepository(Path.Combine(tempDir, "store"));
            var cutPlanRepository = new JsonCutPlanRepository(Path.Combine(tempDir, "cutplans"));
            var projectId = (await new CreateProjectHandler(projectRepository, new JsonUnitOfWork()).HandleAsync(
                new CreateProjectCommand(
                    "Cut Plan Report",
                    1,
                    "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}",
                    "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}",
                    ["原画"],
                    tempDir))).Value!;

            var filePath = Path.Combine(tempDir, "C001.png");
            File.WriteAllText(filePath, "c001");
            var plan = CutPlan.Create(projectId);
            var first = plan.AddCard(new CutNumber(1, 1, 1)).Value!;
            plan.AddCard(new CutNumber(1, 1, 3));
            Assert.True(plan.Mount(first.Id, new FilePath(filePath), "原画", null, MountSource.Manual).IsSuccess);
            await cutPlanRepository.SaveAsync(plan);

            var missingHandler = new GetMissingCutsFromCutPlanHandler(projectRepository, cutPlanRepository);
            var missing = await missingHandler.HandleAsync(new GetMissingCutsFromCutPlanQuery(projectId));
            Assert.True(missing.IsSuccess);
            Assert.Contains(missing.Value!.Issues, issue =>
                issue.IssueType == CutPlanCardStatus.MissingCard
                && issue.CutNumber.ToString() == "EP01_S01_C002");

            var missingExportPath = Path.Combine(tempDir, "missing.csv");
            var missingExport = await new ExportMissingCutsHandler(
                cutPlanRepository,
                missingHandler,
                new GetMissingCutsFromSessionHandler(
                    projectRepository,
                    new InMemoryScanSessionRepository(),
                    new InMemoryCutRegistryRepository(),
                    new JsonUnitOfWork())).HandleAsync(new ExportMissingCutsCommand(
                    projectId,
                    SessionId: null,
                    missingExportPath));
            Assert.True(missingExport.IsSuccess);
            var missingCsv = await File.ReadAllTextAsync(missingExportPath);
            Assert.Contains("EP01_S01_C002", missingCsv);
            Assert.Contains("没有这张卡", missingCsv);
            Assert.Contains("有卡但没挂素材", missingCsv);

            var cutListPath = Path.Combine(tempDir, "list.xlsx");
            var cutList = await new ExportCutListHandler(
                cutPlanRepository,
                projectRepository,
                new InMemoryScanSessionRepository(),
                new MiniExcelCutListExportService()).HandleAsync(new ExportCutListCommand(
                projectId,
                SessionId: null,
                cutListPath));
            Assert.True(cutList.IsSuccess);
            Assert.True(cutList.Value!.RowCount >= 2);

            var progressPath = Path.Combine(tempDir, "progress.xlsx");
            var progress = await new ExportProgressReportHandler(
                cutPlanRepository,
                projectRepository,
                new InMemoryScanSessionRepository(),
                new MiniExcelProgressReportExportService()).HandleAsync(new ExportProgressReportCommand(
                projectId,
                SessionId: null,
                progressPath));
            Assert.True(progress.IsSuccess);
            Assert.Equal(2, progress.Value!.RowCount);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static string CreateTempDir()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CutLabTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        return tempDir;
    }
}
