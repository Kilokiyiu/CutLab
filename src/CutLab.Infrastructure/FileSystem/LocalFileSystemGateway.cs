namespace CutLab.Infrastructure.FileSystem;

using CutLab.Application.Common;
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
                        StampCompletedFile(entry);
                        entry.MarkSuccess();
                        applied.Add(entry);
                        break;
                    case OperationKind.Move:
                        ApplyMove(entry);
                        StampCompletedFile(entry);
                        entry.MarkSuccess();
                        applied.Add(entry);
                        break;
                    case OperationKind.CreateDirectory:
                        Directory.CreateDirectory(entry.TargetPath.Value);
                        entry.MarkSuccess();
                        applied.Add(entry);
                        break;
                    case OperationKind.Copy:
                        ApplyCopy(entry);
                        StampCompletedFile(entry);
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

    public Task<IReadOnlyList<FileOperationRevertResult>> RevertOperationsAsync(
        OperationBatch batch,
        CancellationToken cancellationToken = default)
    {
        var results = new List<FileOperationRevertResult>();
        foreach (var entry in batch.GetSuccessfulEntries().Reverse())
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(RevertEntry(entry, requireStamp: true));
        }

        return Task.FromResult<IReadOnlyList<FileOperationRevertResult>>(results);
    }

    public IReadOnlyList<IncompleteBatchItemReport> InspectIncompleteBatch(OperationBatch batch)
    {
        return batch.Entries.Select(InspectEntry).ToList();
    }

    public Task<IReadOnlyList<FileOperationRevertResult>> RevertSafeIncompleteEntriesAsync(
        OperationBatch batch,
        CancellationToken cancellationToken = default)
    {
        var results = new List<FileOperationRevertResult>();
        foreach (var entry in batch.Entries.Reverse())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var preview = ClassifyEntry(entry, requireStamp: true, execute: false);
            if (preview.Outcome == RevertOutcome.Recovered)
            {
                results.Add(RevertEntry(entry, requireStamp: true));
            }
            else
            {
                results.Add(new FileOperationRevertResult(
                    entry.Id,
                    entry.Kind,
                    entry.SourcePath.Value,
                    entry.TargetPath.Value,
                    preview.Outcome,
                    preview.Message));
            }
        }

        return Task.FromResult<IReadOnlyList<FileOperationRevertResult>>(results);
    }

    public void RemoveEmptyCopyAncestors(OperationBatch batch, string stopDirectory)
    {
        if (batch.OperationType != BatchOperationType.Copy || string.IsNullOrWhiteSpace(stopDirectory))
        {
            return;
        }

        var stopFullPath = Path.GetFullPath(stopDirectory);
        foreach (var entry in batch.Entries.Where(item => item.Kind == OperationKind.Copy))
        {
            var directory = Path.GetDirectoryName(entry.TargetPath.Value);
            while (!string.IsNullOrWhiteSpace(directory))
            {
                var fullDirectory = Path.GetFullPath(directory);
                if (string.Equals(fullDirectory, stopFullPath, StringComparison.OrdinalIgnoreCase)
                    || !IsStrictlyInside(fullDirectory, stopFullPath))
                {
                    break;
                }

                if (!Directory.Exists(fullDirectory))
                {
                    directory = Path.GetDirectoryName(fullDirectory);
                    continue;
                }

                if (Directory.EnumerateFileSystemEntries(fullDirectory).Any())
                {
                    break;
                }

                Directory.Delete(fullDirectory, recursive: false);
                directory = Path.GetDirectoryName(fullDirectory);
            }
        }
    }

    private static bool IsStrictlyInside(string path, string root)
    {
        var normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var normalizedPath = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static void StampCompletedFile(FileOperationEntry entry)
    {
        var info = new FileInfo(entry.TargetPath.Value);
        entry.RecordCompletion(info.Length, info.LastWriteTimeUtc.Ticks);
    }

    private static void RollbackApplied(IReadOnlyList<FileOperationEntry> applied)
    {
        foreach (var entry in applied.Reverse())
        {
            RevertEntry(entry, requireStamp: false);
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

    private static IncompleteBatchItemReport InspectEntry(FileOperationEntry entry)
    {
        var preview = ClassifyEntry(entry, requireStamp: true, execute: false);
        return new IncompleteBatchItemReport(
            entry.Id,
            entry.Kind,
            entry.SourcePath.Value,
            entry.TargetPath.Value,
            preview.Outcome,
            preview.Outcome == RevertOutcome.Recovered,
            preview.Message);
    }

    private static FileOperationRevertResult RevertEntry(FileOperationEntry entry, bool requireStamp)
    {
        var classified = ClassifyEntry(entry, requireStamp, execute: true);
        return new FileOperationRevertResult(
            entry.Id,
            entry.Kind,
            entry.SourcePath.Value,
            entry.TargetPath.Value,
            classified.Outcome,
            classified.Message);
    }

    private static (RevertOutcome Outcome, string Message) ClassifyEntry(
        FileOperationEntry entry,
        bool requireStamp,
        bool execute)
    {
        try
        {
            return entry.Kind switch
            {
                OperationKind.Copy => ClassifyCopy(entry, requireStamp, execute),
                OperationKind.Rename or OperationKind.Move => ClassifyMoveBack(entry, requireStamp, execute),
                OperationKind.CreateDirectory => ClassifyDirectory(entry, execute),
                _ => (RevertOutcome.Failed, "不支持的操作类型。")
            };
        }
        catch (Exception ex)
        {
            return (RevertOutcome.Failed, ex.Message);
        }
    }

    private static (RevertOutcome Outcome, string Message) ClassifyCopy(
        FileOperationEntry entry,
        bool requireStamp,
        bool execute)
    {
        var target = entry.TargetPath.Value;
        if (!File.Exists(target))
        {
            return (RevertOutcome.NotFound, "复制件已经不在。");
        }

        if (requireStamp && !entry.HasCompletionStamp)
        {
            return (RevertOutcome.Unverifiable, "缺少复制完成时的大小和修改时间，没有删除这个文件。");
        }

        if (requireStamp && !MatchesStamp(entry, target))
        {
            return (RevertOutcome.ChangedNotReverted, "复制件的大小或修改时间已经变化，没有删除。");
        }

        if (execute)
        {
            File.Delete(target);
            return (RevertOutcome.Recovered, "已删除复制件。");
        }

        return (RevertOutcome.Recovered, "复制件仍与完成时一致，可以删除。");
    }

    private static (RevertOutcome Outcome, string Message) ClassifyMoveBack(
        FileOperationEntry entry,
        bool requireStamp,
        bool execute)
    {
        var current = entry.TargetPath.Value;
        var original = entry.SourcePath.Value;
        if (!File.Exists(current))
        {
            return File.Exists(original)
                ? (RevertOutcome.NotFound, "目标位置已经没有这份文件，原位置仍有文件。")
                : (RevertOutcome.NotFound, "原位置和目标位置都找不到这份文件。");
        }

        if (requireStamp && !entry.HasCompletionStamp)
        {
            return (RevertOutcome.Unverifiable, "缺少完成时的大小和修改时间，没有把文件移回去。");
        }

        if (requireStamp && !MatchesStamp(entry, current))
        {
            return (RevertOutcome.ChangedNotReverted, "文件的大小或修改时间已经变化，没有移回去。");
        }

        if (File.Exists(original) || Directory.Exists(original))
        {
            return (RevertOutcome.Failed, "原位置已被占用，没有移回去。");
        }

        if (execute)
        {
            var targetDirectory = Path.GetDirectoryName(original);
            if (!string.IsNullOrWhiteSpace(targetDirectory))
            {
                Directory.CreateDirectory(targetDirectory);
            }

            File.Move(current, original, overwrite: false);
            return (RevertOutcome.Recovered, "已把文件移回原位置。");
        }

        return (RevertOutcome.Recovered, "文件仍与完成时一致，可以移回原位置。");
    }

    private static (RevertOutcome Outcome, string Message) ClassifyDirectory(FileOperationEntry entry, bool execute)
    {
        var path = entry.TargetPath.Value;
        if (!Directory.Exists(path))
        {
            return (RevertOutcome.NotFound, "目录已经不在。");
        }

        if (Directory.EnumerateFileSystemEntries(path).Any())
        {
            return (RevertOutcome.ChangedNotReverted, "目录里还有其他内容，没有删除。");
        }

        if (execute)
        {
            Directory.Delete(path, recursive: false);
            return (RevertOutcome.Recovered, "已删除空目录。");
        }

        return (RevertOutcome.Recovered, "目录仍为空，可以删除。");
    }

    private static bool MatchesStamp(FileOperationEntry entry, string path)
    {
        var info = new FileInfo(path);
        return entry.MatchesCompletionStamp(info.Length, info.LastWriteTimeUtc.Ticks);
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

    private static void ApplyCopy(FileOperationEntry entry)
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

        File.Copy(entry.SourcePath.Value, entry.TargetPath.Value, overwrite: false);
    }
}
