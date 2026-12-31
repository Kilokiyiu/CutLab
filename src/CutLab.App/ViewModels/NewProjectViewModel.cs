namespace CutLab.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CutLab.Application.Projects.ProjectFolder;
using CutLab.Application.Projects.Templates;
using CutLab.Application.Common;

public sealed record NewProjectDialogResult(CreateProjectFolderCommand Command);

public partial class NewProjectViewModel : ViewModelBase
{
    private readonly IProjectTemplateCatalog _templateCatalog;

    public NewProjectViewModel(IProjectTemplateCatalog templateCatalog)
    {
        _templateCatalog = templateCatalog;
        AvailableTemplates = _templateCatalog.List();
        SelectedTemplate = AvailableTemplates.FirstOrDefault();
        ApplySelectedTemplate();
    }

    public IReadOnlyList<ProjectTemplateSummary> AvailableTemplates { get; }

    public NewProjectDialogResult? Result { get; private set; }

    [ObservableProperty]
    private ProjectTemplateSummary? _selectedTemplate;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private int _episode = 1;

    [ObservableProperty]
    private string _parentFolderPath = string.Empty;

    [ObservableProperty]
    private string _projectFolderPreview = string.Empty;

    [ObservableProperty]
    private string _namingTemplate = "EP{EP:02}_S{SC:02}_C{CUT:03}_{TYPE}";

    [ObservableProperty]
    private string _archivePathPattern = "EP{EP:02}/S{SC:02}/C{CUT:03}/{TYPE}";

    [ObservableProperty]
    private string _archiveFoldersText = "分镜, 原画, 动画, 背景, 渲染";

    [ObservableProperty]
    private string _typeSuffixesText = "分镜, 原画, 动画, 背景, 渲染";

    [ObservableProperty]
    private string _recognitionPatternsText = string.Empty;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    partial void OnSelectedTemplateChanged(ProjectTemplateSummary? value) => ApplySelectedTemplate();

    partial void OnNameChanged(string value)
    {
        RefreshProjectFolderPreview();
        RefreshNameError();
    }

    partial void OnParentFolderPathChanged(string value) => RefreshProjectFolderPreview();

    [RelayCommand]
    private void ApplySelectedTemplate()
    {
        if (SelectedTemplate is null)
        {
            return;
        }

        var template = _templateCatalog.Get(SelectedTemplate.Name);
        if (template is null)
        {
            return;
        }

        NamingTemplate = template.NamingTemplate;
        ArchivePathPattern = template.ArchivePathPattern;
        ArchiveFoldersText = string.Join(", ", template.ArchiveFolders);
        TypeSuffixesText = TypeSuffixesTextFromTemplate(template);
        RecognitionPatternsText = string.Join(Environment.NewLine, template.RecognitionPatterns);
        ErrorMessage = string.Empty;
    }

    public bool TryBuildResult()
    {
        ErrorMessage = string.Empty;

        if (!ProjectFolderLayout.TryGetFolderName(Name, out var folderName, out var nameError))
        {
            ErrorMessage = nameError;
            return false;
        }

        if (string.IsNullOrWhiteSpace(ParentFolderPath) || !Directory.Exists(ParentFolderPath))
        {
            ErrorMessage = "请选择有效的项目存放位置。";
            return false;
        }

        var projectFolder = Path.Combine(ParentFolderPath.Trim(), folderName);
        if (Directory.Exists(projectFolder) || File.Exists(projectFolder))
        {
            ErrorMessage = "这个位置已经有同名文件夹或文件。";
            return false;
        }

        var folders = ArchiveFoldersText
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        Result = new NewProjectDialogResult(
            new CreateProjectFolderCommand(
                ParentFolderPath.Trim(),
                Name.Trim(),
                Episode,
                NamingTemplate,
                ArchivePathPattern,
                folders,
                RecognitionPatternsText,
                TypeSuffixesText));

        return true;
    }

    private void RefreshProjectFolderPreview()
    {
        if (string.IsNullOrWhiteSpace(ParentFolderPath)
            || !ProjectFolderLayout.TryGetFolderName(Name, out var folderName, out _))
        {
            ProjectFolderPreview = string.Empty;
            return;
        }

        ProjectFolderPreview = Path.Combine(ParentFolderPath.Trim(), folderName);
    }

    private void RefreshNameError()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            if (IsNameError(ErrorMessage))
            {
                ErrorMessage = string.Empty;
            }

            return;
        }

        if (!ProjectFolderLayout.TryGetFolderName(Name, out _, out var nameError))
        {
            ErrorMessage = nameError;
            return;
        }

        if (IsNameError(ErrorMessage))
        {
            ErrorMessage = string.Empty;
        }
    }

    private static bool IsNameError(string message) =>
        message is "项目名称不能为空。"
            or "项目名称不能作为文件夹名。"
            or "项目名称包含不能用于文件夹的字符。";

    private static string TypeSuffixesTextFromTemplate(ProjectTemplateDefinition template) =>
        TypeSuffixesParser.Format(template.TypeSuffixes);
}
