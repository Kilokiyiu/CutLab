using CutLab.Infrastructure.Clip;

namespace CutLab.Application.Tests;

public class ClipAnimationDecoderTests
{
    public static IEnumerable<object[]> SampleClipPaths()
    {
        var roots = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "TestData", "clips"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "TestData", "clips"),
            @"C:\Users\27522\.grokbot\cutlab-clip-samples",
            "/workspace/cutlab-clip-samples",
        };

        foreach (var root in roots.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(root, "*.clip"))
            {
                yield return [file];
            }
        }
    }

    [Theory]
    [MemberData(nameof(SampleClipPaths))]
    public void EnsureAnimationPlayback_ShouldExportDifferingFrames_WhenClipHasCelTracks(string clipPath)
    {
        if (!File.Exists(clipPath))
        {
            return;
        }

        var evidenceRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".grokbot",
            "cutlab-csharp-render");
        Directory.CreateDirectory(evidenceRoot);

        var cache = Path.Combine(Path.GetTempPath(), "cutlab-clip-anim-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cache);
        try
        {
            var reader = new ClipStudioClipReader(cache);
            var info = reader.TryRead(clipPath);
            Assert.NotNull(info);

            if (info!.HasInternalAnimation != true)
            {
                Assert.False(string.IsNullOrWhiteSpace(info.Notes));
                return;
            }

            var playback = reader.EnsureAnimationPlayback(clipPath);
            Assert.NotNull(playback);
            Assert.True(playback!.FramePaths.Count >= 2, "expected multiple animation frames");
            Assert.True(playback.FrameRate > 0);

            var stem = Path.GetFileNameWithoutExtension(clipPath);
            var dest = Path.Combine(evidenceRoot, stem);
            Directory.CreateDirectory(dest);
            File.WriteAllText(
                Path.Combine(dest, "summary.txt"),
                $"clip={clipPath}\nframes={playback.FramePaths.Count}\nfps={playback.FrameRate}\nstart={playback.StartFrame}\nend={playback.EndFrame}\nnotes={playback.Notes}\n");

            var first = File.ReadAllBytes(playback.FramePaths[0]);
            var foundDiff = false;
            var copyCount = Math.Min(12, playback.FramePaths.Count);
            for (var i = 0; i < playback.FramePaths.Count; i++)
            {
                var bytes = File.ReadAllBytes(playback.FramePaths[i]);
                if (!first.SequenceEqual(bytes))
                {
                    foundDiff = true;
                }

                if (i < copyCount)
                {
                    File.Copy(
                        playback.FramePaths[i],
                        Path.Combine(dest, $"f{playback.StartFrame + i:D4}.png"),
                        overwrite: true);
                }
            }

            Assert.True(foundDiff, "expected at least one later frame to differ from the first");
        }
        finally
        {
            try { Directory.Delete(cache, recursive: true); } catch { /* ignore */ }
        }
    }
}
