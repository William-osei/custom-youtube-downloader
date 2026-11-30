using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CustomYouTubeDownloader
{
    internal sealed class DownloadProgress
    {
        public string Message;
        public double? Percent;
    }

    internal sealed class DownloadResult
    {
        public string FilePath;
        public string SourceAudioNote;
    }

    internal static class DownloadWorker
    {
        private const string FileMarker = "CYD_FILE:";
        private const string TracksMarker = "CYD_TRACKS:";
        private const string ProgressMarker = "CYD_PROGRESS:";
        private const string ProcessingMarker = "CYD_PROCESSING:";
        private static readonly Regex VideoIdPattern =
            new Regex(@"\A[A-Za-z0-9_-]{11}\z", RegexOptions.CultureInvariant);

        public static string NormalizeVideoUrl(string text)
        {
            const string error = "Paste a link to one YouTube video, Short, or replay.";
            text = (text ?? "").Trim();
            if (text.IndexOf("://", StringComparison.Ordinal) < 0)
                text = "https://" + text;

            Uri url;
            if (!Uri.TryCreate(text, UriKind.Absolute, out url) ||
                (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp) ||
                !url.IsDefaultPort || !string.IsNullOrEmpty(url.UserInfo))
            {
                throw new ArgumentException(error);
            }

            string id = null;
            string[] segments = url.AbsolutePath.Trim('/').Split('/');
            switch (url.Host.ToLowerInvariant())
            {
                case "youtu.be":
                case "www.youtu.be":
                    if (segments.Length == 1)
                        id = segments[0];
                    break;
                case "youtube.com":
                case "www.youtube.com":
                case "m.youtube.com":
                case "music.youtube.com":
                    if (segments.Length == 1 && segments[0] == "watch")
                        id = FindVideoId(url.Query);
                    else if (segments.Length == 2 &&
                        (segments[0] == "shorts" || segments[0] == "live" || segments[0] == "embed"))
                        id = segments[1];
                    break;
            }

            if (id == null || !VideoIdPattern.IsMatch(id))
                throw new ArgumentException(error);

            return "https://www.youtube.com/watch?v=" + id;
        }

        public static Task<DownloadResult> RunAsync(string toolsDirectory, string url, string directory,
            int maxHeight, bool compatibleMp4, Action<DownloadProgress> progress, CancellationToken cancellation,
            int playlistPosition = 0, bool includeSourceEnglishAudio = false, bool englishAudioOnly = false,
            bool preferChineseAudio = false)
        {
            return Task.Run(() =>
            {
                string videoUrl = NormalizeVideoUrl(url);
                string onlyLanguage = preferChineseAudio ? "Chinese" : englishAudioOnly ? "English" : null;
                bool selectLanguage = includeSourceEnglishAudio || onlyLanguage != null;
                try
                {
                    return Run(toolsDirectory, videoUrl, directory, maxHeight, compatibleMp4, progress, cancellation,
                        playlistPosition, selectLanguage, false, onlyLanguage);
                }
                catch (RenditionUnavailableException)
                {
                    Report(progress, "Trying YouTube's alternate streaming formats…", null);
                    return Run(toolsDirectory, videoUrl, directory, maxHeight, compatibleMp4, progress, cancellation,
                        playlistPosition, selectLanguage, true, onlyLanguage);
                }
            }, cancellation);
        }

        private static string FindVideoId(string query)
        {
            string found = null;
            foreach (var parameter in query.TrimStart('?').Split('&'))
            {
                int equal = parameter.IndexOf('=');
                if (equal < 0 || parameter.Substring(0, equal) != "v")
                    continue;
                if (found != null)
                    return null;
                found = Uri.UnescapeDataString(parameter.Substring(equal + 1));
            }
            return found;
        }

        private sealed class RenditionUnavailableException : IOException { }

        private static DownloadResult Run(string toolsDirectory, string url, string directory, int maxHeight,
            bool compatibleMp4, Action<DownloadProgress> progress, CancellationToken cancellation, int playlistPosition,
            bool includeSourceEnglishAudio, bool hls, string onlyLanguage)
        {
            cancellation.ThrowIfCancellationRequested();
            if (maxHeight < 0)
                throw new ArgumentOutOfRangeException("maxHeight");

            string toolPath = Path.GetFullPath(toolsDirectory);
            string downloader = PlatformTools.Find(toolPath, "yt-dlp");
            if (!File.Exists(downloader) || !File.Exists(PlatformTools.Find(toolPath, "ffmpeg")) ||
                !File.Exists(PlatformTools.Find(toolPath, "ffprobe")))
            {
                throw new InvalidOperationException("Download tools are missing. " + PlatformTools.DownloadSetup);
            }

            string node = FindNode(toolPath);
            if (node == null)
                throw new InvalidOperationException("Node.js is required for YouTube format detection. Install a supported Node.js version and retry.");

            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathRooted(directory))
                throw new ArgumentException("Choose a folder with an absolute path for your downloads.");

            string output = Directory.CreateDirectory(Path.GetFullPath(directory)).FullName;
            int titleLimit = Path.DirectorySeparatorChar == '/' ? 100 : Math.Min(100, 215 - output.Length - 40);
            if (includeSourceEnglishAudio && Path.DirectorySeparatorChar != '/')
                titleLimit = Math.Min(titleLimit, 215 - output.Length - 68);
            if (titleLimit < 20)
                throw new ArgumentException("Choose a download folder with a shorter path.");

            string filePrefix = playlistPosition > 0 ? playlistPosition.ToString("D3", CultureInfo.InvariantCulture) + " - " : "";
            var arguments = CreateArguments(url, output, toolPath, node, maxHeight, compatibleMp4, titleLimit, filePrefix, includeSourceEnglishAudio, hls, onlyLanguage);
            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = downloader,
                    WorkingDirectory = toolPath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                }
            };

            PlatformTools.SetArguments(process.StartInfo, arguments);
            var outputLines = new ConcurrentQueue<string>();
            var errors = new Queue<string>();
            string filepath = null, trackSelection = null;
            int closedStreams = 0;
            process.OutputDataReceived += (sender, args) =>
            {
                if (args.Data == null)
                    Interlocked.Increment(ref closedStreams);
                else
                    outputLines.Enqueue(args.Data);
            };
            process.ErrorDataReceived += (sender, args) =>
            {
                if (args.Data == null)
                    Interlocked.Increment(ref closedStreams);
                else
                    outputLines.Enqueue(args.Data);
            };

            using (process)
            {
                bool started = false;
                try
                {
                    Report(progress, "Checking available video quality\u2026", null);
                    started = process.Start();
                    if (!started)
                        throw new InvalidOperationException("Couldn't start the video downloader.");
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();

                    bool outputComplete = WaitForToolOutput(process, () => Volatile.Read(ref closedStreams) == 2,
                        () => ReadOutput(outputLines, errors, progress, ref filepath, ref trackSelection), cancellation);
                    if (process.ExitCode != 0)
                    {
                        string detail = errors.Count > 0 ? string.Join(Environment.NewLine, errors.ToArray()) :
                            "The downloader exited with code " + process.ExitCode.ToString(CultureInfo.InvariantCulture) + ".";
                        if (!hls && includeSourceEnglishAudio && trackSelection != null &&
                            Regex.IsMatch(detail, @"\b(?:HTTP (?:Error )?403|403 Forbidden)\b", RegexOptions.IgnoreCase))
                            throw new RenditionUnavailableException();
                        if (onlyLanguage != null && detail.IndexOf("Requested format is not available", StringComparison.OrdinalIgnoreCase) >= 0)
                            throw new InvalidOperationException("YouTube did not offer " + onlyLanguage +
                                " audio with the selected video settings. Choose a different source audio option or quality.");
                        throw new InvalidOperationException(detail);
                    }
                    if (!outputComplete)
                        throw new InvalidOperationException("The downloader stopped before closing its output. Try the download again.");
                }
                finally
                {
                    if (started)
                        StopProcessTree(process);
                }
            }

            if (string.IsNullOrEmpty(filepath) || !Path.IsPathRooted(filepath))
                throw new InvalidOperationException("No completed video was reported. The link may be unavailable or still live.");

            string resultPath = Path.GetFullPath(filepath);
            string resultDirectory = Path.GetDirectoryName(resultPath);
            string outputPath = output.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (resultDirectory == null ||
                !string.Equals(resultDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    outputPath, PlatformTools.PathComparison) ||
                !File.Exists(resultPath) ||
                !string.Equals(Path.GetExtension(resultPath), compatibleMp4 ? ".mp4" : ".mkv",
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Couldn't verify the finished video in the selected folder.");
            }

            var file = new FileInfo(resultPath);
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("The reported download is a link to another file. Choose a different folder.");
            if (file.Length == 0)
                throw new InvalidOperationException("The finished video is empty. Choose another folder and try again.");

            string sourceAudioNote = includeSourceEnglishAudio
                ? CheckSourceAudio(toolPath, resultPath, compatibleMp4, trackSelection, cancellation) : "";
            if (onlyLanguage != null)
            {
                try
                {
                    var tracks = ProbeAudio(toolPath, resultPath, cancellation);
                    var accepted = onlyLanguage == "Chinese" ? new[] { "zho", "chi", "cmn", "yue" } : new[] { "eng" };
                    sourceAudioNote = tracks != null && tracks.Length == 1 && accepted.Contains(tracks[0].Language) &&
                        (!compatibleMp4 || tracks[0].codec_name == "aac")
                        ? "Only YouTube " + onlyLanguage + " audio saved."
                        : "The saved file's " + onlyLanguage + " audio could not be verified.";
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                        ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)) throw;
                    sourceAudioNote = "The saved file's " + onlyLanguage + " audio could not be verified.";
                }
            }
            return new DownloadResult { FilePath = resultPath, SourceAudioNote = sourceAudioNote };
        }

        private static List<string> CreateArguments(string url, string output, string toolsDirectory,
            string node, int maxHeight, bool compatibleMp4, int titleLimit, string filePrefix, bool includeSourceEnglishAudio,
            bool hls, string onlyLanguage)
        {
            string heightFilter = maxHeight == 0 ? "" :
                "[height<=" + maxHeight.ToString(CultureInfo.InvariantCulture) + "]";
            string format = compatibleMp4
                ? "bv[ext=mp4][vcodec^=avc1]" + heightFilter + "+ba[ext=m4a][acodec^=mp4a]" +
                    "/b[ext=mp4][vcodec^=avc1][acodec^=mp4a]" + heightFilter
                : "bv" + heightFilter + "+ba/b" + heightFilter;
            if (includeSourceEnglishAudio)
                format = SourceAudioFormat(heightFilter, compatibleMp4, hls, onlyLanguage);
            // Separate enhanced downloads from existing single-track files. If YouTube later
            // exposes another language, its track selection also gets its own output path.
            string trackLabel = onlyLanguage != null ? " [YT " + onlyLanguage + " only]" :
                includeSourceEnglishAudio ? " [YT %(language|und).20B]" : "";

            var args = new List<string>
            {
                "--ignore-config", "--no-plugin-dirs", "--no-cache-dir",
                "--no-playlist", "--match-filters", "!is_live", "--no-overwrites", "--continue",
                "--windows-filenames", "--no-mtime", "--color", "never",
                "--socket-timeout", "20", "--retries", "3", "--fragment-retries", "3", "--abort-on-unavailable-fragments",
                "--encoding", "utf-8",
                "--no-js-runtimes", "--js-runtimes", "node:" + node,
                "--ffmpeg-location", PlatformTools.FfmpegLocation(toolsDirectory),
                "--paths", output,
                "--output", filePrefix + "%(title)." + titleLimit.ToString(CultureInfo.InvariantCulture) +
                    "B" + trackLabel + " [%(id)s] [%(height|unknown)sp].%(ext)s",
                "--format", format,
                "--merge-output-format", compatibleMp4 ? "mp4" : "mkv",
                "--remux-video", compatibleMp4 ? "mp4" : "mkv",
                "--no-simulate", "--progress", "--newline", "--progress-delta", "0.4",
                "--progress-template", "download:" + ProgressMarker +
                    "%(progress.status)s|%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s",
                "--progress-template", "postprocess:" + ProcessingMarker + "%(progress.status)s",
                "--print", "after_move:" + FileMarker + "%(filepath)s"
            };
            if (includeSourceEnglishAudio)
                args.AddRange(new[] { "--audio-multistreams", "--print", "before_dl:" + TracksMarker +
                    "%(requested_formats.:.{acodec,language,language_preference})j|%(.{acodec,language,language_preference})j" });
            if (hls) args.AddRange(new[] { "--downloader", "m3u8:ffmpeg", "--no-continue" });
            args.AddRange(new[] { "--", url });
            return args;
        }

        private static string SourceAudioFormat(string heightFilter, bool mp4, bool hls, string onlyLanguage)
        {
            string protocol = hls ? "[protocol^=m3u8]" : "";
            string video = "bv" + protocol + (mp4 ? "[ext=mp4][vcodec^=avc1]" : "") + heightFilter;
            string combined = "b" + protocol + (mp4 ? "[ext=mp4][vcodec^=avc1][acodec^=mp4a]" : "") + heightFilter;
            const string english = "[language^=en]";
            const string regular = "[language!$=?-desc][format_note!~=?'(?i)descript']";
            const string other = "[language!^=en]";
            const string original = "[language_preference>=10]";
            const string preferred = "[language_preference>=5]";
            // Prefer AAC for compatible MP4. Some videos only expose the English audio as Opus.
            Func<string, string> audio = filter => mp4
                ? "(ba" + protocol + "[ext=m4a][acodec^=mp4a]" + filter + "/ba" + protocol + filter + ")"
                : "ba" + protocol + filter;
            if (onlyLanguage != null)
            {
                string preferredLanguage = onlyLanguage == "Chinese" ? "[language~='(?i)^(zh|cmn|yue)([-_]|$)']" : english;
                return video + "+" + audio(preferredLanguage + regular) + "/" + combined + preferredLanguage + regular;
            }
            string englishAudio = "(" + audio(english + regular) + "/" + audio(english) + ")";
            string otherAudio = "(" + audio(other + regular + original) + "/" + audio(other + regular + preferred) + ")";
            string ordinary = "(" + audio(regular) + "/" + audio("") + ")";
            // Some uploads expose only pre-merged video. Retain its own audio when adding
            // an English-only stream. Keep original English as one track even on multilingual videos.
            string adaptive = video + "+(" + audio(english + regular + original) + "/" +
                englishAudio + "+" + otherAudio + "/" + englishAudio + "/" + ordinary + ")";
            return adaptive + "/" + combined + english + regular + "/" + combined + other + "+" + englishAudio +
                "/" + combined + "[language!^=?en]+" + englishAudio + "/" + combined + english + "/" + combined;
        }

        private sealed class SelectedFormat
        {
            public string language { get; set; }
            public string acodec { get; set; }
            public int? language_preference { get; set; }
        }

        private static SelectedFormat[] SelectedAudio(string record)
        {
            if (string.IsNullOrEmpty(record)) return new SelectedFormat[0];
            string[] fields = record.Split('|');
            if (fields.Length != 2) return new SelectedFormat[0];
            var json = new JavaScriptSerializer();
            var formats = fields[0].StartsWith("[", StringComparison.Ordinal) ? json.Deserialize<SelectedFormat[]>(fields[0]) : null;
            if (formats == null || formats.Length == 0) formats = new[] { json.Deserialize<SelectedFormat>(fields[1]) };
            return formats.Where(f => f != null && f.acodec != "none").ToArray();
        }

        // MP4 stores three-letter ISO 639 codes. YouTube may supply regional tags such as en-US.
        private static string LanguageCode(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            string code = tag.Split('-', '_')[0].ToLowerInvariant();
            if (code == "und") return null;
            if (Regex.IsMatch(code, "^[a-z]{3}$")) return code;
            if (!Regex.IsMatch(code, "^[a-z]{2}$")) return null;
            try { return CultureInfo.GetCultureInfo(code).ThreeLetterISOLanguageName; }
            catch (CultureNotFoundException) { return null; }
        }

        private sealed class AudioProbe { public AudioStream[] streams { get; set; } }
        private sealed class AudioStream
        {
            public string codec_name { get; set; }
            public Dictionary<string, string> tags { get; set; }
            public Dictionary<string, int> disposition { get; set; }
            public string Tag(string name)
            {
                string value;
                return tags != null && tags.TryGetValue(name, out value) ? value : null;
            }
            public string Language { get { return LanguageCode(Tag("language")); } }
        }

        private static AudioStream[] ProbeAudio(string tools, string path, CancellationToken token)
        {
            var result = CaptionWorker.RunProcess(PlatformTools.Find(tools, "ffprobe"), new[] { "-v", "error",
                "-select_streams", "a", "-show_entries", "stream=codec_name:stream_tags=language,title,handler_name:stream_disposition=default", "-of", "json", path },
                tools, token, null);
            if (result.ExitCode != 0) return null;
            var data = new JavaScriptSerializer().Deserialize<AudioProbe>(result.Readout);
            return data == null ? null : data.streams;
        }

        private static string CheckSourceAudio(string tools, string path, bool mp4, string selection, CancellationToken token)
        {
            try { return PrepareSourceAudio(tools, path, mp4, selection, token); }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is Win32Exception ||
                    ex is ArgumentException || ex is InvalidOperationException || ex is NotSupportedException)) throw;
                return "Video saved. Could not finish checking its audio tracks. " + ex.Message;
            }
        }

        private static string PrepareSourceAudio(string tools, string path, bool mp4, string selection, CancellationToken token)
        {
            var tracks = ProbeAudio(tools, path, token);
            if (tracks == null || tracks.Length == 0) return "Could not verify the saved audio tracks.";
            var formats = SelectedAudio(selection);
            var edits = new List<string>();
            var languages = tracks.Select(track => track.Language).ToArray();
            for (int i = 0; i < tracks.Length; i++)
            {
                string index = i.ToString(CultureInfo.InvariantCulture);
                if (mp4 && tracks[i].codec_name != "aac")
                    edits.AddRange(new[] { "-c:a:" + index, "aac", "-b:a:" + index, "192k" });
                // Map source metadata only when every selected audio stream reached the file.
                if (formats.Length != tracks.Length) continue;
                var format = formats[i];
                string language = LanguageCode(format.language);
                if (language != null && tracks[i].Language != language)
                {
                    languages[i] = language;
                    edits.AddRange(new[] { "-metadata:s:a:" + index, "language=" + language });
                }
                if (tracks.Length > 1 && format.language_preference >= 10 &&
                    tracks[i].Tag("title") != "Original audio" && tracks[i].Tag("handler_name") != "Original audio")
                    edits.AddRange(new[] { "-metadata:s:a:" + index, "title=Original audio",
                        "-metadata:s:a:" + index, "handler_name=Original audio" });
            }
            int english = Array.IndexOf(languages, "eng");
            if (english >= 0 && tracks.Length > 1)
                for (int i = 0; i < tracks.Length; i++)
                {
                    int current;
                    bool isDefault = tracks[i].disposition != null && tracks[i].disposition.TryGetValue("default", out current) && current != 0;
                    if (isDefault != (i == english)) edits.AddRange(new[] { "-disposition:a:" + i.ToString(CultureInfo.InvariantCulture),
                        i == english ? "+default" : "-default" });
                }
            if (edits.Count > 0)
            {
                string staging = Path.Combine(Path.GetDirectoryName(path), ".cyd-" + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    var args = new List<string> { "-nostdin", "-v", "error", "-n", "-i", path, "-map", "0", "-c", "copy" };
                    args.AddRange(edits);
                    if (mp4) args.AddRange(new[] { "-movflags", "+faststart" });
                    args.AddRange(new[] { "-f", mp4 ? "mp4" : "matroska", staging });
                    var result = CaptionWorker.RunProcess(PlatformTools.Find(tools, "ffmpeg"), args, tools, token, null);
                    var converted = result.ExitCode == 0 ? ProbeAudio(tools, staging, token) : null;
                    if (converted == null || !converted.Select(track => track.Language).SequenceEqual(languages) ||
                        (mp4 && converted.Any(track => track.codec_name != "aac")))
                        return "Video saved. Could not finish preparing the requested audio tracks for playback.";
                    token.ThrowIfCancellationRequested();
                    File.Replace(staging, path, null);
                    tracks = converted;
                }
                finally { if (File.Exists(staging)) File.Delete(staging); }
            }
            if (!tracks.Any(track => track.Language == "eng")) return "No audio track labeled English was found in the saved video.";
            return tracks.Length == 1 ? "YouTube English audio saved." : "YouTube English audio and another source audio track saved.";
        }

        internal static string FindNode(string toolsDirectory)
        {
#if PORTABLE
            return PlatformTools.Find(toolsDirectory, "node");
#else
            var directories = new List<string> { toolsDirectory };
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrEmpty(programFiles))
                directories.Add(Path.Combine(programFiles, "nodejs"));
            foreach (string part in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                string path = part.Trim().Trim('"');
                if (Path.IsPathRooted(path))
                    directories.Add(path);
            }
            foreach (string directory in directories)
            {
                string node = Path.Combine(directory, "node.exe");
                if (File.Exists(node))
                    return node;
            }
            return null;
#endif
        }

        private static void ReadOutput(ConcurrentQueue<string> lines, Queue<string> errors,
            Action<DownloadProgress> progress, ref string filepath, ref string trackSelection)
        {
            string line;
            while (lines.TryDequeue(out line))
            {
                if (line.StartsWith(FileMarker, StringComparison.Ordinal))
                {
                    filepath = line.Substring(FileMarker.Length);
                }
                else if (line.StartsWith(TracksMarker, StringComparison.Ordinal))
                {
                    trackSelection = line.Substring(TracksMarker.Length);
                }
                else if (line.StartsWith(ProgressMarker, StringComparison.Ordinal))
                {
                    string[] fields = line.Substring(ProgressMarker.Length).Split('|');
                    if (fields.Length != 4)
                        continue;
                    double percent;
                    if (!double.TryParse(fields[1].Trim().TrimEnd('%'), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out percent) || double.IsNaN(percent))
                    {
                        Report(progress, "Downloading video or audio\u2026", null);
                        continue;
                    }
                    string speed = fields[2].Trim();
                    string eta = fields[3].Trim();
                    string message = "Downloading video or audio\u2026";
                    if (!string.IsNullOrEmpty(speed) && speed != "Unknown" && speed != "NA")
                        message += "  " + speed;
                    if (!string.IsNullOrEmpty(eta) && eta != "Unknown" && eta != "NA")
                        message += "  \u2022  " + eta + " remaining";
                    Report(progress, message, Math.Max(0, Math.Min(100, percent)));
                }
                else if (line.StartsWith(ProcessingMarker, StringComparison.Ordinal))
                {
                    Report(progress, "Preparing the finished video\u2026", null);
                }
                else if (line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
                {
                    if (errors.Count == 3)
                        errors.Dequeue();
                    errors.Enqueue(line.Substring(6).Trim());
                }
            }
        }

        private static void Report(Action<DownloadProgress> handler, string message, double? percent)
        {
            if (handler != null)
                handler(new DownloadProgress { Message = message, Percent = percent });
        }

        internal static bool WaitForToolOutput(Process process, Func<bool> streamsClosed,
            Action readPending, CancellationToken cancellation)
        {
            while (!process.WaitForExit(125))
            {
                cancellation.ThrowIfCancellationRequested();
                readPending();
            }

            // A child can keep a redirected pipe open after the tool exits.
            // Allow time for final output while keeping cancellation responsive.
            var drain = Stopwatch.StartNew();
            while (!streamsClosed() && drain.ElapsedMilliseconds < 5000)
            {
                cancellation.ThrowIfCancellationRequested();
                readPending();
                if (cancellation.WaitHandle.WaitOne(125))
                    cancellation.ThrowIfCancellationRequested();
            }

            bool complete = streamsClosed();
            readPending();
            cancellation.ThrowIfCancellationRequested();
            return complete;
        }

        internal static void StopProcessTree(Process process)
        {
            try
            {
                if (process.HasExited)
                    return;

#if PORTABLE
                process.Kill(true);
                process.WaitForExit(4000);
#else
                var stop = new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, "taskkill.exe"),
                    Arguments = "/pid " + process.Id.ToString(CultureInfo.InvariantCulture) + " /t /f",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var killer = Process.Start(stop))
                {
                    if (killer != null)
                        killer.WaitForExit(4000);
                }
#endif
            }
            catch (InvalidOperationException) { /* The process exited during termination. */ }
            catch (System.ComponentModel.Win32Exception)
            {
                // If taskkill is unavailable, still stop the main downloader below.
            }
            finally
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill();
                        process.WaitForExit(2000);
                    }
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // Cleanup is best effort. Preserve the failure or cancellation that prompted it.
                }
                catch (InvalidOperationException)
                {
                    // It exited between the check and Kill.
                }
            }
        }

        internal static string JoinArguments(IEnumerable<string> arguments)
        {
            var quoted = new List<string>();
            foreach (var argument in arguments)
                quoted.Add(QuoteArgument(argument));
            return string.Join(" ", quoted.ToArray());
        }

        private static string QuoteArgument(string argument)
        {
            // Windows command-line parsing doubles backslashes before a closing or literal quote.
            var quoted = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in argument)
            {
                if (c == '\\')
                {
                    slashes++;
                    continue;
                }
                quoted.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
                quoted.Append(c);
                slashes = 0;
            }
            quoted.Append('\\', slashes * 2);
            quoted.Append('"');
            return quoted.ToString();
        }
    }
}
