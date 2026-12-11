using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AvMuxer
{
    internal sealed class MatchOutcome
    {
        public bool Success;
        public string Message = string.Empty;
        public MediaInfo Source;
        public List<MediaInfo> Candidates = new List<MediaInfo>();
        public List<TrackCandidate> VideoTracks = new List<TrackCandidate>();
        public List<TrackCandidate> AudioTracks = new List<TrackCandidate>();
        public TrackSelection DefaultSelection;
        public bool SelectionRequired;
    }

    /// <summary>
    /// 在同目录内寻找可以合并的纯视频、纯音频，以及完整视频里的内嵌轨道。
    /// 1. 不依赖扩展名：按文件头识别，再交给 ffprobe 确认；
    /// 2. 以时长（或文件名分组）确定“同一段内容”的候选范围；
    /// 3. 展开到轨道级别，默认选画质最好的视频轨、音质最好的音频轨；
    /// 4. 完整视频、多轨道、多文件时交给界面做轨道选择。
    /// </summary>
    internal static class Matcher
    {
        private static readonly HashSet<string> MediaExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".m4s", ".mp4", ".m4a", ".m4v", ".mkv", ".webm", ".flv", ".ts", ".mov", ".avi", ".wmv",
            ".mp3", ".aac", ".flac", ".wav", ".ogg", ".opus", ".wma", ".mpg", ".mpeg", ".3gp", ".m2ts",
            ".mts", ".mka", ".m2v", ".h264", ".h265", ".hevc", ".264", ".265", ".asf", ".vob", ".f4v"
        };

        private const int MaxFilesToProbe = 500;
        private const int MaxUnknownProbes = 24;
        private const long MinCandidateBytes = 1024;
        private const long MinUnknownBytes = 32 * 1024;

        private static readonly Regex QualityTokenRegex = new Regex(
            @"(?i)(?:^|(?<=[-_.\s\(\[]))(?:f\d{1,5}|\d{3,4}p(?:\d{2,3})?(?:fps)?|\d{2,3}(?:kbps|k|fps)|2160p|1440p|1080p|900p|720p|576p|480p|360p|240p|8k|4k|2k|hdr|hq|sq|videoonly|audioonly|video|audio|视频|音频|画面|声音)(?=$|[-_.\s\)\]])",
            RegexOptions.Compiled);

        public static MatchOutcome Find(MediaInfo source, AppConfig config, string ffprobeExe, LogHandler log)
        {
            var outcome = new MatchOutcome { Source = source };

            if (!source.ProbeOk)
            {
                outcome.Message = "无法读取该文件：" + source.ProbeError;
                return outcome;
            }

            if (!source.HasVideo && !source.HasAudio)
            {
                outcome.Message = "这个文件里没有可识别的视频或音频流。";
                return outcome;
            }

            bool needAudio = source.HasVideo && !source.HasAudio;

            string directory = Path.GetDirectoryName(source.Path);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                outcome.Message = "无法访问文件所在目录。";
                return outcome;
            }

            log(LogLevel.Detail, "扫描目录：" + directory);
            List<MediaInfo> scanned = ScanDirectory(source, directory, ffprobeExe, log);
            outcome.Candidates = scanned;
            log(LogLevel.Detail, string.Format("同目录共解析了 {0} 个媒体文件。", scanned.Count));

            double tolerance = ToleranceFor(source.Duration, config);
            List<MediaInfo> related = SelectRelated(source, scanned, tolerance, log);

            if (related.Count == 0 && !source.IsComplete)
            {
                outcome.Message = BuildNoMatchMessage(source, scanned, tolerance, needAudio);
                return outcome;
            }

            var videoFiles = new List<MediaInfo>();
            var audioFiles = new List<MediaInfo>();

            AddFileToPools(source, videoFiles, audioFiles);
            foreach (MediaInfo file in related)
            {
                AddFileToPools(file, videoFiles, audioFiles);
            }

            // 视频池/音频池分别按文件名收窄，避免把时长接近但内容无关的文件混进来。
            videoFiles = RestrictSameContent(source, videoFiles, "视频", log);
            audioFiles = RestrictSameContent(source, audioFiles, "音频", log);

            ExpandTracks(videoFiles, outcome.VideoTracks, true);
            ExpandTracks(audioFiles, outcome.AudioTracks, false);

            outcome.VideoTracks.Sort(CompareTracks);
            outcome.AudioTracks.Sort(CompareTracks);

            log(LogLevel.Detail, string.Format(
                "候选轨道：视频 {0} 条，音频 {1} 条。",
                outcome.VideoTracks.Count,
                outcome.AudioTracks.Count));

            if (outcome.VideoTracks.Count == 0)
            {
                outcome.Message = BuildNoMatchMessage(source, scanned, tolerance, false);
                return outcome;
            }

            if (outcome.AudioTracks.Count == 0)
            {
                outcome.Message = BuildNoMatchMessage(source, scanned, tolerance, true);
                return outcome;
            }

            TrackCandidate bestVideo = ChooseBestVideo(source, outcome.VideoTracks, log);
            TrackCandidate bestAudio = ChooseBestAudio(source, bestVideo, outcome.AudioTracks, tolerance, log);

            outcome.DefaultSelection = new TrackSelection { Video = bestVideo, Audio = bestAudio };
            outcome.SelectionRequired = source.IsComplete ||
                                        outcome.VideoTracks.Count > 1 ||
                                        outcome.AudioTracks.Count > 1;

            if (source.IsComplete)
            {
                log(LogLevel.Info, "源文件本身包含音视频轨，可在轨道选择框里拆分或改配其他轨道。");
            }

            if (outcome.SelectionRequired)
            {
                log(LogLevel.Info, "需要用轨道选择框确认视频轨道和音频轨道。");
            }
            else
            {
                log(LogLevel.Info, "只有一组视频/音频轨道，直接合并。");
            }

            outcome.Success = true;
            return outcome;
        }

        public static double ToleranceFor(double duration, AppConfig config)
        {
            double absolute = config != null ? config.ToleranceSeconds : 1.0;
            double relative = Math.Min(3.0, Math.Max(0, duration) * 0.015);
            return Math.Max(absolute, relative);
        }

        private static double ToleranceForPair(MediaInfo a, MediaInfo b, double baseTolerance)
        {
            double tolerance = baseTolerance;

            if (a.DurationEstimated || b.DurationEstimated)
            {
                double longest = Math.Max(a.Duration, b.Duration);
                tolerance = Math.Max(tolerance, Math.Min(10.0, longest * 0.03));
            }

            return tolerance;
        }

        /// <summary>
        /// 从 “43947263077-1-30280” 得到 “43947263077-1”，用于识别同一组音视频。
        /// </summary>
        public static string GroupKey(string stem)
        {
            if (string.IsNullOrEmpty(stem))
            {
                return string.Empty;
            }

            int dash = stem.LastIndexOf('-');
            if (dash > 0 && dash < stem.Length - 1)
            {
                bool digits = true;
                for (int i = dash + 1; i < stem.Length; i++)
                {
                    if (!char.IsDigit(stem[i]))
                    {
                        digits = false;
                        break;
                    }
                }

                if (digits)
                {
                    return stem.Substring(0, dash);
                }
            }

            return stem;
        }

        /// <summary>
        /// 去掉分辨率、码率、帧率、f30080 之类的画质标记，得到用于判断
        /// “是否同一段内容”的名称。不同画质版本会得到相同结果。
        /// </summary>
        public static string CleanStem(string stem)
        {
            if (string.IsNullOrEmpty(stem))
            {
                return string.Empty;
            }

            string cleaned = QualityTokenRegex.Replace(stem, string.Empty);
            cleaned = Regex.Replace(cleaned, @"[-_.\s]{2,}", " ").Trim(' ', '-', '_', '.', '·', '(', ')', '[', ']');
            return cleaned;
        }

        public static string ContentKey(string stem)
        {
            string cleaned = CleanStem(stem);
            if (cleaned.Length == 0)
            {
                return string.Empty;
            }

            var sb = new StringBuilder(cleaned.Length);
            foreach (char c in cleaned)
            {
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
            }

            return sb.ToString();
        }

        public static bool SameContent(MediaInfo a, MediaInfo b)
        {
            if (a == null || b == null)
            {
                return false;
            }

            if (Util.SamePath(a.Path, b.Path))
            {
                return true;
            }

            string groupA = GroupKey(a.Stem);
            string groupB = GroupKey(b.Stem);
            if (groupA.Length >= 3 && string.Equals(groupA, groupB, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string keyA = ContentKey(a.Stem);
            string keyB = ContentKey(b.Stem);
            return keyA.Length >= 3 && string.Equals(keyA, keyB, StringComparison.OrdinalIgnoreCase);
        }

        public static string BuildOutputBaseName(MediaInfo video, MediaInfo audio, MediaInfo source)
        {
            string videoStem = video != null ? Path.GetFileNameWithoutExtension(video.Path) : string.Empty;
            string audioStem = audio != null ? Path.GetFileNameWithoutExtension(audio.Path) : videoStem;

            if (videoStem.Length > 0 && audioStem.Length > 0)
            {
                string groupA = GroupKey(videoStem);
                string groupB = GroupKey(audioStem);
                if (groupA.Length >= 3 && string.Equals(groupA, groupB, StringComparison.OrdinalIgnoreCase))
                {
                    return Util.SanitizeFileName(groupA);
                }
            }

            string cleanVideo = GroupKey(CleanStem(videoStem));
            string cleanAudio = GroupKey(CleanStem(audioStem));

            if (cleanVideo.Length >= 2 && string.Equals(cleanVideo, cleanAudio, StringComparison.OrdinalIgnoreCase))
            {
                return Util.SanitizeFileName(cleanVideo);
            }

            string common = CommonPrefix(videoStem, audioStem).TrimEnd('-', '_', ' ', '.', '·');
            if (common.Length >= 4)
            {
                return Util.SanitizeFileName(common);
            }

            if (cleanVideo.Length >= 2 && cleanAudio.Length == 0)
            {
                return Util.SanitizeFileName(cleanVideo);
            }

            if (cleanAudio.Length >= 2 && cleanVideo.Length == 0)
            {
                return Util.SanitizeFileName(cleanAudio);
            }

            string sourceStem = source != null ? source.Stem : videoStem;
            if (string.IsNullOrEmpty(sourceStem))
            {
                sourceStem = "合并视频";
            }

            return Util.SanitizeFileName(sourceStem + "-合并");
        }

        private static List<MediaInfo> SelectRelated(MediaInfo source, List<MediaInfo> scanned, double tolerance, LogHandler log)
        {
            var related = new List<MediaInfo>();
            bool sourceHasDuration = source.Duration > 0;

            foreach (MediaInfo candidate in scanned)
            {
                if (sourceHasDuration)
                {
                    if (candidate.Duration > 0)
                    {
                        if (Math.Abs(candidate.Duration - source.Duration) <= ToleranceForPair(source, candidate, tolerance))
                        {
                            related.Add(candidate);
                        }
                    }
                    else if (SameContent(source, candidate))
                    {
                        related.Add(candidate);
                        log(LogLevel.Detail, "候选缺少时长信息，按文件名归入同一组：" + candidate.FileName);
                    }
                }
                else if (SameContent(source, candidate))
                {
                    related.Add(candidate);
                }
            }

            if (related.Count > 0)
            {
                return related;
            }

            // 兜底：时长完全不可用时，如果同目录只有一个互补文件，直接和它配对。
            List<MediaInfo> complements = scanned.Where(m => IsComplement(source, m)).ToList();
            if (complements.Count == 1 && (!sourceHasDuration || complements[0].Duration <= 0))
            {
                log(LogLevel.Warn, "无法用时长配对，但同目录只有 1 个互补文件，直接与它合成：" + complements[0].FileName);
                related.Add(complements[0]);
                return related;
            }

            // 多个候选都没有时长时，只有它们确实属于同一组才继续，避免乱配。
            if (!sourceHasDuration && complements.Count > 1 && complements.All(m => m.Duration <= 0))
            {
                string key = ContentKey(complements[0].Stem);
                if (key.Length >= 3 && complements.All(m => SameContent(complements[0], m)))
                {
                    log(LogLevel.Warn, "多个候选都缺少时长信息，按文件名确认为同一组，将按最佳画质/音质选择。");
                    related.AddRange(complements);
                }
            }

            return related;
        }

        private static bool IsComplement(MediaInfo source, MediaInfo candidate)
        {
            if (source.IsComplete)
            {
                return candidate.HasVideo || candidate.HasAudio;
            }

            if (source.HasVideo)
            {
                return candidate.HasAudio;
            }

            if (source.HasAudio)
            {
                return candidate.HasVideo;
            }

            return false;
        }

        private static void AddFileToPools(MediaInfo file, List<MediaInfo> videoFiles, List<MediaInfo> audioFiles)
        {
            if (HasVideoTrack(file) && !ContainsPath(videoFiles, file.Path))
            {
                videoFiles.Add(file);
            }

            if (HasAudioTrack(file) && !ContainsPath(audioFiles, file.Path))
            {
                audioFiles.Add(file);
            }
        }

        private static bool HasVideoTrack(MediaInfo file)
        {
            foreach (MediaStreamInfo stream in file.Streams)
            {
                if (stream.IsVideo && !stream.IsAttachedPicture)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasAudioTrack(MediaInfo file)
        {
            foreach (MediaStreamInfo stream in file.Streams)
            {
                if (stream.IsAudio)
                {
                    return true;
                }
            }

            return false;
        }

        private static void ExpandTracks(List<MediaInfo> files, List<TrackCandidate> tracks, bool video)
        {
            foreach (MediaInfo file in files)
            {
                foreach (MediaStreamInfo stream in file.Streams)
                {
                    if (video)
                    {
                        if (stream.IsVideo && !stream.IsAttachedPicture)
                        {
                            tracks.Add(new TrackCandidate(file, stream));
                        }
                    }
                    else if (stream.IsAudio)
                    {
                        tracks.Add(new TrackCandidate(file, stream));
                    }
                }
            }
        }

        private static int CompareTracks(TrackCandidate a, TrackCandidate b)
        {
            int result = string.Compare(a.File.FileName, b.File.FileName, StringComparison.OrdinalIgnoreCase);
            if (result != 0)
            {
                return result;
            }

            return a.Stream.Index.CompareTo(b.Stream.Index);
        }

        private static TrackCandidate ChooseBestVideo(MediaInfo source, List<TrackCandidate> tracks, LogHandler log)
        {
            TrackCandidate best = null;

            foreach (TrackCandidate track in tracks)
            {
                log(LogLevel.Detail, "候选视频轨道：" + track.TitleText + " · " + track.DetailText);
            }

            foreach (TrackCandidate track in tracks)
            {
                if (best == null || IsBetterVideoTrack(track, best, source))
                {
                    best = track;
                }
            }

            if (tracks.Count > 1)
            {
                log(LogLevel.Info, string.Format(
                    "共 {0} 个视频轨道，默认选择画质最好的：{1}（{2}）",
                    tracks.Count,
                    best.FileName,
                    best.DetailText));
            }

            if (IdentitiesDiffer(source, best.File))
            {
                log(LogLevel.Warn, "所选视频与拖入文件的名称不同组，请确认是同一段内容：" + best.FileName);
            }

            return best;
        }

        private static TrackCandidate ChooseBestAudio(MediaInfo source, TrackCandidate video, List<TrackCandidate> tracks, double tolerance, LogHandler log)
        {
            List<TrackCandidate> compatible = tracks
                .Where(a => DurationCompatible(a, video, tolerance))
                .ToList();

            if (compatible.Count == 0)
            {
                compatible = tracks;
                log(LogLevel.Warn, "没有与视频轨道时长吻合的音频，仍按音质选择，输出可能出现音画不同步。");
            }

            TrackCandidate best = null;

            foreach (TrackCandidate track in compatible)
            {
                log(LogLevel.Detail, "候选音频轨道：" + track.TitleText + " · " + Quality.ExplainAudio(track.Stream));
            }

            foreach (TrackCandidate track in compatible)
            {
                if (best == null || IsBetterAudioTrack(track, best, source))
                {
                    best = track;
                }
            }

            if (compatible.Count > 1)
            {
                log(LogLevel.Info, string.Format(
                    "共 {0} 个音频轨道，默认选择音质最好的：{1}（{2}）",
                    compatible.Count,
                    best.FileName,
                    Quality.ExplainAudio(best.Stream)));
            }

            if (IdentitiesDiffer(source, best.File))
            {
                log(LogLevel.Warn, "所选音频与拖入文件的名称不同组，请确认是同一段内容：" + best.FileName);
            }

            return best;
        }

        private static bool IsBetterVideoTrack(TrackCandidate candidate, TrackCandidate current, MediaInfo source)
        {
            int compare = Quality.CompareVideoStreams(candidate.Stream, current.Stream);
            if (compare != 0)
            {
                return compare > 0;
            }

            bool candidateSame = SameContent(source, candidate.File);
            bool currentSame = SameContent(source, current.File);
            if (candidateSame != currentSame)
            {
                return candidateSame;
            }

            bool candidateIsSource = Util.SamePath(candidate.File.Path, source.Path);
            bool currentIsSource = Util.SamePath(current.File.Path, source.Path);
            if (candidateIsSource != currentIsSource)
            {
                return candidateIsSource;
            }

            int sizeCompare = candidate.File.Size.CompareTo(current.File.Size);
            if (sizeCompare != 0)
            {
                return sizeCompare > 0;
            }

            double candidateDistance = DurationDistance(candidate, source);
            double currentDistance = DurationDistance(current, source);
            if (Math.Abs(candidateDistance - currentDistance) > 0.001)
            {
                return candidateDistance < currentDistance;
            }

            int nameCompare = string.Compare(candidate.File.FileName, current.File.FileName, StringComparison.OrdinalIgnoreCase);
            if (nameCompare != 0)
            {
                return nameCompare < 0;
            }

            return candidate.Stream.Index < current.Stream.Index;
        }

        private static bool IsBetterAudioTrack(TrackCandidate candidate, TrackCandidate current, MediaInfo source)
        {
            int compare = Quality.CompareAudioStreams(candidate.Stream, current.Stream);
            if (compare != 0)
            {
                return compare > 0;
            }

            bool candidateSame = SameContent(source, candidate.File);
            bool currentSame = SameContent(source, current.File);
            if (candidateSame != currentSame)
            {
                return candidateSame;
            }

            bool candidateIsSource = Util.SamePath(candidate.File.Path, source.Path);
            bool currentIsSource = Util.SamePath(current.File.Path, source.Path);
            if (candidateIsSource != currentIsSource)
            {
                return candidateIsSource;
            }

            int sizeCompare = candidate.File.Size.CompareTo(current.File.Size);
            if (sizeCompare != 0)
            {
                return sizeCompare > 0;
            }

            double candidateDistance = DurationDistance(candidate, source);
            double currentDistance = DurationDistance(current, source);
            if (Math.Abs(candidateDistance - currentDistance) > 0.001)
            {
                return candidateDistance < currentDistance;
            }

            int nameCompare = string.Compare(candidate.File.FileName, current.File.FileName, StringComparison.OrdinalIgnoreCase);
            if (nameCompare != 0)
            {
                return nameCompare < 0;
            }

            return candidate.Stream.Index < current.Stream.Index;
        }

        private static bool IdentitiesDiffer(MediaInfo source, MediaInfo target)
        {
            if (source == null || target == null)
            {
                return false;
            }

            string groupA = GroupKey(source.Stem);
            string groupB = GroupKey(target.Stem);
            if (groupA.Length >= 3 && string.Equals(groupA, groupB, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string keyA = ContentKey(source.Stem);
            string keyB = ContentKey(target.Stem);
            if (keyA.Length < 3 || keyB.Length < 3)
            {
                // 文件名信息不足（例如 video / audio），不做判断，避免误报。
                return false;
            }

            return !string.Equals(keyA, keyB, StringComparison.OrdinalIgnoreCase);
        }

        private static bool DurationCompatible(TrackCandidate audio, TrackCandidate video, double tolerance)
        {
            double audioDuration = audio.Duration;
            double videoDuration = video.Duration;

            if (audioDuration <= 0 || videoDuration <= 0)
            {
                return true;
            }

            return Math.Abs(audioDuration - videoDuration) <= ToleranceForPair(audio.File, video.File, tolerance);
        }

        private static double DurationDistance(TrackCandidate candidate, MediaInfo source)
        {
            if (candidate.Duration > 0 && source.Duration > 0)
            {
                return Math.Abs(candidate.Duration - source.Duration);
            }

            return 0;
        }

        private static bool ContainsPath(List<MediaInfo> list, string path)
        {
            foreach (MediaInfo item in list)
            {
                if (Util.SamePath(item.Path, path))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 视频池/音频池分别收窄：只要池里存在与源文件同名的候选，就只保留同组候选。
        /// 分开处理可以避免“视频同名、音频不同名”时把音频候选全部排除。
        /// </summary>
        private static List<MediaInfo> RestrictSameContent(MediaInfo source, List<MediaInfo> pool, string kind, LogHandler log)
        {
            if (pool.Count <= 1)
            {
                return pool;
            }

            // 完整视频本身可能有多个音轨，也允许和外部音频/视频组合；这里不按文件名
            // 收窄，避免把用户想选的外部轨道排除，也避免把程序自己生成的成品当成
            // “同组文件”而干扰判断。
            if (source.IsComplete)
            {
                return pool;
            }

            List<MediaInfo> candidates = pool
                .Where(m => !Util.SamePath(m.Path, source.Path))
                .ToList();

            if (candidates.Count == 0)
            {
                return pool;
            }

            List<MediaInfo> same = candidates
                .Where(m => SameContent(source, m))
                .ToList();

            if (same.Count == 0)
            {
                return pool;
            }

            var restricted = new List<MediaInfo>();
            foreach (MediaInfo item in pool)
            {
                if (Util.SamePath(item.Path, source.Path) || same.Contains(item))
                {
                    restricted.Add(item);
                }
            }

            int removed = pool.Count - restricted.Count;
            if (removed > 0)
            {
                log(LogLevel.Info, string.Format(
                    "按文件名判断，保留 {0} 个同组{1}候选，排除 {2} 个名称不同的。",
                    restricted.Count,
                    kind,
                    removed));
            }

            return restricted;
        }

        private static List<MediaInfo> ScanDirectory(MediaInfo source, string directory, string ffprobeExe, LogHandler log)
        {
            string[] files;
            try
            {
                files = Directory.GetFiles(directory);
            }
            catch (Exception ex)
            {
                log(LogLevel.Warn, "无法列出目录内容：" + ex.Message);
                return new List<MediaInfo>();
            }

            var knownExtension = new List<string>();
            var contentRecognized = new List<string>();
            var unknownType = new List<string>();
            var sniffMap = new Dictionary<string, SniffResult>(StringComparer.OrdinalIgnoreCase);

            foreach (string file in files)
            {
                try
                {
                    if (Util.SamePath(file, source.Path))
                    {
                        continue;
                    }

                    string name = Path.GetFileName(file);
                    if (name.IndexOf(".part.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.StartsWith("~$", StringComparison.Ordinal) ||
                        IsLikelyMergedOutput(name))
                    {
                        continue;
                    }

                    var fi = new FileInfo(file);
                    if (!fi.Exists || fi.Length < MinCandidateBytes)
                    {
                        continue;
                    }

                    SniffResult sniff = MediaSniffer.Sniff(file);
                    sniffMap[file] = sniff;

                    string extension = Path.GetExtension(file);
                    if (MediaExtensions.Contains(extension))
                    {
                        knownExtension.Add(file);
                    }
                    else if (sniff.IsLikelyMedia)
                    {
                        contentRecognized.Add(file);
                    }
                    else if (sniff.Kind == SniffKind.Unknown && fi.Length >= MinUnknownBytes)
                    {
                        unknownType.Add(file);
                    }
                }
                catch
                {
                }
            }

            knownExtension.Sort(StringComparer.OrdinalIgnoreCase);
            contentRecognized.Sort(StringComparer.OrdinalIgnoreCase);
            unknownType.Sort(StringComparer.OrdinalIgnoreCase);

            if (unknownType.Count > MaxUnknownProbes)
            {
                log(LogLevel.Detail, string.Format(
                    "有 {0} 个文件无法从文件头判断类型，仅尝试解析前 {1} 个。",
                    unknownType.Count,
                    MaxUnknownProbes));
                unknownType = unknownType.Take(MaxUnknownProbes).ToList();
            }

            var candidates = new List<string>();
            candidates.AddRange(knownExtension);
            candidates.AddRange(contentRecognized);
            candidates.AddRange(unknownType);

            if (candidates.Count > MaxFilesToProbe)
            {
                log(LogLevel.Warn, string.Format(
                    "目录内媒体文件较多，仅检查前 {0} 个（共 {1} 个）。",
                    MaxFilesToProbe,
                    candidates.Count));
                candidates = candidates.Take(MaxFilesToProbe).ToList();
            }

            if (candidates.Count == 0)
            {
                return new List<MediaInfo>();
            }

            if (contentRecognized.Count > 0 || unknownType.Count > 0)
            {
                log(LogLevel.Detail, string.Format(
                    "其中 {0} 个文件没有常见后缀、或后缀与内容不符，已尝试按内容识别。",
                    contentRecognized.Count + unknownType.Count));
            }

            var results = new ConcurrentBag<MediaInfo>();
            var failedSamples = new ConcurrentQueue<string>();
            int failed = 0;
            var watch = Stopwatch.StartNew();

            try
            {
                Parallel.ForEach(
                    candidates,
                    new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) },
                    file =>
                    {
                        MediaInfo info = MediaProbe.Probe(file, ffprobeExe);
                        if (info.ProbeOk)
                        {
                            SniffResult sniff;
                            if (sniffMap.TryGetValue(file, out sniff))
                            {
                                info.ExtensionHint = MediaSniffer.HintFor(file, sniff);
                            }

                            results.Add(info);
                        }
                        else
                        {
                            int count = Interlocked.Increment(ref failed);
                            if (count <= 5)
                            {
                                failedSamples.Enqueue(string.Format(
                                    "{0}（{1}）",
                                    Path.GetFileName(file),
                                    ShortProbeError(info.ProbeError, file)));
                            }
                        }
                    });
            }
            catch (Exception ex)
            {
                log(LogLevel.Warn, "扫描媒体文件时出现问题：" + ex.Message);
            }

            log(LogLevel.Detail, string.Format(
                "扫描完成，用时 {0:0.0} 秒，解析成功 {1} 个，失败 {2} 个。",
                watch.Elapsed.TotalSeconds,
                results.Count,
                failed));

            if (failed > 0)
            {
                var samples = new List<string>();
                string sample;
                while (failedSamples.TryDequeue(out sample))
                {
                    samples.Add(sample);
                }

                if (samples.Count > 0)
                {
                    log(LogLevel.Detail, "未能解析：" + string.Join("；", samples.ToArray()) + (failed > samples.Count ? " …" : string.Empty));
                }
            }

            List<MediaInfo> ordered = results
                .OrderBy(m => Path.GetFileName(m.Path), StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (MediaInfo info in ordered)
            {
                if (!string.IsNullOrEmpty(info.ExtensionHint))
                {
                    log(LogLevel.Detail, "内容识别：" + info.FileName + " —— " + info.ExtensionHint);
                }
            }

            return ordered;
        }

        /// <summary>
        /// 识别本程序用 “-合并” / “-合并-2” 命名的成品，扫描时跳过，
        /// 避免再次运行时把成品当成新的音视频源而导致重复合并。
        /// 拆分导出的 “-视频” / “-音频” 文件不在此列，仍然可以继续参与合并。
        /// </summary>
        private static bool IsLikelyMergedOutput(string fileName)
        {
            string stem = Path.GetFileNameWithoutExtension(fileName);
            if (stem.EndsWith("-合并", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            int dash = stem.LastIndexOf('-');
            if (dash <= 0 || dash >= stem.Length - 1)
            {
                return false;
            }

            if (!stem.Substring(0, dash).EndsWith("-合并", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            for (int i = dash + 1; i < stem.Length; i++)
            {
                if (!char.IsDigit(stem[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static string ShortProbeError(string error, string file)
        {
            if (string.IsNullOrEmpty(error))
            {
                return "未知错误";
            }

            if (!string.IsNullOrEmpty(file))
            {
                error = error.Replace(file, string.Empty);
            }

            int newline = error.IndexOfAny(new char[] { '\r', '\n' });
            if (newline >= 0)
            {
                error = error.Substring(0, newline);
            }

            error = error.Trim().TrimStart(':', '-', ' ');
            return error.Length > 0 ? Util.TrimForLog(error, 100) : "无法解析";
        }

        private static string BuildNoMatchMessage(MediaInfo source, List<MediaInfo> scanned, double tolerance, bool needAudio)
        {
            var sb = new StringBuilder();
            sb.AppendLine(needAudio
                ? "没有找到可用的音频轨道，因此没有合成。"
                : "没有找到可用的视频轨道，因此没有合成。");
            sb.AppendLine("程序已按文件内容识别，无后缀、后缀不对的文件也会被扫描。请确认另一个文件在同一个文件夹里。");

            List<MediaInfo> complements = scanned.Where(m => IsComplement(source, m)).ToList();

            if (source.Duration <= 0)
            {
                sb.AppendLine("这个文件缺少时长信息，且无法通过文件名（如 xxx-1-30280 / xxx-1-100029）判断它与哪个文件属于同一组。");
                if (complements.Count > 0)
                {
                    sb.AppendLine("同目录下的互补文件：");
                    foreach (MediaInfo candidate in complements.Take(3))
                    {
                        sb.AppendFormat("  • {0}（{1}）\r\n", candidate.FileName, Util.FormatDuration(candidate.Duration));
                    }
                }

                sb.Append("可以手动把另一段文件改名为相同前缀（例如 xxx-1- 开头），或在 config.ini 中调大 tolerance。");
                return sb.ToString().TrimEnd();
            }

            sb.AppendLine(string.Format(
                "当前文件时长 {0}，允许误差 ±{1:0.0} 秒。",
                Util.FormatDuration(source.Duration),
                tolerance));

            if (complements.Count > 0)
            {
                sb.AppendLine("最接近的候选：");
                foreach (MediaInfo candidate in complements
                    .OrderBy(m => Math.Abs(m.Duration - source.Duration))
                    .Take(3))
                {
                    sb.AppendFormat(
                        "  • {0}（{1}，相差 {2:0.0} 秒）\r\n",
                        candidate.FileName,
                        Util.FormatDuration(candidate.Duration),
                        Math.Abs(candidate.Duration - source.Duration));
                }
            }
            else
            {
                sb.AppendLine("同目录下没有发现另一类文件（纯视频 / 纯音频 / 完整视频）。");
            }

            sb.Append("如果确认是同一段内容，可在 config.ini 中调大 tolerance（单位：秒）。");
            return sb.ToString().TrimEnd();
        }

        private static string CommonPrefix(string a, string b)
        {
            int length = Math.Min(a.Length, b.Length);
            int i = 0;
            while (i < length && char.ToLowerInvariant(a[i]) == char.ToLowerInvariant(b[i]))
            {
                i++;
            }

            return a.Substring(0, i);
        }
    }
}
