using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using CustomYouTubeDownloader;

// Compile with CaptionWorker.cs, DownloadWorker.cs and System.Web.Extensions.dll.
internal static class CaptionSelectionTests
{
    private const string Cue = "1\r\n00:00:00,000 --> 00:00:01,000\r\n";
    private const string Url = "https://www.youtube.com/watch?v=abcdefghijk";

    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--media")
            return CheckPlayback(Path.GetFullPath(args[1]));
        if (args.Length != 0)
            return RunCaptionFixture(args);

        string directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
            "cyd-caption-tests-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            File.Copy(Assembly.GetExecutingAssembly().Location, Path.Combine(directory, "yt-dlp.exe"));
            File.WriteAllBytes(Path.Combine(directory, "node.exe"), new byte[0]);
            string video = Path.Combine(directory, "episode.mkv");
            File.WriteAllText(video, "video fixture");
            string french = Path.ChangeExtension(video, ".fr.srt");
            string english = Path.ChangeExtension(video, ".en.srt");
            string requests = Path.Combine(directory, "requests.txt");
            string metadata = Path.Combine(directory, "metadata.json");
            File.WriteAllText(metadata,
                "{\"language\":\"fr\",\"subtitles\":{\"fr\":{},\"en\":{}},\"automatic_captions\":{\"en-orig\":{}}}");
            var result = Captions(directory, video, CaptionMode.OriginalAndEnglish);
            Require(!result.MissingRequested && result.Count == 2 && File.Exists(french) && File.Exists(english),
                "The French creator captions and English subtitles should both be saved.");

            File.WriteAllText(french, Cue + "Custom French captions.");
            File.Delete(english);
            File.Delete(requests);
            result = Captions(directory, video, CaptionMode.OriginalAndEnglish);
            Require(!result.MissingRequested && result.Count == 2 && File.ReadAllText(requests).Trim() == "en" &&
                File.ReadAllText(french) == Cue + "Custom French captions.",
                "Reusing the original subtitles should fetch only the missing English track.");

            File.Delete(requests);
            File.WriteAllText(metadata, "{\"subtitles\":{},\"automatic_captions\":{\"fr-orig\":{}}}");
            result = Captions(directory, video, CaptionMode.Original);
            Require(!result.MissingRequested && result.Count == 1 && !File.Exists(requests),
                "An original-language auto track should identify the existing file when language is absent.");

            File.WriteAllText(metadata, "{\"language\":\"und\",\"subtitles\":{},\"automatic_captions\":{\"fr-orig\":{}}}");
            result = Captions(directory, video, CaptionMode.Original);
            Require(!result.MissingRequested && result.Count == 1 && !File.Exists(requests),
                "An undetermined audio language should use the original-track marker.");

            File.Delete(french);
            File.WriteAllText(metadata, "{\"language\":\"fr\",\"subtitles\":{},\"automatic_captions\":{\"en-orig\":{}}}");
            result = Captions(directory, video, CaptionMode.Original);
            Require(result.MissingRequested && result.Count == 0 && !File.Exists(requests),
                "A different language should not count as the requested original subtitle.");
            CheckSourceCaptions(directory, video, english, metadata);
            CheckLocalTranslation(directory);
            Console.WriteLine("Caption selection, translation source, model and transcript recovery checks passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        finally
        {
            string whisper = Path.Combine(directory, "whisper");
            if (Directory.Exists(whisper))
            {
                foreach (string file in Directory.GetFiles(whisper)) File.Delete(file);
                Directory.Delete(whisper);
            }
            foreach (string file in Directory.GetFiles(directory))
                File.Delete(file);
            Directory.Delete(directory);
        }
    }

    private static void CheckSourceCaptions(string directory, string video, string english, string metadata)
    {
        File.Delete(english);
        File.WriteAllText(metadata, "{\"language\":\"vi\",\"subtitles\":{\"en\":{},\"en-GB\":{}},\"automatic_captions\":{\"en\":{},\"vi-orig\":{}}}");
        File.WriteAllText(Path.Combine(directory, "skip-manual-en"), "");
        var result = Captions(directory, video, CaptionMode.English);
        Require(!result.MissingRequested && File.ReadAllText(english) == Cue + "en",
            "A broken manual en track should fall back to the automatic English track.");
        File.Delete(english);
        File.WriteAllText(metadata, "{\"language\":\"vi\",\"subtitles\":{\"en\":{},\"en-GB\":{}},\"automatic_captions\":{}}");
        result = Captions(directory, video, CaptionMode.English);
        Require(!result.MissingRequested && File.ReadAllText(english) == Cue + "en-GB",
            "A valid regional subtitle should be published as the English SRT.");
        File.Delete(Path.Combine(directory, "skip-manual-en"));
        File.Delete(english);
        File.Delete(Path.Combine(directory, "requests.txt"));
        File.WriteAllText(Path.Combine(directory, "rate-limit"), "");
        result = Captions(directory, video, CaptionMode.English);
        Require(result.MissingRequested && result.Message.Contains("HTTP 429") &&
            File.ReadAllLines(Path.Combine(directory, "requests.txt")).Length == 1,
            "A rate-limited caption request should be reported without retrying each English variant.");
        File.Delete(Path.Combine(directory, "rate-limit"));
    }

    private static int CheckPlayback(string tools)
    {
        string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "cyd-playback-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            foreach (string ext in new[] { "mkv", "mp4" })
            {
                string video = Path.Combine(folder, "test." + ext);
                string english = Path.ChangeExtension(video, ".en.srt");
                string vietnamese = Path.ChangeExtension(video, ".vi.srt");
                File.WriteAllText(vietnamese, Cue + "Original captions.\n", new UTF8Encoding(false));
                File.WriteAllText(english, Cue + "Turn right at the bridge.\n", new UTF8Encoding(false));
                var make = CaptionWorker.RunProcess(PlatformTools.Find(tools, "ffmpeg"), new[] {
                    "-v", "error", "-nostdin", "-y", "-f", "lavfi", "-i", "color=s=96x64:r=10:d=1",
                    "-f", "lavfi", "-i", "sine=frequency=440:duration=1", "-f", "lavfi", "-i", "sine=frequency=220:duration=1",
                    "-i", vietnamese, "-map", "0:v", "-map", "1:a", "-map", "2:a", "-map", "3:s", "-c:v", "mpeg4", "-c:a", "aac",
                    "-c:s", ext == "mp4" ? "mov_text" : "srt", "-metadata:s:a:0", "language=vie", "-metadata:s:a:1", "language=eng",
                    "-metadata:s:s:0", "language=vie", "-disposition:s:0", "default", video }, folder, CancellationToken.None, null);
                Require(make.ExitCode == 0, "Could not create the " + ext + " test input.");
                string before = PacketHashes(tools, video);
                var result = CaptionWorker.RunAsync(tools, null, video, CaptionMode.English, null, CancellationToken.None, true).Result;
                Require(!result.MissingRequested && result.Count == 1, ext + " embedding failed. " + result.Message);
                CheckTracks(tools, video, before, "Turn right at the bridge.");
                DateTime written = File.GetLastWriteTimeUtc(video);
                result = CaptionWorker.RunAsync(tools, null, video, CaptionMode.English, null, CancellationToken.None, true).Result;
                Require(!result.MissingRequested && File.GetLastWriteTimeUtc(video) == written, "Repeat should reuse the embedded " + ext + " track.");
                File.WriteAllText(english, Cue + "Turn left at the bridge.\n", new UTF8Encoding(false));
                using (var cts = new CancellationTokenSource())
                {
                    bool cancelled = false;
                    try { CaptionWorker.RunAsync(tools, null, video, CaptionMode.English, _ => cts.Cancel(), cts.Token, true).GetAwaiter().GetResult(); }
                    catch (OperationCanceledException) { cancelled = true; }
                    Require(cancelled && File.GetLastWriteTimeUtc(video) == written, "Cancellation changed the " + ext + " file.");
                }
                result = CaptionWorker.RunAsync(tools, null, video, CaptionMode.English, null, CancellationToken.None, true).Result;
                Require(!result.MissingRequested, "Could not embed edited " + ext + " captions. " + result.Message);
                CheckTracks(tools, video, before, "Turn left at the bridge.");
            }
            string bad = Path.Combine(folder, "damaged.mkv");
            File.WriteAllText(bad, "sample");
            File.WriteAllText(Path.ChangeExtension(bad, ".en.srt"), Cue + "External subtitles.");
            var fallback = CaptionWorker.RunAsync(tools, null, bad, CaptionMode.English, null, CancellationToken.None, true).Result;
            Require(fallback.Count == 1 && fallback.MissingRequested && fallback.Message.Contains("beside the video") &&
                File.ReadAllText(bad) == "sample", "Embedding failure should preserve the video and report the saved SRT.");
            Console.WriteLine("Embedded MP4/MKV captions, player defaults, stream preservation, edits, cancellation and repeat checks passed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            foreach (string path in Directory.GetFiles(folder)) File.Delete(path);
            Directory.Delete(folder);
        }
    }

    private static string PacketHashes(string tools, string video)
    {
        var result = CaptionWorker.RunProcess(PlatformTools.Find(tools, "ffmpeg"), new[] {
            "-nostdin", "-v", "error", "-i", video, "-map", "0:v", "-map", "0:a", "-c", "copy",
            "-f", "streamhash", "-hash", "sha256", "-" }, Path.GetDirectoryName(video), CancellationToken.None, null);
        string[] hashes = result.Readout.Split('\n').Where(line => line.Length > 0 && char.IsDigit(line[0])).ToArray();
        Require(result.ExitCode == 0 && hashes.Length == 3,
            "Could not fingerprint video and both audio streams.");
        return String.Join("\n", hashes);
    }

    private static void CheckTracks(string tools, string video, string before, string text)
    {
        Require(PacketHashes(tools, video) == before, "A video or audio stream changed.");
        var subs = CaptionWorker.RunProcess(PlatformTools.Find(tools, "ffprobe"), new[] {
            "-v", "error", "-select_streams", "s", "-show_entries", "stream_tags=language:stream_disposition=default",
            "-of", "compact=p=0", video }, Path.GetDirectoryName(video), CancellationToken.None, null);
        string[] rows = subs.Readout.Trim().Split('\n');
        Require(subs.ExitCode == 0 && rows.Length == 2 && rows[0].Contains("language=vie") &&
            rows[0].Contains("default=0") && rows[1].Contains("language=eng") && rows[1].Contains("default=1"),
            "Wrong subtitle count, languages or defaults: " + subs.Readout);
        var extract = CaptionWorker.RunProcess(PlatformTools.Find(tools, "ffmpeg"), new[] {
            "-v", "error", "-nostdin", "-i", video, "-map", "0:s:1", "-f", "srt", "-" },
            Path.GetDirectoryName(video), CancellationToken.None, null);
        Require(extract.ExitCode == 0 && extract.Readout.Contains(text), "Saved video contains the wrong English subtitle text.");
    }

    private static void CheckLocalTranslation(string directory)
    {
        string executable = Assembly.GetExecutingAssembly().Location;
        string whisper = Directory.CreateDirectory(Path.Combine(directory, "whisper")).FullName;
        File.Copy(executable, Path.Combine(directory, "ffprobe.exe"));
        File.Copy(executable, Path.Combine(directory, "ffmpeg.exe"));
        File.Copy(executable, Path.Combine(whisper, "whisper-cli.exe"));
        string baseModel = Path.Combine(whisper, "ggml-base.bin");
        string enhancedModel = Path.Combine(whisper, "ggml-medium-q5_0.bin");
        File.WriteAllText(baseModel, "base");
        File.WriteAllText(enhancedModel, "medium");
        string video = Path.Combine(directory, "multitrack.mkv");
        string english = Path.ChangeExtension(video, ".en.srt");
        File.WriteAllText(video, "video");
        string tracks = "{\"streams\":[" +
            "{\"index\":1,\"codec_type\":\"audio\",\"tags\":{\"language\":\"eng\",\"title\":\"Director commentary\"},\"disposition\":{\"default\":1}}," +
            "{\"index\":2,\"codec_type\":\"audio\",\"tags\":{\"language\":\"fre\"},\"disposition\":{\"original\":1}}," +
            "{\"index\":3,\"codec_type\":\"subtitle\",\"codec_name\":\"subrip\",\"tags\":{\"language\":\"eng\"},\"disposition\":{\"forced\":1}}";
        File.WriteAllText(Path.Combine(directory, "streams.json"), tracks +
            ",{\"index\":4,\"codec_type\":\"subtitle\",\"codec_name\":\"mov_text\",\"tags\":{\"language\":\"eng\"}}]}");
        var result = CaptionWorker.RunAsync(directory, null, video, CaptionMode.English, null, CancellationToken.None).Result;
        Require(!result.MissingRequested && File.ReadAllText(english).Contains("Embedded track 0:4"),
            "Full English subtitles should be used ahead of forced signs or synthetic translation.");
        string previous = File.ReadAllText(english);
        result = CaptionWorker.RetranslateEnglishAsync(directory, video, null, CancellationToken.None).GetAwaiter().GetResult();
        string[] backups = Directory.GetFiles(directory, "multitrack.en.previous-*.srt");
        string args = File.ReadAllText(Path.Combine(whisper, "last-args.txt"));
        Require(result.Count == 1 && backups.Length == 1 && File.ReadAllText(backups[0]) == previous &&
            File.ReadAllText(english).Contains("Translated dialogue") && args.Contains(enhancedModel) && args.Contains("--language fr") &&
            File.ReadAllText(Path.Combine(directory, "audio-map.txt")) == "0:2",
            "Retranslation must choose original speech, give the decoder the source language, and preserve the previous text.");
        File.Delete(enhancedModel);
        bool conflict = false;
        try
        {
            CaptionWorker.RetranslateEnglishAsync(directory, video, update =>
            {
                if (update.Message.StartsWith("Translating dialogue")) File.WriteAllText(english, Cue + "External edit.");
            }, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (IOException) { conflict = true; }
        Require(conflict && File.ReadAllText(english) == Cue + "External edit." &&
            File.ReadAllText(Path.Combine(whisper, "last-args.txt")).Contains(baseModel) &&
            Directory.GetFiles(directory, "multitrack.en.previous-*.srt").Length == 1,
            "A legacy model should work and concurrently edited captions should be preserved.");
        File.WriteAllText(enhancedModel, "medium");
        File.Delete(english);
        File.WriteAllText(Path.Combine(directory, "streams.json"), tracks + "]}");
        File.WriteAllText(Path.Combine(directory, "metadata.json"),
            "{\"language\":\"fr\",\"subtitles\":{},\"automatic_captions\":{\"en\":{},\"fr-orig\":{}}}");
        result = Captions(directory, video, CaptionMode.English);
        Require(!result.MissingRequested && File.ReadAllText(english).Contains("Translated dialogue"),
            "Prefer the quality model over a second-hand machine translation.");
        File.Delete(english);
        File.WriteAllText(Path.Combine(whisper, "fail"), "");
        result = Captions(directory, video, CaptionMode.English);
        Require(!result.MissingRequested && File.ReadAllText(english) == Cue + "en",
            "The available machine caption track should still work if offline translation fails.");
        bool failed = false;
        try { CaptionWorker.RetranslateEnglishAsync(directory, video, null, CancellationToken.None).GetAwaiter().GetResult(); }
        catch (InvalidOperationException) { failed = true; }
        Require(failed && File.ReadAllText(english) == Cue + "en", "A failed update must leave the active transcript intact.");
        File.Delete(Path.Combine(whisper, "fail"));
        result = CaptionWorker.RetranslateEnglishAsync(directory, video, null, CancellationToken.None, "es").GetAwaiter().GetResult();
        Require(!result.MissingRequested && CaptionWorker.SourceLanguageCodes.Contains("es") &&
            File.ReadAllText(Path.Combine(whisper, "last-args.txt")).Contains("--language es"),
            "A language chosen by the user should override the container tag.");
        File.Delete(english);
        File.WriteAllText(Path.Combine(directory, "streams.json"), "{\"streams\":[{\"index\":1,\"codec_type\":\"audio\",\"tags\":{\"language\":\"eng\"}}]}");
        File.WriteAllText(Path.Combine(directory, "metadata.json"), "{\"language\":\"vi\",\"subtitles\":{},\"automatic_captions\":{}}");
        result = Captions(directory, video, CaptionMode.English);
        Require(!result.MissingRequested && File.ReadAllText(Path.Combine(whisper, "last-args.txt")).Contains("--language auto"),
            "A misleading English container label on Vietnamese dialogue should allow language detection.");
    }

    private static CaptionResult Captions(string directory, string video, CaptionMode mode)
    {
        return CaptionWorker.RunAsync(directory, Url, video, mode, null, CancellationToken.None)
            .GetAwaiter().GetResult();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    // The worker launches this test executable as its local yt-dlp fixture.
    private static int RunCaptionFixture(string[] args)
    {
        string directory = AppDomain.CurrentDomain.BaseDirectory;
        string program = Path.GetFileNameWithoutExtension(Assembly.GetExecutingAssembly().Location);
        if (program == "ffprobe") { Console.WriteLine(File.ReadAllText(Path.Combine(directory, "streams.json"))); return 0; }
        if (program == "ffmpeg")
        {
            string map = args[Array.IndexOf(args, "-map") + 1];
            if (args.Last().EndsWith(".srt")) File.WriteAllText(args.Last(), Cue + "Embedded track " + map);
            else
            {
                File.WriteAllBytes(args.Last(), new byte[128]);
                File.WriteAllText(Path.Combine(directory, "audio-map.txt"), map);
            }
            return 0;
        }
        if (program == "whisper-cli")
        {
            if (File.Exists(Path.Combine(directory, "fail"))) return 1;
            File.WriteAllText(Path.Combine(directory, "last-args.txt"), String.Join(" ", args));
            File.WriteAllText(args[Array.IndexOf(args, "--output-file") + 1] + ".srt", Cue + "Translated dialogue.");
            return 0;
        }
        if (args.Contains("--print"))
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.WriteLine(File.ReadAllText(Path.Combine(directory, "metadata.json")));
            return 0;
        }
        int index = Array.IndexOf(args, "--sub-langs");
        if (index == -1)
            return 1;
        string tags = args[index + 1];
        File.AppendAllText(Path.Combine(directory, "requests.txt"), tags + Environment.NewLine);
        if (File.Exists(Path.Combine(directory, "rate-limit")))
        {
            Console.Error.WriteLine("Unable to download subtitles: HTTP Error 429: Too Many Requests");
            return 1;
        }
        foreach (string tag in tags.Split(','))
        {
            if (tag == "en" && File.Exists(Path.Combine(directory, "skip-manual-en")) && !args.Contains("--no-write-subs")) continue;
            File.WriteAllText("caption." + tag + ".srt", Cue + tag);
        }
        return 0;
    }
}
