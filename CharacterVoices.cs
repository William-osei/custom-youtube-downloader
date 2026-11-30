using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CustomYouTubeDownloader
{
    internal enum CharacterVoice { Auto, Lower, Higher, Narrator }

    internal static class CharacterVoices
    {
        internal const int AnalysisRate = 8000;
        private const int FrameSamples = AnalysisRate * 3 / 50;
        private static readonly string[] Labels = { "", "[lower voice]", "[higher voice]", "[narrator]" };
        private static readonly Regex Directives = new Regex(
            @"(?im)^[ \t]*(\[lower voice\]|\[higher voice\]|\[narrator\])[ \t]*", RegexOptions.CultureInvariant);

        internal static CharacterVoice ReadDirective(ref string text)
        {
            var match = Directives.Match(text ?? "");
            if (!match.Success || match.Index != 0) return CharacterVoice.Auto;
            text = text.Substring(match.Length);
            return (CharacterVoice)Array.FindIndex(Labels, label => label.Equals(match.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
        }

        internal static string ApplyDirective(string text, CharacterVoice voice)
        {
            text = text ?? "";
            ReadDirective(ref text);
            return voice == CharacterVoice.Auto ? text : Labels[(int)voice] + " " + text;
        }

        internal static string StripDirectives(string text) { return Directives.Replace(text, ""); }

        internal static CharacterVoice Estimate(BinaryReader pcm, double start, double end)
        {
            double middle = (start + end) / 2;
            start = Math.Max(start, middle - 1.8);
            end = Math.Min(end, middle + 1.8);
            var pitches = new List<double>(9);
            var frame = new short[FrameSamples];
            for (int i = 0; i < 9; i++)
            {
                double time = start + (end - start) * (i + 1) / 10 - FrameSamples / (2.0 * AnalysisRate);
                long offset = Math.Max(0, (long)(time * AnalysisRate) * 2);
                if (offset + frame.Length * 2 > pcm.BaseStream.Length) break;
                pcm.BaseStream.Position = offset;
                for (int sample = 0; sample < frame.Length; sample++) frame[sample] = pcm.ReadInt16();
                var pitch = Pitch(frame);
                if (pitch > 0) pitches.Add(pitch);
            }
            if (pitches.Count < 4) return CharacterVoice.Narrator;
            // Source pitch helps select a similar voice register. It cannot identify a person or gender.
            int lower = pitches.Count(pitch => pitch <= 151);
            int higher = pitches.Count(pitch => pitch >= 179);
            if (lower >= 4 && lower * 4 >= pitches.Count * 3) return CharacterVoice.Lower;
            if (higher >= 4 && higher * 4 >= pitches.Count * 3) return CharacterVoice.Higher;
            return CharacterVoice.Narrator;
        }

        private static double Pitch(short[] signal)
        {
            const int minLag = 24, maxLag = 116;
            long energy = 0;
            for (int i = 0; i < signal.Length; i++) energy += (long)signal[i] * signal[i];
            if (energy < signal.Length * 180L * 180L) return 0;

            var scores = new double[maxLag + 1];
            double strongest = 0;
            for (int lag = minLag; lag <= maxLag; lag++)
            {
                long product = 0, first = 0, second = 0;
                for (int i = maxLag; i < signal.Length; i += 2)
                {
                    int a = signal[i], b = signal[i - lag];
                    product += (long)a * b;
                    first += (long)a * a;
                    second += (long)b * b;
                }
                double denominator = Math.Sqrt((double)first * second);
                if (denominator != 0) scores[lag] = product / denominator;
                if (scores[lag] > strongest) strongest = scores[lag];
            }
            double threshold = Math.Max(0.62, strongest * 0.9);
            for (int lag = minLag + 1; lag < maxLag; lag++)
                if (scores[lag] >= threshold && scores[lag] > scores[lag - 1] && scores[lag] >= scores[lag + 1])
                    return (double)AnalysisRate / lag;
            return 0;
        }
    }

    internal sealed class CharacterVoiceEngine : IDisposable
    {
        internal sealed class Settings
        {
            internal string Folder;
            public string executable { get; set; }
            public string[] arguments { get; set; }
            public string version { get; set; }
        }

        private readonly Process process;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();

        internal static Settings ReadSettings(string tools)
        {
            string folder = Path.Combine(tools, "character-voices");
            var config = new FileInfo(Path.Combine(folder, "engine.json"));
#if PORTABLE
            if (!config.Exists)
            {
                folder = Path.Combine(PlatformTools.SettingsDirectory, "tools", "character-voices");
                config = new FileInfo(Path.Combine(folder, "engine.json"));
            }
#endif
            if (!config.Exists) return null;
            if (config.Length > 8192) throw new InvalidDataException("The local character voice configuration is too large.");
            var settings = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(config.FullName));
            if (settings == null || string.IsNullOrWhiteSpace(settings.executable) || string.IsNullOrWhiteSpace(settings.version) ||
                !Regex.IsMatch(settings.version, @"\A[a-zA-Z0-9_.-]{1,64}\z"))
                throw new InvalidDataException("The local character voice configuration is invalid.");
            if (!Path.IsPathRooted(settings.executable))
            {
                if (Path.GetFileName(settings.executable) != settings.executable)
                    throw new InvalidDataException("Use a local executable name or an absolute voice engine path.");
                settings.executable = Path.Combine(folder, settings.executable);
            }
            if (!File.Exists(settings.executable)) throw new FileNotFoundException("The configured character voice engine could not be found.", settings.executable);
            settings.Folder = folder;
            return settings;
        }

        internal CharacterVoiceEngine(Settings settings)
        {
            var start = new ProcessStartInfo(settings.executable) {
                WorkingDirectory = settings.Folder,
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
            };
            PlatformTools.SetArguments(start, (settings.arguments ?? new string[0]).Concat(new[] { "--serve" }));
            process = Process.Start(start);
            if (process == null) throw new InvalidOperationException("Could not start the character voice engine.");
            process.BeginErrorReadLine();
        }

        internal byte[] Speak(string text, CharacterVoice voice, int rate, CancellationToken token)
        {
            string name = voice == CharacterVoice.Lower ? "low" : voice == CharacterVoice.Higher ? "high" : "neutral";
            // Use ASCII JSON for newline framing across the Windows console's encoding settings.
            string request = json.Serialize(new { voice = name, text = text, rate = Math.Pow(1.12, rate) });
            request = Regex.Replace(request, "[^\\x00-\\x7F]", match => "\\u" + ((int)match.Value[0]).ToString("x4"));
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(120));
                try
                {
                    Task.Run(() => { process.StandardInput.WriteLine(request); process.StandardInput.Flush(); })
                        .Wait(deadline.Token);
                    var response = process.StandardOutput.ReadLineAsync();
                    response.Wait(deadline.Token);
                    byte[] pcm = Convert.FromBase64String(response.Result ?? "");
                    if (pcm.Length >= 2 && pcm.Length % 2 == 0 && pcm.Length <= 256 * 1024 * 1024) return pcm;
                    throw new InvalidDataException("The local character voice engine returned no usable speech.");
                }
                catch (OperationCanceledException)
                {
                    token.ThrowIfCancellationRequested();
                    throw new IOException("The local character voice engine timed out while rendering a line.");
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is FormatException || ex is AggregateException)) throw;
                    throw new IOException("The local character voice engine could not render a line. Check its installation.", ex);
                }
            }
        }

        public void Dispose()
        {
            try { DownloadWorker.StopProcessTree(process); }
            finally { process.Dispose(); }
        }
    }
}
