namespace CutLab.Domain.ValueObjects;

using System.Text.RegularExpressions;
using CutLab.Domain.Common;

public sealed record ArchiveTemplate(
    string PathPattern,
    IReadOnlyList<string> FolderNames)
{
    private static readonly Regex DriveRootRegex = new(
        @"^[A-Za-z]:",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static Result<ArchiveTemplate> Create(string pathPattern, IReadOnlyList<string> folderNames)
    {
        if (string.IsNullOrWhiteSpace(pathPattern))
        {
            return Result.Failure<ArchiveTemplate>("归档路径模板不能为空。");
        }

        if (folderNames.Count == 0 || folderNames.Any(string.IsNullOrWhiteSpace))
        {
            return Result.Failure<ArchiveTemplate>("归档子目录不能为空。");
        }

        if (IsUnsafePathTemplate(pathPattern))
        {
            return Result.Failure<ArchiveTemplate>("归档路径模板不能包含 ..、绝对路径或非法字符。");
        }

        foreach (var folder in folderNames)
        {
            if (IsUnsafePathSegment(folder))
            {
                return Result.Failure<ArchiveTemplate>($"归档子目录非法：{folder}");
            }
        }

        return Result.Success(new ArchiveTemplate(pathPattern.Trim(), folderNames.ToList()));
    }

    private static bool IsUnsafePathTemplate(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.StartsWith('/') || trimmed.StartsWith('\\') || DriveRootRegex.IsMatch(trimmed))
        {
            return true;
        }

        if (trimmed.Contains("..", StringComparison.Ordinal))
        {
            return true;
        }

        foreach (var segment in trimmed.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            var check = segment
                .Replace("{", string.Empty, StringComparison.Ordinal)
                .Replace("}", string.Empty, StringComparison.Ordinal)
                .Replace(":", string.Empty, StringComparison.Ordinal);
            if (check.Length > 0 && check.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUnsafePathSegment(string value) =>
        value.Contains("..", StringComparison.Ordinal)
        || value.Contains('/')
        || value.Contains('\\')
        || value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
        || Path.IsPathRooted(value);
}
