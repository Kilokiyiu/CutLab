namespace CutLab.Application.Projects.ProjectFolder;

using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Common;
using CutLab.Domain.Projects;

public sealed record ImportProjectAssetsCommand(
    ProjectId ProjectId,
    IReadOnlyList<string> SourcePaths);

public sealed record ImportProjectAssetsResult(
    int CopiedCount,
    IReadOnlyList<string> SkippedNames);

public sealed class ImportProjectAssetsHandler
{
    private readonly IProjectFolderStore _folderStore;

    public ImportProjectAssetsHandler(IProjectFolderStore folderStore)
    {
        _folderStore = folderStore;
    }

    public Task<Result<ImportProjectAssetsResult>> HandleAsync(
        ImportProjectAssetsCommand command,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_folderStore.TryGetFolder(command.ProjectId, out var projectFolder))
        {
            return Task.FromResult(Result.Failure<ImportProjectAssetsResult>("当前项目不是项目文件夹。"));
        }

        var assetsPath = Path.GetFullPath(ProjectFolderLayout.AssetsPath(projectFolder));
        if (!Directory.Exists(assetsPath))
        {
            return Task.FromResult(Result.Failure<ImportProjectAssetsResult>("项目的 Assets 文件夹不存在。"));
        }

        var copied = 0;
        var skipped = new List<string>();

        foreach (var sourcePath in command.SourcePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                continue;
            }

            var fullSource = Path.GetFullPath(sourcePath.Trim());
            if (File.Exists(fullSource))
            {
                var fileName = Path.GetFileName(fullSource);
                var destination = Path.Combine(assetsPath, fileName);
                if (File.Exists(destination) || Directory.Exists(destination))
                {
                    skipped.Add(fileName);
                    continue;
                }

                File.Copy(fullSource, destination);
                copied++;
                continue;
            }

            if (!Directory.Exists(fullSource))
            {
                skipped.Add(Path.GetFileName(fullSource.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
                continue;
            }

            if (IsSameOrInside(fullSource, assetsPath) || IsSameOrInside(assetsPath, fullSource))
            {
                skipped.Add(Path.GetFileName(fullSource.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
                continue;
            }

            var folderName = Path.GetFileName(fullSource.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var destinationFolder = Path.Combine(assetsPath, folderName);
            if (File.Exists(destinationFolder) || Directory.Exists(destinationFolder))
            {
                skipped.Add(folderName);
                continue;
            }

            copied += CopyDirectory(fullSource, destinationFolder, cancellationToken);
        }

        return Task.FromResult(Result.Success(new ImportProjectAssetsResult(copied, skipped)));
    }

    private static int CopyDirectory(string source, string destination, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destination);
        var copied = 0;

        foreach (var file in Directory.GetFiles(source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
            copied++;
        }

        foreach (var directory in Directory.GetDirectories(source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            copied += CopyDirectory(
                directory,
                Path.Combine(destination, Path.GetFileName(directory)),
                cancellationToken);
        }

        return copied;
    }

    private static bool IsSameOrInside(string path, string possibleParent)
    {
        var normalizedPath = Path.GetFullPath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var normalizedParent = Path.GetFullPath(possibleParent)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return normalizedPath.StartsWith(normalizedParent, StringComparison.OrdinalIgnoreCase);
    }
}
