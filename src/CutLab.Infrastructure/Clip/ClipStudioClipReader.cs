namespace CutLab.Infrastructure.Clip;

using System.Security.Cryptography;
using System.Text;
using CutLab.Application.Common.Interfaces;
using Microsoft.Data.Sqlite;

public sealed class ClipStudioClipReader : IClipPreviewService
{
    private readonly string _cacheDirectory;

    public ClipStudioClipReader(string? cacheDirectory = null)
    {
        _cacheDirectory = cacheDirectory
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CutLab",
                "clip-previews");
        Directory.CreateDirectory(_cacheDirectory);
    }

    public ClipPreviewInfo? TryRead(string clipPath)
    {
        if (string.IsNullOrWhiteSpace(clipPath)
            || !File.Exists(clipPath)
            || !string.Equals(Path.GetExtension(clipPath), ".clip", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            var bytes = File.ReadAllBytes(clipPath);
            if (bytes.Length < 100 || !StartsWith(bytes, "CSFCHUNK"u8))
            {
                return null;
            }

            var previewPath = ExtractOrReusePreview(clipPath, bytes);
            var timeline = TryReadTimeline(bytes);
            var sidecar = FindSidecarPlayback(clipPath);
            var hasInternal = ClipStudioAnimationDecoder.HasDecodableAnimation(bytes);
            var notes = BuildNotes(timeline, sidecar, hasInternal);

            return new ClipPreviewInfo(
                clipPath,
                previewPath,
                timeline?.FrameRate,
                timeline?.StartFrame,
                timeline?.EndFrame,
                timeline?.DurationSeconds,
                timeline?.Name,
                sidecar.ImageSequenceDirectory,
                sidecar.VideoPath,
                notes,
                hasInternal,
                hasInternal && timeline is not null
                    ? Math.Max(1, (int)Math.Ceiling(timeline.EndFrame) - (int)Math.Floor(timeline.StartFrame))
                    : null);
        }
        catch
        {
            return null;
        }
    }

    public string? GetPreviewImagePath(string clipPath) => TryRead(clipPath)?.PreviewImagePath;

    public ClipAnimationPlayback? EnsureAnimationPlayback(string clipPath)
    {
        if (string.IsNullOrWhiteSpace(clipPath)
            || !File.Exists(clipPath)
            || !string.Equals(Path.GetExtension(clipPath), ".clip", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            var bytes = File.ReadAllBytes(clipPath);
            var timeline = TryReadTimeline(bytes);
            var hint = timeline is null
                ? null
                : new ClipStudioAnimationDecoder.TimelineHint(
                    timeline.Name,
                    timeline.FrameRate,
                    timeline.StartFrame,
                    timeline.EndFrame);
            return ClipStudioAnimationDecoder.TryExport(clipPath, bytes, _cacheDirectory, hint);
        }
        catch
        {
            return null;
        }
    }

    private static string BuildNotes(TimelineInfo? timeline, SidecarPlayback sidecar, bool hasInternal)
    {
        if (hasInternal)
        {
            return timeline is null
                ? "可从 CLIP 内部解码动画帧。"
                : $"可从 CLIP 内部解码动画（{timeline.FrameRate:0.##} fps，约 {timeline.DurationSeconds:0.##} 秒）。";
        }

        if (timeline is null)
        {
            return "已提取画布预览；未读到时间轴元数据。";
        }

        if (sidecar.VideoPath is not null || sidecar.ImageSequenceDirectory is not null)
        {
            return "已提取预览，并发现可播放的导出序列/视频。";
        }

        return "已提取画布预览与时间轴时长。当前文件未检出可解码的セル动画轨；可从 CSP 导出序列帧或视频作为后备。";
    }

    private string? ExtractOrReusePreview(string clipPath, byte[] bytes)
    {
        var cachePath = GetCachePath(clipPath);
        var sourceWrite = File.GetLastWriteTimeUtc(clipPath);
        if (File.Exists(cachePath) && File.GetLastWriteTimeUtc(cachePath) >= sourceWrite)
        {
            return cachePath;
        }

        var fromDb = TryExtractPreviewFromSqlite(bytes);
        if (fromDb is { Length: > 0 })
        {
            AtomicWriteBytes(cachePath, fromDb);
            return cachePath;
        }

        var png = FindFirstPng(bytes);
        if (png is null)
        {
            return null;
        }

        AtomicWriteBytes(cachePath, png);
        return cachePath;
    }

    private static byte[]? TryExtractPreviewFromSqlite(byte[] bytes)
    {
        if (!TryMaterializeSqlite(bytes, out var tempDb))
        {
            return null;
        }

        try
        {
            using var connection = new SqliteConnection($"Data Source={tempDb};Mode=ReadOnly");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT ImageData FROM CanvasPreview ORDER BY _PW_ID LIMIT 1;";
            var value = command.ExecuteScalar();
            if (value is byte[] image && image.Length > 8 && image[0] == 0x89 && image[1] == 0x50)
            {
                return image;
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            try { File.Delete(tempDb); } catch { }
        }

        return null;
    }

    private static TimelineInfo? TryReadTimeline(byte[] bytes)
    {
        if (!TryMaterializeSqlite(bytes, out var tempDb))
        {
            return null;
        }

        try
        {
            using var connection = new SqliteConnection($"Data Source={tempDb};Mode=ReadOnly");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT TimeLineName, FrameRate, StartFrame, EndFrame FROM TimeLine ORDER BY _PW_ID LIMIT 1;";
            using var reader = command.ExecuteReader();
            if (!reader.Read()) return null;

            var name = reader.IsDBNull(0) ? null : reader.GetString(0);
            var frameRate = reader.IsDBNull(1) ? 24.0 : Convert.ToDouble(reader.GetValue(1));
            var start = reader.IsDBNull(2) ? 0.0 : Convert.ToDouble(reader.GetValue(2));
            var end = reader.IsDBNull(3) ? start : Convert.ToDouble(reader.GetValue(3));
            if (frameRate <= 0) frameRate = 24;
            return new TimelineInfo(name, frameRate, start, end, Math.Max(0, (end - start) / frameRate));
        }
        catch
        {
            return null;
        }
        finally
        {
            try { File.Delete(tempDb); } catch { }
        }
    }

    private static bool TryMaterializeSqlite(byte[] bytes, out string tempDb)
    {
        tempDb = string.Empty;
        var magic = Encoding.ASCII.GetBytes("SQLite format 3");
        var offset = IndexOf(bytes, magic);
        if (offset < 0 || offset + 32 >= bytes.Length)
        {
            return false;
        }

        var pageSizeRaw = ReadUInt16Be(bytes, offset + 16);
        int pageSize = pageSizeRaw == 1 ? 65536 : pageSizeRaw;
        if (pageSize is < 512 or > 65536) return false;

        var pageCount = ReadUInt32Be(bytes, offset + 28);
        long dbLengthLong = (long)pageSize * pageCount;
        if (dbLengthLong <= 0 || offset + dbLengthLong > bytes.Length || dbLengthLong > int.MaxValue)
        {
            return false;
        }

        tempDb = Path.Combine(Path.GetTempPath(), $"cutlab-clip-{Guid.NewGuid():N}.sqlite");
        File.WriteAllBytes(tempDb, bytes.AsSpan(offset, (int)dbLengthLong).ToArray());
        return true;
    }

    private static SidecarPlayback FindSidecarPlayback(string clipPath)
    {
        var directory = Path.GetDirectoryName(clipPath) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(clipPath);
        string? video = null;
        foreach (var ext in new[] { ".mp4", ".webm", ".mov", ".avi" })
        {
            var candidate = Path.Combine(directory, stem + ext);
            if (File.Exists(candidate))
            {
                video = candidate;
                break;
            }
        }

        string? sequenceDir = null;
        foreach (var candidate in new[]
                 {
                     Path.Combine(directory, stem),
                     Path.Combine(directory, stem + "_frames"),
                     Path.Combine(directory, stem + "_seq"),
                 })
        {
            if (Directory.Exists(candidate)
                && Directory.EnumerateFiles(candidate, "*.png").Any())
            {
                sequenceDir = candidate;
                break;
            }
        }

        return new SidecarPlayback(sequenceDir, video);
    }

    private string GetCachePath(string clipPath)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(clipPath)))).ToLowerInvariant();
        return Path.Combine(_cacheDirectory, hash + ".png");
    }

    private static void AtomicWriteBytes(string path, byte[] bytes)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Copy(temp, path, overwrite: true);
        File.Delete(temp);
    }

    private static byte[]? FindFirstPng(byte[] bytes)
    {
        var signature = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var start = IndexOf(bytes, signature);
        if (start < 0) return null;

        // Find IEND
        var iend = Encoding.ASCII.GetBytes("IEND");
        var pos = start + 8;
        while (pos + 12 <= bytes.Length)
        {
            var length = (int)ReadUInt32Be(bytes, pos);
            if (pos + 12 + length > bytes.Length) return null;
            if (bytes.AsSpan(pos + 4, 4).SequenceEqual(iend))
            {
                var end = pos + 12 + length;
                return bytes[start..end];
            }

            pos += 12 + length;
        }

        return null;
    }

    private static bool StartsWith(byte[] data, ReadOnlySpan<byte> prefix) =>
        data.Length >= prefix.Length && data.AsSpan(0, prefix.Length).SequenceEqual(prefix);

    private static int IndexOf(byte[] haystack, byte[] needle)
    {
        var span = haystack.AsSpan();
        var index = span.IndexOf(needle);
        return index;
    }

    private static ushort ReadUInt16Be(byte[] data, int offset) =>
        (ushort)((data[offset] << 8) | data[offset + 1]);

    private static uint ReadUInt32Be(byte[] data, int offset) =>
        ((uint)data[offset] << 24)
        | ((uint)data[offset + 1] << 16)
        | ((uint)data[offset + 2] << 8)
        | data[offset + 3];

    private sealed record TimelineInfo(string? Name, double FrameRate, double StartFrame, double EndFrame, double DurationSeconds);

    private sealed record SidecarPlayback(string? ImageSequenceDirectory, string? VideoPath);
}
