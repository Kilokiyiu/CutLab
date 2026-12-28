namespace CutLab.Infrastructure.Persistence;

using System.Text.Json;
using CutLab.Domain.Common;
using CutLab.Domain.Cuts;
using CutLab.Domain.Projects;
using CutLab.Domain.ValueObjects;

internal sealed record LegacyCutCatalogMigrationResult(
    CutPlan Plan,
    int CardCount,
    int MountCount,
    int UnmountedFileCount,
    int SkippedMissingCutRows,
    IReadOnlyList<string> Warnings);

/// <summary>
/// 把旧版「一行一个文件」的卡目录转换成镜头卡集合。只读取旧文件，不修改、不删除，旧文件本身就是迁移前的备份。
/// </summary>
internal sealed class LegacyCutCatalogMigrator
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly string _legacyCatalogDirectory;

    public LegacyCutCatalogMigrator(string legacyCatalogDirectory)
    {
        _legacyCatalogDirectory = legacyCatalogDirectory;
    }

    public string GetLegacyPath(ProjectId projectId) =>
        Path.Combine(_legacyCatalogDirectory, $"{projectId.Value:D}.json");

    public Result<LegacyCutCatalogMigrationResult> Migrate(ProjectId projectId)
    {
        var path = GetLegacyPath(projectId);
        if (!File.Exists(path))
        {
            return Result.Failure<LegacyCutCatalogMigrationResult>($"找不到旧卡目录：{path}");
        }

        LegacyCatalogDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<LegacyCatalogDocument>(File.ReadAllText(path), JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return Result.Failure<LegacyCutCatalogMigrationResult>($"旧卡目录无法读取：{path}（{ex.Message}）");
        }

        if (document is null)
        {
            return Result.Failure<LegacyCutCatalogMigrationResult>($"旧卡目录为空：{path}");
        }

        var converted = Convert(projectId, document.Entries);
        converted.Plan.SetSourcePath(document.SourcePath);
        return Result.Success(converted);
    }

    private static LegacyCutCatalogMigrationResult Convert(ProjectId projectId, IReadOnlyList<LegacyCatalogEntry> entries)
    {
        var plan = CutPlan.Create(projectId);
        var warnings = new List<string>();
        var skippedMissingCutRows = 0;

        var cardRows = new List<(CutNumber CutNumber, LegacyCatalogEntry Entry)>();
        foreach (var entry in entries)
        {
            var path = entry.SourcePath?.Trim() ?? string.Empty;
            if (TryGetCutNumber(entry) is not { } cutNumber)
            {
                if (path.Length == 0)
                {
                    warnings.Add("跳过一行既没有卡号也没有文件的记录。");
                    continue;
                }

                plan.AddUnmountedFile(new FilePath(path), entry.Note);
                continue;
            }

            // 缺卡检测生成的提示行不是用户排的卡，不转换成镜头卡。
            if (path.Length == 0 && entry.IsMissingCut && !entry.IsPlaceholder && !entry.IsManuallyEdited)
            {
                skippedMissingCutRows++;
                continue;
            }

            cardRows.Add((cutNumber, entry));
        }

        var mergedNotes = cardRows
            .GroupBy(row => row.CutNumber)
            .ToDictionary(
                group => group.Key,
                group => string.Join(
                    "\n",
                    group.Select(row => row.Entry.Note?.Trim() ?? string.Empty)
                        .Where(note => note.Length > 0)
                        .Distinct()));

        foreach (var (cutNumber, entry) in cardRows)
        {
            var card = plan.FindCard(cutNumber) ?? plan.AddCard(cutNumber, mergedNotes[cutNumber]).Value!;
            var path = entry.SourcePath?.Trim() ?? string.Empty;
            if (path.Length == 0)
            {
                continue;
            }

            var mounted = plan.Mount(
                card.Id,
                new FilePath(path),
                NormalizeAssetTypeLabel(entry.AssetTypeLabel),
                versionTag: null,
                entry.IsManuallyEdited ? MountSource.Manual : MountSource.Automatic);
            if (mounted.IsFailure)
            {
                warnings.Add(mounted.Error ?? $"无法挂载：{path}");
            }
        }

        return new LegacyCutCatalogMigrationResult(
            plan,
            plan.Cards.Count,
            plan.Cards.Sum(card => card.Mounts.Count),
            plan.UnmountedFiles.Count,
            skippedMissingCutRows,
            warnings);
    }

    private static CutNumber? TryGetCutNumber(LegacyCatalogEntry entry)
    {
        if (entry.Episode is not > 0 || entry.Scene is not > 0 || entry.Cut is not > 0)
        {
            return null;
        }

        var suffix = string.IsNullOrWhiteSpace(entry.InsertSuffix) ? null : entry.InsertSuffix.Trim();
        return new CutNumber(entry.Episode.Value, entry.Scene.Value, entry.Cut.Value, suffix);
    }

    // 旧版界面把缺少类型的行显示并保存为「—」。
    private static string? NormalizeAssetTypeLabel(string? label) =>
        string.IsNullOrWhiteSpace(label) || label.Trim() == "—" ? null : label.Trim();

    private sealed class LegacyCatalogDocument
    {
        public string? SourcePath { get; set; }
        public List<LegacyCatalogEntry> Entries { get; set; } = [];
    }

    private sealed class LegacyCatalogEntry
    {
        public int? Episode { get; set; }
        public int? Scene { get; set; }
        public int? Cut { get; set; }
        public string? InsertSuffix { get; set; }
        public string? SourcePath { get; set; }
        public string? AssetTypeLabel { get; set; }
        public string? Note { get; set; }
        public bool IsPlaceholder { get; set; }
        public bool IsMissingCut { get; set; }
        public bool IsManuallyEdited { get; set; }
    }
}
