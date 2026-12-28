namespace CutLab.Infrastructure.Clip;

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using CutLab.Application.Common.Interfaces;
using Microsoft.Data.Sqlite;

/// <summary>
/// Decodes CLIP STUDIO PAINT animation cels and timeline exposure into PNG frames.
/// Format behavior verified against user samples; not a full CSP renderer.
/// </summary>
internal static class ClipStudioAnimationDecoder
{
    private static readonly Encoding Utf8 = Encoding.UTF8;
    private static readonly byte[] BlockBegin = Encoding.BigEndianUnicode.GetBytes("BlockDataBeginChunk");
    private static readonly byte[] BlockEnd = Encoding.BigEndianUnicode.GetBytes("BlockDataEndChunk");

    public static ClipAnimationPlayback? TryExport(
        string clipPath,
        byte[] fileBytes,
        string cacheRoot,
        TimelineHint? timelineHint)
    {
        if (fileBytes.Length < 100 || !StartsWith(fileBytes, "CSFCHUNK"u8))
        {
            return null;
        }

        var external = ParseExternalBodies(fileBytes);
        if (external.Count == 0)
        {
            return null;
        }

        if (!TryOpenSqlite(fileBytes, out var dbPath))
        {
            return null;
        }

        try
        {
            using var connection = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            connection.Open();

            var timeline = ReadTimeline(connection);
            if (timeline is null && timelineHint is not null)
            {
                timeline = new TimelineInfo(
                    timelineHint.Name,
                    timelineHint.FrameRate,
                    timelineHint.StartFrame,
                    timelineHint.EndFrame,
                    0);
            }

            if (timeline is null || timeline.FrameRate <= 0)
            {
                return null;
            }

            if (timeline.FirstTrackMainId == 0)
            {
                // Hint path without FirstTrack cannot decode cel tracks.
                return null;
            }

            var canvas = ReadCanvas(connection);
            if (canvas is null)
            {
                return null;
            }

            var layers = ReadLayers(connection);
            if (layers.Count == 0)
            {
                return null;
            }

            var tracks = ReadTracks(connection);
            var celTracks = DecodeCelTracks(tracks, timeline.FirstTrackMainId, external, layers);
            if (celTracks.Count == 0)
            {
                return null;
            }

            var start = (int)Math.Floor(timeline.StartFrame);
            var end = (int)Math.Ceiling(timeline.EndFrame);
            if (end <= start)
            {
                end = start + 1;
            }

            // Soft cap to keep first-load cache reasonable (about 20 minutes at 30fps).
            const int maxFrames = 36_000;
            if (end - start > maxFrames)
            {
                end = start + maxFrames;
            }

            var frameCount = end - start;
            var cacheDir = GetAnimationCacheDirectory(cacheRoot, clipPath);
            Directory.CreateDirectory(cacheDir);
            var markerPath = Path.Combine(cacheDir, "meta.txt");
            var expectedMarker = $"v3-mask-vector|{File.GetLastWriteTimeUtc(clipPath):O}|{start}|{end}|{timeline.FrameRate:R}|{frameCount}";
            var framePaths = new List<string>(frameCount);
            for (var frame = start; frame < end; frame++)
            {
                framePaths.Add(Path.Combine(cacheDir, $"f{frame:D4}.png"));
            }

            if (File.Exists(markerPath)
                && File.ReadAllText(markerPath) == expectedMarker
                && framePaths.All(File.Exists))
            {
                return new ClipAnimationPlayback(
                    clipPath,
                    cacheDir,
                    framePaths,
                    timeline.FrameRate,
                    start,
                    end,
                    timeline.Name,
                    $"已从 CLIP 内部解码 {frameCount} 帧（{timeline.FrameRate:0.##} fps）。");
            }

            var rasterCache = new Dictionary<long, LayerRaster?>();
            LayerRaster? GetRaster(long mainId)
            {
                if (!rasterCache.TryGetValue(mainId, out var cached))
                {
                    cached = DecodeLayerRaster(connection, external, mainId);
                    rasterCache[mainId] = cached;
                }

                return cached;
            }

            var vectorIds = ReadVectorExternalIds(connection);
            var vectorCache = new Dictionary<long, List<List<VectorPoint>>?>();
            List<List<VectorPoint>>? GetVectors(long mainId)
            {
                if (!vectorCache.TryGetValue(mainId, out var cached))
                {
                    cached = null;
                    if (vectorIds.TryGetValue(mainId, out var key) && external.TryGetValue(key, out var body))
                    {
                        cached = ParseVectorStrokes(body);
                    }

                    vectorCache[mainId] = cached;
                }

                return cached;
            }

            for (var frame = start; frame < end; frame++)
            {
                var pixels = new byte[checked(canvas.Width * canvas.Height * 4)];
                PaintNode(
                    canvas.RootFolderMainId,
                    frame,
                    timeline.FrameRate,
                    layers,
                    celTracks,
                    GetRaster,
                    GetVectors,
                    pixels,
                    canvas.Width,
                    canvas.Height);

                var outPath = framePaths[frame - start];
                var temp = outPath + ".tmp";
                PngRgbaWriter.Write(temp, canvas.Width, canvas.Height, pixels);
                File.Copy(temp, outPath, overwrite: true);
                File.Delete(temp);
            }

            File.WriteAllText(markerPath, expectedMarker);

            return new ClipAnimationPlayback(
                clipPath,
                cacheDir,
                framePaths,
                timeline.FrameRate,
                start,
                end,
                timeline.Name,
                $"已从 CLIP 内部解码 {frameCount} 帧（{timeline.FrameRate:0.##} fps）。");
        }
        finally
        {
            try { File.Delete(dbPath); } catch { /* ignore */ }
        }
    }

    public static bool HasDecodableAnimation(byte[] fileBytes)
    {
        if (fileBytes.Length < 100 || !StartsWith(fileBytes, "CSFCHUNK"u8))
        {
            return false;
        }

        var external = ParseExternalBodies(fileBytes);
        if (!TryOpenSqlite(fileBytes, out var dbPath))
        {
            return false;
        }

        try
        {
            using var connection = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            connection.Open();
            var timeline = ReadTimeline(connection);
            if (timeline is null)
            {
                return false;
            }

            var layers = ReadLayers(connection);
            var tracks = ReadTracks(connection);
            return DecodeCelTracks(tracks, timeline.FirstTrackMainId, external, layers).Count > 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            try { File.Delete(dbPath); } catch { /* ignore */ }
        }
    }

    private static void PaintNode(
        long mainId,
        int frame,
        double fps,
        Dictionary<long, LayerInfo> layers,
        List<CelTrack> celTracks,
        Func<long, LayerRaster?> getRaster,
        Func<long, List<List<VectorPoint>>?> getVectors,
        byte[] canvas,
        int canvasW,
        int canvasH)
    {
        if (!layers.TryGetValue(mainId, out var layer) || layer.Visibility == 0)
        {
            return;
        }

        // FRAME_MASK and other mask layers store an opaque white fill that covers the drawing.
        if ((layer.LayerType & 2) != 0)
        {
            return;
        }

        if (layer.SpecialRenderType == 20 || layer.LayerType == 1584)
        {
            CompositeRaster(canvas, canvasW, canvasH, getRaster(mainId), layer);
            DrawVectorLayer(canvas, canvasW, canvasH, getVectors(mainId), layer);
            return;
        }

        var celTrack = celTracks.FirstOrDefault(track => track.LayerMainId == mainId);
        if (celTrack is not null)
        {
            var celName = CelNameAt(celTrack.Keys, frame, fps);
            foreach (var childId in Children(layers, mainId))
            {
                if (layers.TryGetValue(childId, out var child) && child.Name == celName)
                {
                    PaintNode(childId, frame, fps, layers, celTracks, getRaster, getVectors, canvas, canvasW, canvasH);
                }
            }

            return;
        }

        if (layer.IsFolder)
        {
            foreach (var childId in Children(layers, mainId))
            {
                PaintNode(childId, frame, fps, layers, celTracks, getRaster, getVectors, canvas, canvasW, canvasH);
            }

            return;
        }

        CompositeRaster(canvas, canvasW, canvasH, getRaster(mainId), layer);
        DrawVectorLayer(canvas, canvasW, canvasH, getVectors(mainId), layer);
    }

    private static IEnumerable<long> Children(Dictionary<long, LayerInfo> layers, long folderMainId)
    {
        if (!layers.TryGetValue(folderMainId, out var folder))
        {
            yield break;
        }

        var child = folder.FirstChildMainId;
        var guard = 0;
        while (child != 0 && layers.ContainsKey(child) && guard++ < 10_000)
        {
            yield return child;
            child = layers[child].NextMainId;
        }
    }

    private static string? CelNameAt(IReadOnlyList<CelKey> keys, int frame, double fps)
    {
        if (keys.Count == 0 || fps <= 0)
        {
            return null;
        }

        var time = frame * 60.0 / fps;
        CelKey? chosen = null;
        foreach (var key in keys)
        {
            if (key.Time60Hz <= time + 1e-6)
            {
                chosen = key;
            }
            else
            {
                break;
            }
        }

        if (chosen is null)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(chosen.Value.Tag))
        {
            return chosen.Value.Tag;
        }

        var value = chosen.Value.Value;
        return Math.Abs(value - Math.Round(value)) < 1e-4
            ? ((int)Math.Round(value)).ToString()
            : null;
    }

    private static void CompositeRaster(
        byte[] canvas,
        int canvasW,
        int canvasH,
        LayerRaster? raster,
        LayerInfo layer)
    {
        if (raster is null || layer.Opacity <= 0)
        {
            return;
        }

        var dx = layer.OffsetX + layer.RenderOffscreenOffsetX;
        var dy = layer.OffsetY + layer.RenderOffscreenOffsetY;
        var opacity = layer.Opacity;
        var src = raster.Rgba;
        var sw = raster.Width;
        var sh = raster.Height;

        for (var y = 0; y < sh; y++)
        {
            var cy = y + dy;
            if ((uint)cy >= (uint)canvasH)
            {
                continue;
            }

            for (var x = 0; x < sw; x++)
            {
                var cx = x + dx;
                if ((uint)cx >= (uint)canvasW)
                {
                    continue;
                }

                var si = (y * sw + x) * 4;
                var srcA = src[si + 3];
                if (srcA == 0)
                {
                    continue;
                }

                if (opacity < 256)
                {
                    srcA = (byte)(srcA * opacity / 256);
                    if (srcA == 0)
                    {
                        continue;
                    }
                }

                var di = (cy * canvasW + cx) * 4;
                var dstA = canvas[di + 3];
                if (dstA == 0)
                {
                    canvas[di] = src[si];
                    canvas[di + 1] = src[si + 1];
                    canvas[di + 2] = src[si + 2];
                    canvas[di + 3] = srcA;
                    continue;
                }

                // src-over
                var outA = srcA + dstA * (255 - srcA) / 255;
                if (outA == 0)
                {
                    continue;
                }

                canvas[di] = (byte)((src[si] * srcA + canvas[di] * dstA * (255 - srcA) / 255) / outA);
                canvas[di + 1] = (byte)((src[si + 1] * srcA + canvas[di + 1] * dstA * (255 - srcA) / 255) / outA);
                canvas[di + 2] = (byte)((src[si + 2] * srcA + canvas[di + 2] * dstA * (255 - srcA) / 255) / outA);
                canvas[di + 3] = (byte)outA;
            }
        }
    }


    private static Dictionary<long, string> ReadVectorExternalIds(SqliteConnection connection)
    {
        var map = new Dictionary<long, string>();
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT LayerId, VectorData FROM VectorObjectList;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(0) || reader.IsDBNull(1))
                {
                    continue;
                }

                var key = GetExternalKey(reader.GetValue(1));
                if (!string.IsNullOrEmpty(key))
                {
                    map[Convert.ToInt64(reader.GetValue(0))] = key;
                }
            }
        }
        catch (SqliteException)
        {
            // Older CLIP files have no vector table.
        }

        return map;
    }

    private static List<List<VectorPoint>> ParseVectorStrokes(byte[] body)
    {
        var strokes = new List<List<VectorPoint>>();
        var offset = 0;
        while (offset + 20 <= body.Length)
        {
            var headerSize = ReadU32Be(body, offset);
            var pointSize = ReadU32Be(body, offset + 8);
            var count = ReadU32Be(body, offset + 16);
            if (headerSize is not (76 or 88 or 92 or 96)
                || pointSize is not (88 or 104 or 120)
                || count > 200_000
                || offset + headerSize > body.Length)
            {
                break;
            }

            var points = new List<VectorPoint>((int)count);
            var cursor = offset + (int)headerSize;
            for (var i = 0; i < count; i++)
            {
                if (cursor + pointSize > body.Length)
                {
                    break;
                }

                var x = ReadF64Be(body, cursor);
                var y = ReadF64Be(body, cursor + 8);
                double? cx = null;
                double? cy = null;
                if (pointSize >= 104 && cursor + 104 <= body.Length)
                {
                    cx = ReadF64Be(body, cursor + 88);
                    cy = ReadF64Be(body, cursor + 96);
                }

                points.Add(new VectorPoint(x, y, cx, cy));
                cursor += (int)pointSize;
            }

            strokes.Add(points);
            offset += (int)headerSize + (int)count * (int)pointSize;
        }

        return strokes;
    }

    private static void DrawVectorLayer(
        byte[] canvas,
        int canvasW,
        int canvasH,
        List<List<VectorPoint>>? strokes,
        LayerInfo layer)
    {
        if (strokes is null || strokes.Count == 0 || layer.Opacity <= 0)
        {
            return;
        }

        var dx = layer.OffsetX + layer.RenderOffscreenOffsetX;
        var dy = layer.OffsetY + layer.RenderOffscreenOffsetY;
        var alpha = layer.Opacity >= 256 ? (byte)255 : (byte)Math.Clamp(layer.Opacity * 255 / 256, 0, 255);
        foreach (var stroke in strokes)
        {
            if (stroke.Count == 0)
            {
                continue;
            }

            if (stroke.Count == 1)
            {
                Stamp(canvas, canvasW, canvasH, stroke[0].X + dx, stroke[0].Y + dy, alpha);
                continue;
            }

            var prevX = stroke[0].X;
            var prevY = stroke[0].Y;
            for (var i = 0; i < stroke.Count - 1; i++)
            {
                var a = stroke[i];
                var b = stroke[i + 1];
                if (a.ControlX is double cx
                    && a.ControlY is double cy
                    && double.IsFinite(cx)
                    && double.IsFinite(cy)
                    && Math.Abs(cx) < 10000
                    && Math.Abs(cy) < 10000)
                {
                    const int steps = 8;
                    for (var step = 1; step <= steps; step++)
                    {
                        var t = step / (double)steps;
                        var u = 1 - t;
                        var x = u * u * a.X + 2 * u * t * cx + t * t * b.X;
                        var y = u * u * a.Y + 2 * u * t * cy + t * t * b.Y;
                        DrawSegment(canvas, canvasW, canvasH, prevX + dx, prevY + dy, x + dx, y + dy, alpha);
                        prevX = x;
                        prevY = y;
                    }
                }
                else
                {
                    DrawSegment(canvas, canvasW, canvasH, prevX + dx, prevY + dy, b.X + dx, b.Y + dy, alpha);
                    prevX = b.X;
                    prevY = b.Y;
                }
            }
        }
    }

    private static void DrawSegment(
        byte[] canvas,
        int canvasW,
        int canvasH,
        double x0,
        double y0,
        double x1,
        double y1,
        byte alpha)
    {
        var steps = (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)));
        if (steps < 1)
        {
            Stamp(canvas, canvasW, canvasH, x0, y0, alpha);
            return;
        }

        for (var i = 0; i <= steps; i++)
        {
            var t = i / (double)steps;
            Stamp(canvas, canvasW, canvasH, x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, alpha);
        }
    }

    private static void Stamp(byte[] canvas, int canvasW, int canvasH, double x, double y, byte alpha)
    {
        var px = (int)Math.Round(x);
        var py = (int)Math.Round(y);
        for (var oy = 0; oy <= 1; oy++)
        {
            for (var ox = 0; ox <= 1; ox++)
            {
                var cx = px + ox;
                var cy = py + oy;
                if ((uint)cx >= (uint)canvasW || (uint)cy >= (uint)canvasH)
                {
                    continue;
                }

                var di = (cy * canvasW + cx) * 4;
                if (alpha >= 255 || canvas[di + 3] == 0)
                {
                    canvas[di] = 20;
                    canvas[di + 1] = 20;
                    canvas[di + 2] = 20;
                    canvas[di + 3] = alpha;
                    continue;
                }

                var srcA = alpha;
                var dstA = canvas[di + 3];
                var outA = srcA + dstA * (255 - srcA) / 255;
                if (outA == 0)
                {
                    continue;
                }

                canvas[di] = (byte)((20 * srcA + canvas[di] * dstA * (255 - srcA) / 255) / outA);
                canvas[di + 1] = (byte)((20 * srcA + canvas[di + 1] * dstA * (255 - srcA) / 255) / outA);
                canvas[di + 2] = (byte)((20 * srcA + canvas[di + 2] * dstA * (255 - srcA) / 255) / outA);
                canvas[di + 3] = (byte)outA;
            }
        }
    }

    private static double ReadF64Be(byte[] data, int offset) =>
        BitConverter.Int64BitsToDouble((long)ReadU64Be(data, offset));

    private static LayerRaster? DecodeLayerRaster(
        SqliteConnection connection,
        Dictionary<string, byte[]> external,
        long layerMainId)
    {
        using var layerCmd = connection.CreateCommand();
        layerCmd.CommandText = "SELECT LayerRenderMipmap FROM Layer WHERE MainId = $id LIMIT 1;";
        layerCmd.Parameters.AddWithValue("$id", layerMainId);
        var mipmapIdObj = layerCmd.ExecuteScalar();
        if (mipmapIdObj is null || mipmapIdObj is DBNull)
        {
            return null;
        }

        var mipmapId = Convert.ToInt64(mipmapIdObj);
        using var mipCmd = connection.CreateCommand();
        mipCmd.CommandText = "SELECT BaseMipmapInfo FROM Mipmap WHERE MainId = $id LIMIT 1;";
        mipCmd.Parameters.AddWithValue("$id", mipmapId);
        var baseInfoObj = mipCmd.ExecuteScalar();
        if (baseInfoObj is null || baseInfoObj is DBNull)
        {
            return null;
        }

        using var infoCmd = connection.CreateCommand();
        infoCmd.CommandText = "SELECT Offscreen FROM MipmapInfo WHERE MainId = $id LIMIT 1;";
        infoCmd.Parameters.AddWithValue("$id", Convert.ToInt64(baseInfoObj));
        var offObj = infoCmd.ExecuteScalar();
        if (offObj is null || offObj is DBNull)
        {
            return null;
        }

        using var offCmd = connection.CreateCommand();
        offCmd.CommandText = "SELECT Attribute, BlockData FROM Offscreen WHERE MainId = $id LIMIT 1;";
        offCmd.Parameters.AddWithValue("$id", Convert.ToInt64(offObj));
        using var reader = offCmd.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var attr = (byte[])reader.GetValue(0);
        var blockId = reader.IsDBNull(1) ? null : GetExternalKey(reader.GetValue(1));
        var attrs = ParseOffscreenAttributes(attr);
        byte[]? body = null;
        if (blockId is not null)
        {
            external.TryGetValue(blockId, out body);
        }

        var tiles = body is null ? [] : ParseBlocks(body);
        return RasterizeTiles(attrs, tiles);
    }

    private static LayerRaster RasterizeTiles(OffscreenAttributes attrs, List<TileData> tiles)
    {
        var w = attrs.BitmapWidth;
        var h = attrs.BitmapHeight;
        var tw = attrs.TileWidth;
        var th = attrs.TileHeight;
        var gw = attrs.GridWidth;
        var gh = attrs.GridHeight;
        var rgba = new byte[checked(w * h * 4)];
        var byIndex = tiles.ToDictionary(tile => tile.Index);

        for (var ty = 0; ty < gh; ty++)
        {
            for (var tx = 0; tx < gw; tx++)
            {
                var index = ty * gw + tx;
                var ox = tx * tw;
                var oy = ty * th;
                var cw = Math.Min(tw, w - ox);
                var ch = Math.Min(th, h - oy);
                if (!byIndex.TryGetValue(index, out var tile) || tile.Pixels is null)
                {
                    if (attrs.DefaultFill != 0)
                    {
                        var fill = (byte)255;
                        for (var y = 0; y < ch; y++)
                        {
                            for (var x = 0; x < cw; x++)
                            {
                                var di = ((oy + y) * w + (ox + x)) * 4;
                                rgba[di] = fill;
                                rgba[di + 1] = fill;
                                rgba[di + 2] = fill;
                                rgba[di + 3] = fill;
                            }
                        }
                    }

                    continue;
                }

                var raw = tile.Pixels;
                var tileArea = tw * th;
                if (attrs.AlphaChannels == 1 && attrs.BufferChannels == 4 && attrs.TotalChannels == 5)
                {
                    var expected = tileArea * 5;
                    if (raw.Length < expected)
                    {
                        Array.Resize(ref raw, expected);
                    }

                    for (var y = 0; y < ch; y++)
                    {
                        for (var x = 0; x < cw; x++)
                        {
                            var sp = y * tw + x;
                            var a = raw[sp];
                            var bas = tileArea + sp * 4;
                            var b = raw[bas];
                            var g = raw[bas + 1];
                            var r = raw[bas + 2];
                            var di = ((oy + y) * w + (ox + x)) * 4;
                            rgba[di] = r;
                            rgba[di + 1] = g;
                            rgba[di + 2] = b;
                            rgba[di + 3] = a;
                        }
                    }
                }
                else if (attrs.AlphaChannels == 1 && attrs.BufferChannels == 0)
                {
                    for (var y = 0; y < ch; y++)
                    {
                        for (var x = 0; x < cw; x++)
                        {
                            var sp = y * tw + x;
                            var v = sp < raw.Length ? raw[sp] : (byte)(attrs.DefaultFill == 0 ? 0 : 255);
                            var di = ((oy + y) * w + (ox + x)) * 4;
                            rgba[di] = v;
                            rgba[di + 1] = v;
                            rgba[di + 2] = v;
                            rgba[di + 3] = v;
                        }
                    }
                }
                else if (attrs.AlphaChannels == 1 && attrs.BufferChannels == 1)
                {
                    for (var y = 0; y < ch; y++)
                    {
                        for (var x = 0; x < cw; x++)
                        {
                            var sp = y * tw + x;
                            var a = raw[sp];
                            var v = raw[tileArea + sp];
                            var di = ((oy + y) * w + (ox + x)) * 4;
                            rgba[di] = v;
                            rgba[di + 1] = v;
                            rgba[di + 2] = v;
                            rgba[di + 3] = a;
                        }
                    }
                }
                // Unsupported packing: leave transparent.
            }
        }

        return new LayerRaster(w, h, rgba);
    }

    private static List<TileData> ParseBlocks(byte[] body)
    {
        var tiles = new List<TileData>();
        var o = 0;
        while (o + 8 < body.Length)
        {
            var first = ReadU32Be(body, o);
            if (first is 11 or 13)
            {
                break;
            }

            var totalLen = (int)first;
            var end = o + totalLen;
            if (totalLen < 62 || end > body.Length)
            {
                break;
            }

            if (ReadU32Be(body, o + 4) != 19 || !body.AsSpan(o + 8, 38).SequenceEqual(BlockBegin))
            {
                break;
            }

            var p = o + 4 + 4 + 38;
            var tileIndex = (int)ReadU32Be(body, p);
            p += 4;
            var params12 = body.AsSpan(p, 12).ToArray();
            p += 12;
            var present = ReadU32Be(body, p);
            p += 4;
            byte[]? pixels = null;
            if (present == 1)
            {
                var outer = ReadU32Be(body, p);
                p += 4;
                var inner = ReadU32Le(body, p);
                p += 4;
                if (outer != inner + 4 || p + (int)inner > end)
                {
                    throw new InvalidDataException($"Tile {tileIndex} compressed length mismatch.");
                }

                pixels = Inflate(body.AsSpan(p, (int)inner).ToArray());
                p += (int)inner;
            }
            else if (present != 0)
            {
                throw new InvalidDataException($"Tile {tileIndex} has invalid present flag {present}.");
            }

            if (ReadU32Be(body, p) != 17 || !body.AsSpan(p + 4, 34).SequenceEqual(BlockEnd))
            {
                throw new InvalidDataException($"Tile {tileIndex} missing end label.");
            }

            tiles.Add(new TileData(tileIndex, params12, pixels));
            o = end;
        }

        return tiles;
    }

    private static OffscreenAttributes ParseOffscreenAttributes(byte[] attr)
    {
        var o = 0;
        var headerSize = ReadU32Be(attr, o); o += 4;
        var parameterSize = ReadU32Be(attr, o); o += 4;
        var initColorSize = ReadU32Be(attr, o); o += 4;
        var blockSize = ReadU32Be(attr, o); o += 4;
        if (headerSize != 16)
        {
            throw new InvalidDataException("Unexpected Offscreen.Attribute header size.");
        }

        ExpectLabel(attr, ref o, "Parameter");
        var bitmapW = (int)ReadU32Be(attr, o); o += 4;
        var bitmapH = (int)ReadU32Be(attr, o); o += 4;
        var gridW = (int)ReadU32Be(attr, o); o += 4;
        var gridH = (int)ReadU32Be(attr, o); o += 4;
        var packing = new uint[16];
        for (var i = 0; i < 16; i++)
        {
            packing[i] = ReadU32Be(attr, o);
            o += 4;
        }

        ExpectLabel(attr, ref o, "InitColor");
        o += 4; // record size
        var defaultFill = ReadU32Be(attr, o); o += 4;
        o += 4; // unknown
        var initialCount = (int)ReadU32Be(attr, o); o += 4;
        o += 4; // element width
        o += 4 * initialCount;

        ExpectLabel(attr, ref o, "BlockSize");
        // remainder unused for decode

        return new OffscreenAttributes(
            bitmapW,
            bitmapH,
            gridW,
            gridH,
            (int)packing[1],
            (int)packing[2],
            (int)packing[3],
            (int)packing[10],
            (int)packing[11],
            defaultFill);
    }

    private static void ExpectLabel(byte[] data, ref int o, string expected)
    {
        var chars = (int)ReadU32Be(data, o);
        o += 4;
        var labelBytes = data.AsSpan(o, chars * 2);
        o += chars * 2;
        var got = Encoding.BigEndianUnicode.GetString(labelBytes);
        if (got != expected)
        {
            throw new InvalidDataException($"Expected label {expected}, got {got}.");
        }
    }

    private static Dictionary<string, byte[]> ParseExternalBodies(byte[] data)
    {
        var map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var pos = 0;
        while (true)
        {
            pos = IndexOf(data, "CHNKExta"u8, pos);
            if (pos < 0 || pos + 24 > data.Length)
            {
                break;
            }

            var chunkSize = ReadU64Be(data, pos + 8);
            var idLen = (int)ReadU64Be(data, pos + 16);
            var idStart = pos + 24;
            var idEnd = idStart + idLen;
            var bodyEndLong = pos + 16L + (long)chunkSize;
            if (idEnd > data.Length || bodyEndLong > data.Length || bodyEndLong < idEnd)
            {
                break;
            }

            var bodyEnd = (int)bodyEndLong;
            var key = Encoding.ASCII.GetString(data, idStart, idLen);
            var raw = data.AsSpan(idEnd, bodyEnd - idEnd);
            if (raw.Length >= 8)
            {
                var payloadLen = (int)Math.Min(ReadU64Be(raw, 0), (ulong)(raw.Length - 8));
                map[key] = raw.Slice(8, payloadLen).ToArray();
            }

            pos = bodyEnd > pos ? bodyEnd : pos + 8;
        }

        return map;
    }

    private static List<CelTrack> DecodeCelTracks(
        Dictionary<long, TrackInfo> tracks,
        long firstTrackMainId,
        Dictionary<string, byte[]> external,
        Dictionary<long, LayerInfo> layers)
    {
        var uuidToMain = layers.ToDictionary(pair => ToUuidKey(pair.Value.Uuid), pair => pair.Key);
        var result = new List<CelTrack>();
        var tid = firstTrackMainId;
        var guard = 0;
        var seen = new HashSet<long>();
        while (tid != 0 && seen.Add(tid) && guard++ < 10_000)
        {
            if (!tracks.TryGetValue(tid, out var track))
            {
                break;
            }

            if (track.Kind == 2000 && track.MixerExternalId is not null
                && external.TryGetValue(track.MixerExternalId, out var body))
            {
                var mixer = DecodeLengthPrefixedZlib(body);
                var curves = ParseAnimationCurves(mixer);
                var imageCel = curves.FirstOrDefault(curve => curve.Kind == "ImageCelName");
                if (imageCel is not null
                    && track.LayerUuid is not null
                    && uuidToMain.TryGetValue(ToUuidKey(track.LayerUuid), out var layerMain))
                {
                    result.Add(new CelTrack(layerMain, imageCel.Keys));
                }
            }

            tid = track.NextMainId;
        }

        return result;
    }

    private static byte[] DecodeLengthPrefixedZlib(byte[] body)
    {
        if (body.Length < 6)
        {
            throw new InvalidDataException("Mixer body too short.");
        }

        var compressedSize = ReadU32Le(body, 0);
        if (4 + compressedSize > body.Length)
        {
            throw new InvalidDataException("Mixer zlib length exceeds body.");
        }

        return Inflate(body.AsSpan(4, (int)compressedSize).ToArray());
    }

    private static List<AnimCurve> ParseAnimationCurves(byte[] data)
    {
        var (strings, dataStart) = ParseStringTable(data);
        var fcurveIndex = strings.FindIndex(value => value == "FCurve");
        if (fcurveIndex < 0)
        {
            return [];
        }

        var curves = new List<AnimCurve>();
        var start = dataStart;
        while (start <= data.Length - 12)
        {
            var cursor = start;
            if (!TryReadU32Le(data, ref cursor, out var typeId) || typeId != (uint)fcurveIndex
                || !TryReadU32Le(data, ref cursor, out var zero) || zero != 0
                || !TryReadU32Le(data, ref cursor, out var propCount)
                || propCount is < 1 or > 8)
            {
                start++;
                continue;
            }

            string? kind = null;
            string? axis = null;
            var headerOk = true;
            for (var i = 0; i < propCount; i++)
            {
                if (!TryReadU32Le(data, ref cursor, out var pid)
                    || !TryReadU32Le(data, ref cursor, out var vid)
                    || pid >= strings.Count || vid >= strings.Count)
                {
                    headerOk = false;
                    break;
                }

                var prop = strings[(int)pid];
                var val = strings[(int)vid];
                if (prop == "Type" && kind is null) kind = val;
                else if (prop == "Axis" && axis is null) axis = val;
                else if (prop is "Type" or "Axis")
                {
                    headerOk = false;
                    break;
                }
            }

            if (!headerOk || kind is null || !TryReadU32Le(data, ref cursor, out var fieldCount))
            {
                start++;
                continue;
            }

            try
            {
                float[]? frames = null;
                float[]? values = null;
                string[]? tags = null;
                for (var i = 0; i < fieldCount; i++)
                {
                    if (!TryReadU32Le(data, ref cursor, out var fid)
                        || !TryReadU32Le(data, ref cursor, out var tid)
                        || !TryReadU32Le(data, ref cursor, out var count)
                        || fid >= strings.Count || tid >= strings.Count)
                    {
                        throw new InvalidDataException("Truncated FCurve field.");
                    }

                    var field = strings[(int)fid];
                    var fieldType = strings[(int)tid];
                    var n = (int)count;
                    if (fieldType == "Single[]" && field is "Frame" or "Value" or "LeftSlope" or "RightSlope")
                    {
                        var arr = new float[n];
                        for (var k = 0; k < n; k++)
                        {
                            arr[k] = BitConverter.ToSingle(data, cursor);
                            cursor += 4;
                        }

                        if (field == "Frame") frames = arr;
                        else if (field == "Value") values = arr;
                    }
                    else if (fieldType == "String[]" && field is "Tag" or "Interp")
                    {
                        var arr = new string[n];
                        for (var k = 0; k < n; k++)
                        {
                            if (!TryReadU32Le(data, ref cursor, out var sid) || sid >= strings.Count)
                            {
                                throw new InvalidDataException("Bad string id in FCurve.");
                            }

                            arr[k] = strings[(int)sid];
                        }

                        if (field == "Tag") tags = arr;
                    }
                    else if (fieldType == "Byte[]")
                    {
                        cursor += n;
                    }
                    else if (fieldType is "Single[]" or "String[]" or "Int32[]")
                    {
                        cursor += 4 * n;
                    }
                    else if (fieldType == "Float2[]") cursor += 8 * n;
                    else if (fieldType == "Float3[]") cursor += 12 * n;
                    else if (fieldType == "Quat[]") cursor += 16 * n;
                    else if (fieldType == "Matrix44[]") cursor += 64 * n;
                    else
                    {
                        throw new InvalidDataException($"Unsupported FCurve field type {fieldType}.");
                    }

                    if (!TryReadU32Le(data, ref cursor, out var t1)
                        || !TryReadU32Le(data, ref cursor, out var t2)
                        || t1 != 0 || t2 != 0)
                    {
                        throw new InvalidDataException("FCurve field terminator missing.");
                    }
                }

                if (frames is null || values is null || frames.Length != values.Length)
                {
                    start++;
                    continue;
                }

                var keys = new List<CelKey>(frames.Length);
                for (var i = 0; i < frames.Length; i++)
                {
                    keys.Add(new CelKey(frames[i], values[i], tags is null ? null : tags[i]));
                }

                curves.Add(new AnimCurve(kind, keys));
                start = cursor;
            }
            catch
            {
                start++;
            }
        }

        return curves;
    }

    private static (List<string> Strings, int DataStart) ParseStringTable(byte[] data)
    {
        if (data.Length < 20
            || !(data.AsSpan(0, 12).SequenceEqual("cmt 0100binc"u8)
                 || data.AsSpan(0, 12).SequenceEqual("cmt 0110binc"u8)))
        {
            throw new InvalidDataException("Unsupported animation mixer signature.");
        }

        var cursor = 16;
        var count = (int)ReadU32Le(data, cursor);
        cursor += 4;
        var strings = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var length = data[cursor++];
            strings.Add(Utf8.GetString(data, cursor, length));
            cursor += length;
        }

        return (strings, cursor);
    }

    private static TimelineInfo? ReadTimeline(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT TimeLineName, FrameRate, StartFrame, EndFrame, FirstTrack
            FROM TimeLine
            ORDER BY _PW_ID
            LIMIT 1;
            """;
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var name = reader.IsDBNull(0) ? null : reader.GetString(0);
        var fps = reader.IsDBNull(1) ? 24.0 : Convert.ToDouble(reader.GetValue(1));
        var start = reader.IsDBNull(2) ? 0.0 : Convert.ToDouble(reader.GetValue(2));
        var end = reader.IsDBNull(3) ? start : Convert.ToDouble(reader.GetValue(3));
        var first = reader.IsDBNull(4) ? 0L : Convert.ToInt64(reader.GetValue(4));
        if (fps <= 0) fps = 24;
        return new TimelineInfo(name, fps, start, end, first);
    }

    private static CanvasInfo? ReadCanvas(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT CanvasWidth, CanvasHeight, CanvasRootFolder
            FROM Canvas
            ORDER BY _PW_ID
            LIMIT 1;
            """;
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var width = (int)Math.Round(Convert.ToDouble(reader.GetValue(0)));
        var height = (int)Math.Round(Convert.ToDouble(reader.GetValue(1)));
        var root = Convert.ToInt64(reader.GetValue(2));
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        return new CanvasInfo(width, height, root);
    }

    private static Dictionary<long, LayerInfo> ReadLayers(SqliteConnection connection)
    {
        var map = new Dictionary<long, LayerInfo>();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT MainId, LayerName, LayerType, LayerFolder, LayerVisibility, LayerOpacity,
                   LayerNextIndex, LayerFirstChildIndex, LayerUuid, AnimationFolder, SpecialRenderType,
                   LayerOffsetX, LayerOffsetY, LayerRenderOffscrOffsetX, LayerRenderOffscrOffsetY
            FROM Layer;
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var mainId = Convert.ToInt64(reader.GetValue(0));
            var name = reader.IsDBNull(1) ? string.Empty : Convert.ToString(reader.GetValue(1)) ?? string.Empty;
            var type = reader.IsDBNull(2) ? 0 : Convert.ToInt32(reader.GetValue(2));
            var folder = reader.IsDBNull(3) ? 0 : Convert.ToInt32(reader.GetValue(3));
            var vis = reader.IsDBNull(4) ? 0 : Convert.ToInt32(reader.GetValue(4));
            var opacity = reader.IsDBNull(5) ? 256 : Convert.ToInt32(reader.GetValue(5));
            var next = reader.IsDBNull(6) ? 0L : Convert.ToInt64(reader.GetValue(6));
            var first = reader.IsDBNull(7) ? 0L : Convert.ToInt64(reader.GetValue(7));
            var uuid = reader.IsDBNull(8) ? Array.Empty<byte>() : GetBytes(reader.GetValue(8));
            var animFolder = reader.IsDBNull(9) ? 0 : Convert.ToInt32(reader.GetValue(9));
            int? special = reader.IsDBNull(10) ? null : Convert.ToInt32(reader.GetValue(10));
            var ox = reader.IsDBNull(11) ? 0 : Convert.ToInt32(reader.GetValue(11));
            var oy = reader.IsDBNull(12) ? 0 : Convert.ToInt32(reader.GetValue(12));
            var rox = reader.IsDBNull(13) ? 0 : Convert.ToInt32(reader.GetValue(13));
            var roy = reader.IsDBNull(14) ? 0 : Convert.ToInt32(reader.GetValue(14));
            map[mainId] = new LayerInfo(
                mainId,
                name,
                type,
                folder != 0,
                vis,
                opacity,
                next,
                first,
                uuid,
                animFolder,
                special,
                ox,
                oy,
                rox,
                roy);
        }

        return map;
    }

    private static Dictionary<long, TrackInfo> ReadTracks(SqliteConnection connection)
    {
        var map = new Dictionary<long, TrackInfo>();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT MainId, TrackNextIndex, TrackActionMixer, TrackKind, LayerUuidWithTrack
            FROM Track;
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var mainId = Convert.ToInt64(reader.GetValue(0));
            var next = reader.IsDBNull(1) ? 0L : Convert.ToInt64(reader.GetValue(1));
            var mixer = reader.IsDBNull(2) ? null : GetExternalKey(reader.GetValue(2));
            var kind = reader.IsDBNull(3) ? 0 : Convert.ToInt32(reader.GetValue(3));
            var layerUuid = reader.IsDBNull(4) ? null : GetBytes(reader.GetValue(4));
            map[mainId] = new TrackInfo(mainId, next, mixer, kind, layerUuid);
        }

        return map;
    }

    private static bool TryOpenSqlite(byte[] fileBytes, out string dbPath)
    {
        dbPath = string.Empty;
        var magic = Encoding.ASCII.GetBytes("SQLite format 3");
        var offset = IndexOf(fileBytes, magic);
        if (offset < 0 || offset + 32 >= fileBytes.Length)
        {
            return false;
        }

        var pageSizeRaw = ReadU16Be(fileBytes, offset + 16);
        var pageSize = pageSizeRaw == 1 ? 65536 : pageSizeRaw;
        if (pageSize is < 512 or > 65536)
        {
            return false;
        }

        var pageCount = ReadU32Be(fileBytes, offset + 28);
        var dbLengthLong = (long)pageSize * pageCount;
        if (dbLengthLong <= 0 || offset + dbLengthLong > fileBytes.Length || dbLengthLong > int.MaxValue)
        {
            return false;
        }

        dbPath = Path.Combine(Path.GetTempPath(), $"cutlab-clip-anim-{Guid.NewGuid():N}.sqlite");
        File.WriteAllBytes(dbPath, fileBytes.AsSpan(offset, (int)dbLengthLong).ToArray());
        return true;
    }

    private static string GetAnimationCacheDirectory(string cacheRoot, string clipPath)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(clipPath)))).ToLowerInvariant();
        return Path.Combine(cacheRoot, "anim-frames", hash);
    }

    private static byte[] Inflate(byte[] compressed)
    {
        using var input = new MemoryStream(compressed);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        return output.ToArray();
    }

    private static byte[] GetBytes(object value) => value switch
    {
        byte[] bytes => bytes,
        string text => Encoding.UTF8.GetBytes(text),
        _ => Encoding.UTF8.GetBytes(Convert.ToString(value) ?? string.Empty)
    };

    private static string? GetExternalKey(object value) => value switch
    {
        byte[] bytes => Encoding.ASCII.GetString(bytes),
        string text => text,
        _ => Convert.ToString(value)
    };

    private static string ToUuidKey(byte[] uuid)
    {
        if (uuid.Length == 16 && !LooksLikeHexText(uuid))
        {
            return Convert.ToHexString(uuid).ToLowerInvariant();
        }

        var text = Encoding.ASCII.GetString(uuid);
        var hex = new string(text.Where(Uri.IsHexDigit).ToArray());
        return hex.Length == 32 ? hex.ToLowerInvariant() : Convert.ToHexString(uuid).ToLowerInvariant();
    }

    private static bool LooksLikeHexText(byte[] bytes)
    {
        foreach (var b in bytes)
        {
            if (b is (>= (byte)'0' and <= (byte)'9')
                or (>= (byte)'a' and <= (byte)'f')
                or (>= (byte)'A' and <= (byte)'F')
                or (byte)'-')
            {
                continue;
            }

            return false;
        }

        return true;
    }

    private static bool StartsWith(byte[] data, ReadOnlySpan<byte> prefix) =>
        data.Length >= prefix.Length && data.AsSpan(0, prefix.Length).SequenceEqual(prefix);

    private static int IndexOf(byte[] haystack, ReadOnlySpan<byte> needle, int start = 0)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length)
        {
            return -1;
        }

        var span = haystack.AsSpan(start);
        var index = span.IndexOf(needle);
        return index < 0 ? -1 : start + index;
    }

    private static ushort ReadU16Be(byte[] data, int offset) =>
        (ushort)((data[offset] << 8) | data[offset + 1]);

    private static uint ReadU32Be(byte[] data, int offset) =>
        ((uint)data[offset] << 24)
        | ((uint)data[offset + 1] << 16)
        | ((uint)data[offset + 2] << 8)
        | data[offset + 3];

    private static uint ReadU32Be(ReadOnlySpan<byte> data, int offset) =>
        ((uint)data[offset] << 24)
        | ((uint)data[offset + 1] << 16)
        | ((uint)data[offset + 2] << 8)
        | data[offset + 3];

    private static ulong ReadU64Be(byte[] data, int offset) =>
        ((ulong)ReadU32Be(data, offset) << 32) | ReadU32Be(data, offset + 4);

    private static ulong ReadU64Be(ReadOnlySpan<byte> data, int offset) =>
        ((ulong)ReadU32Be(data, offset) << 32) | ReadU32Be(data, offset + 4);

    private static uint ReadU32Le(byte[] data, int offset) =>
        (uint)(data[offset]
               | (data[offset + 1] << 8)
               | (data[offset + 2] << 16)
               | (data[offset + 3] << 24));

    private static bool TryReadU32Le(byte[] data, ref int cursor, out uint value)
    {
        if (cursor + 4 > data.Length)
        {
            value = 0;
            return false;
        }

        value = ReadU32Le(data, cursor);
        cursor += 4;
        return true;
    }

    internal sealed record TimelineHint(string? Name, double FrameRate, double StartFrame, double EndFrame);

    private sealed record TimelineInfo(string? Name, double FrameRate, double StartFrame, double EndFrame, long FirstTrackMainId);

    private sealed record CanvasInfo(int Width, int Height, long RootFolderMainId);

    private sealed record LayerInfo(
        long MainId,
        string Name,
        int LayerType,
        bool IsFolder,
        int Visibility,
        int Opacity,
        long NextMainId,
        long FirstChildMainId,
        byte[] Uuid,
        int AnimationFolder,
        int? SpecialRenderType,
        int OffsetX,
        int OffsetY,
        int RenderOffscreenOffsetX,
        int RenderOffscreenOffsetY);

    private sealed record TrackInfo(
        long MainId,
        long NextMainId,
        string? MixerExternalId,
        int Kind,
        byte[]? LayerUuid);

    private sealed record CelTrack(long LayerMainId, IReadOnlyList<CelKey> Keys);

    private readonly record struct CelKey(float Time60Hz, float Value, string? Tag);

    private sealed record AnimCurve(string Kind, List<CelKey> Keys);

    private sealed record OffscreenAttributes(
        int BitmapWidth,
        int BitmapHeight,
        int GridWidth,
        int GridHeight,
        int AlphaChannels,
        int BufferChannels,
        int TotalChannels,
        int TileWidth,
        int TileHeight,
        uint DefaultFill);

    private sealed record TileData(int Index, byte[] Parameters, byte[]? Pixels);

    private sealed record LayerRaster(int Width, int Height, byte[] Rgba);

    private readonly record struct VectorPoint(double X, double Y, double? ControlX, double? ControlY);
}
