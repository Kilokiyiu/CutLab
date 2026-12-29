namespace CutLab.Application.Projects.ProjectFolder;

using CutLab.Application.Common;
using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Common;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;

public sealed record CreateProjectFolderCommand(
    string ParentFolderPath,
    string Name,
    int Episode,
    string NamingTemplate,
    string ArchivePathPattern,
    IReadOnlyList<string> ArchiveFolders,
    string RecognitionPatternsText = "",
    string TypeSuffixesText = "",
    string NamingSeparator = "_",
    bool FrameSequenceEnabled = false,
    string FrameSequencePattern = "C{CUT:03}_{FRAME:03}",
    int FrameSequenceMinFrame = 1,
    int FrameSequenceMaxFrame = 99);

public sealed record CreateProjectFolderResult(
    ProjectId ProjectId,
    string ProjectFolder,
    string AssetsPath,
    string ArchivePath);

public sealed class CreateProjectFolderHandler
{
    private readonly IAnimationProjectRepository _projectRepository;
    private readonly ICutPlanRepository _cutPlanRepository;
    private readonly IProjectFolderStore _folderStore;
    private readonly IUnitOfWork _unitOfWork;

    public CreateProjectFolderHandler(
        IAnimationProjectRepository projectRepository,
        ICutPlanRepository cutPlanRepository,
        IProjectFolderStore folderStore,
        IUnitOfWork unitOfWork)
    {
        _projectRepository = projectRepository;
        _cutPlanRepository = cutPlanRepository;
        _folderStore = folderStore;
        _unitOfWork = unitOfWork;
    }

    public async Task<Result<CreateProjectFolderResult>> HandleAsync(
        CreateProjectFolderCommand command,
        CancellationToken cancellationToken = default)
    {
        if (!ProjectFolderLayout.TryGetFolderName(command.Name, out var folderName, out var nameError))
        {
            return Result.Failure<CreateProjectFolderResult>(nameError);
        }

        if (string.IsNullOrWhiteSpace(command.ParentFolderPath) || !Directory.Exists(command.ParentFolderPath))
        {
            return Result.Failure<CreateProjectFolderResult>("请选择有效的项目存放位置。");
        }

        var naming = NamingConvention.Create(
            command.NamingTemplate,
            string.IsNullOrWhiteSpace(command.NamingSeparator) ? "_" : command.NamingSeparator,
            TypeSuffixesParser.Parse(command.TypeSuffixesText));
        if (naming.IsFailure || naming.Value is null)
        {
            return Result.Failure<CreateProjectFolderResult>(naming.Error ?? "命名规则无效。");
        }

        var archive = ArchiveTemplate.Create(command.ArchivePathPattern, command.ArchiveFolders);
        if (archive.IsFailure || archive.Value is null)
        {
            return Result.Failure<CreateProjectFolderResult>(archive.Error ?? "归档模板无效。");
        }

        var frameSettings = FrameSequenceSettings.Create(
            command.FrameSequenceEnabled,
            command.FrameSequencePattern,
            command.FrameSequenceMinFrame,
            command.FrameSequenceMaxFrame);
        if (frameSettings.IsFailure || frameSettings.Value is null)
        {
            return Result.Failure<CreateProjectFolderResult>(frameSettings.Error ?? "帧序列设置无效。");
        }

        var projectFolder = Path.GetFullPath(Path.Combine(command.ParentFolderPath.Trim(), folderName));
        if (Directory.Exists(projectFolder) || File.Exists(projectFolder))
        {
            return Result.Failure<CreateProjectFolderResult>("这个位置已经有同名文件夹或文件。");
        }

        var assetsPath = ProjectFolderLayout.AssetsPath(projectFolder);
        var archivePath = ProjectFolderLayout.ArchivePath(projectFolder);

        var project = AnimationProject.Create(
            command.Name.Trim(),
            new EpisodeNumber(command.Episode),
            naming.Value,
            archive.Value,
            new WorkspacePath(archivePath),
            RecognitionPatternParser.Parse(command.RecognitionPatternsText),
            frameSettings.Value);
        if (project.IsFailure || project.Value is null)
        {
            return Result.Failure<CreateProjectFolderResult>(project.Error ?? "项目创建失败。");
        }

        Directory.CreateDirectory(assetsPath);
        Directory.CreateDirectory(archivePath);
        Directory.CreateDirectory(ProjectFolderLayout.ProjectDataPath(projectFolder));

        _folderStore.Register(project.Value.Id, projectFolder);
        try
        {
            await _projectRepository.SaveAsync(project.Value, cancellationToken);

            var plan = CutPlan.Create(project.Value.Id);
            plan.SetSourcePath(assetsPath);
            plan.ReleaseAllMountsForManualWorkflow();
            await _cutPlanRepository.SaveAsync(plan, cancellationToken);
            await _unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            _folderStore.Unregister(project.Value.Id);
            throw;
        }

        return Result.Success(new CreateProjectFolderResult(
            project.Value.Id,
            projectFolder,
            assetsPath,
            archivePath));
    }
}
