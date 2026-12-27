namespace CutLab.Infrastructure.FileSystem;

using CutLab.Application.Common.Interfaces;
using CutLab.Domain.Operations;
using CutLab.Domain.ValueObjects;

internal sealed class LocalFileSystemGateway : IFileSystemGateway
{
    private static readonly HashSet<string> SupportedExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ".png", ".jpg", ".jpeg", ".psd", ".pdf", ".clip",
            ".webp", ".bmp", ".tif", ".tiff"
        };

    public async IAsyncEnumerable<FilePath> EnumerateFilesAsync(
        WorkspacePath root,
        bool recursive,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(root.Value))
        {
            yield break;
        }

        var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        foreach (var file in Directory.EnumerateFiles(root.Value, "*.*", option))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!SupportedExtensions.Contains(Path.GetExtension(file)))
            {
                continue;
            }

            yield return new FilePath(file);
        }

        await Task.CompletedTask;
    }

    public Task ApplyOperationsAsync(
        OperationBatch batch,
        IProgress<OperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var entries = batch.Entries.ToList();
        var applied = new List<FileOperationEntry>();
        var completed = 0;

        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                switch (entry.Kind)
                {
                    case OperationKind.Rename:
                        ApplyRename(entry);
                        entry.MarkSuccess();
                        applied.Add(entry);
                        break;
                    case OperationKind.Move:
                        ApplyMove(entry);
                        entry.MarkSuccess();
                        applied.Add(entry);
                        break;
                    case OperationKind.CreateDirectory:
                        Directory.CreateDirectory(entry.TargetPath.Value);
                        entry.MarkSuccess();
                        applied.Add(entry);
                        break;
                    default:
                        entry.MarkFailed();
                        RollbackApplied(applied);
                        MarkAllFailed(entries);
                        progress?.Report(new OperationProgress(entries.Count, entries.Count, entry.SourcePath.Value));
                        return Task.CompletedTask;
                }
            }
            catch
            {
                entry.MarkFailed();
                RollbackApplied(applied);
                MarkAllFailed(entries);
                progress?.Report(new OperationProgress(entries.Count, entries.Count, entry.SourcePath.Value));
                return Task.CompletedTask;
            }

            completed++;
            progress?.Report(new OperationProgress(completed, entries.Count, entry.SourcePath.Value));
        }

        return Task.CompletedTask;
    }

    public Task RevertOperationsAsync(OperationBatch batch, CancellationToken cancellationToken = default)
    {
        foreach (var entry in batch.GetSuccessfulEntries().Reverse())
        {
            cancellationToken.ThrowIfCancellationRequested();
            TryRevertEntry(entry);
        }

        return Task.CompletedTask;
    }

    private static void RollbackApplied(IReadOnlyList<FileOperationEntry> applied)
    {
        foreach (var entry in applied.Reverse())
        {
            TryRevertEntry(entry);
            entry.MarkFailed();
        }
    }

    private static void MarkAllFailed(IEnumerable<FileOperationEntry> entries)
    {
        foreach (var entry in entries)
        {
            entry.MarkFailed();
        }
    }

    private static void TryRevertEntry(FileOperationEntry entry)
    {
        switch (entry.Kind)
        {
            case OperationKind.Rename:
            case OperationKind.Move:
                SafeMoveBack(entry.TargetPath.Value, entry.SourcePath.Value);
                break;
            case OperationKind.CreateDirectory:
                SafeDeleteEmptyDirectory(entry.TargetPath.Value);
                break;
        }
    }

    private static void SafeMoveBack(string fromPath, string toPath)
    {
        if (!File.Exists(fromPath))
        {
            return;
        }

        if (File.Exists(toPath) || Directory.Exists(toPath))
        {
            return;
        }

        var targetDirectory = Path.GetDirectoryName(toPath);
        if (!string.IsNullOrWhiteSpace(targetDirectory))
        {
            Directory.CreateDirectory(targetDirectory);
        }

        File.Move(fromPath, toPath, overwrite: false);
    }

    private static void SafeDeleteEmptyDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        if (Directory.EnumerateFileSystemEntries(path).Any())
        {
            return;
        }

        Directory.Delete(path, recursive: false);
    }

    private static void ApplyRename(FileOperationEntry entry)
    {
        if (!File.Exists(entry.SourcePath.Value))
        {
            throw new FileNotFoundException("源文件不存在。", entry.SourcePath.Value);
        }

        if (File.Exists(entry.TargetPath.Value) || Directory.Exists(entry.TargetPath.Value))
        {
            throw new IOException($"目标文件已存在：{entry.TargetPath.Value}");
        }

        var targetDirectory = Path.GetDirectoryName(entry.TargetPath.Value);
        if (!string.IsNullOrWhiteSpace(targetDirectory))
        {
            Directory.CreateDirectory(targetDirectory);
        }

        File.Move(entry.SourcePath.Value, entry.TargetPath.Value);
    }

    private static void ApplyMove(FileOperationEntry entry) => ApplyRename(entry);
}
