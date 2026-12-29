namespace CutLab.Application.Projects.ProjectFolder;

public static class ProjectFolderLayout
{
    public const string AssetsFolderName = "Assets";
    public const string ArchiveFolderName = "Archive";
    public const string ProjectDataFolderName = "ProjectData";
    public const string ProjectFileName = "project.json";
    public const string CutPlanFileName = "cutplan.json";

    public static string AssetsPath(string projectFolder) =>
        Path.Combine(projectFolder, AssetsFolderName);

    public static string ArchivePath(string projectFolder) =>
        Path.Combine(projectFolder, ArchiveFolderName);

    public static string ProjectDataPath(string projectFolder) =>
        Path.Combine(projectFolder, ProjectDataFolderName);

    public static string ProjectFilePath(string projectFolder) =>
        Path.Combine(ProjectDataPath(projectFolder), ProjectFileName);

    public static string CutPlanFilePath(string projectFolder) =>
        Path.Combine(ProjectDataPath(projectFolder), CutPlanFileName);

    public static bool TryGetFolderName(string name, out string folderName, out string error)
    {
        folderName = name.Trim();
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(folderName))
        {
            error = "项目名称不能为空。";
            return false;
        }

        if (folderName is "." or "..")
        {
            error = "项目名称不能作为文件夹名。";
            return false;
        }

        if (folderName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            error = "项目名称包含不能用于文件夹的字符。";
            return false;
        }

        return true;
    }
}
