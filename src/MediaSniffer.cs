using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AvMuxer
{
    internal enum SniffKind
    {
        Unknown = 0,
        NotMedia,
        IsoBmff,
        Matroska,
        Flv,
        MpegTs,
        MpegPs,
        MpegVideo,
        Mp3,
        AacAdts,
        Flac,
        Ogg,
        Wav,
        Avi,
        Asf
    }

    internal sealed class SniffResult
    {
        public SniffKind Kind = SniffKind.Unknown;
        public string ContainerName = string.Empty;

        public bool IsLikelyMedia
        {
            get { return Kind != SniffKind.Unknown && Kind != SniffKind.NotMedia; }
        }
    }

    /// <summary>
    /// 通过文件头（魔数）判断文件“实际上是什么”，不依赖扩展名。
    /// 用于识别无后缀、后缀被改错、或后缀与内容不符的媒体文件。
    /// </summary>
    internal static class MediaSniffer
    {
        private const int HeaderBytes = 8192;

        private static readonly Dictionary<SniffKind, string[]> ExpectedExtensions =
            new Dictionary<SniffKind, string[]>
            {
                { SniffKind.IsoBmff, new string[] { ".mp4", ".m4s", ".m4a", ".m4v", ".m4b", ".mov", ".3gp", ".3g2", ".mj2", ".f4v", ".ismv" } },
                { SniffKind.Matroska, new string[] { ".mkv", ".webm", ".mka", ".mks" } },
                { SniffKind.Flv, new string[] { ".flv", ".f4v" } },
                { SniffKind.MpegTs, new string[] { ".ts", ".m2ts", ".mts", ".trp", ".tp", ".m2t" } },
                { SniffKind.MpegPs, new string[] { ".mpg", ".mpeg", ".vob", ".ps", ".m2p" } },
                { SniffKind.MpegVideo, new string[] { ".h264", ".264", ".h265", ".265", ".hevc", ".m2v", ".m1v", ".avc" } },
                { SniffKind.Mp3, new string[] { ".mp3", ".mp2", ".mpa" } },
                { SniffKind.AacAdts, new string[] { ".aac", ".adts" } },
                { SniffKind.Flac, new string[] { ".flac" } },
                { SniffKind.Ogg, new string[] { ".ogg", ".oga", ".ogv", ".opus", ".spx" } },
                { SniffKind.Wav, new string[] { ".wav", ".wave" } },
                { SniffKind.Avi, new string[] { ".avi" } },
                { SniffKind.Asf, new string[] { ".wmv", ".wma", ".asf" } }
            };

        public static SniffResult Sniff(string path)
        {
            var result = new SniffResult();

            byte[] header = new byte[HeaderBytes];
            int length = 0;

            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    length = stream.Read(header, 0, header.Length);
                }
            }
            catch
            {
                return result;
            }

            if (length < 12)
            {
                result.Kind = SniffKind.NotMedia;
                return result;
            }

            return Classify(header, length, result);
        }

        private static SniffResult Classify(byte[] h, int n, SniffResult result)
        {
            if (IsIsoBmff(h, n))
            {
                if (IsIsoImageBrand(h, n))
                {
                    result.Kind = SniffKind.NotMedia;
                    return result;
                }

                result.Kind = SniffKind.IsoBmff;
                result.ContainerName = "MP4/M4S";
                return result;
            }

            if (h[0] == 0x1A && h[1] == 0x45 && h[2] == 0xDF && h[3] == 0xA3)
            {
                result.Kind = SniffKind.Matroska;
                result.ContainerName = "MKV/WebM";
                return result;
            }

            if (h[0] == (byte)'F' && h[1] == (byte)'L' && h[2] == (byte)'V' && (h[3] == 1 || h[3] == 4))
            {
                result.Kind = SniffKind.Flv;
                result.ContainerName = "FLV";
                return result;
            }

            if (IsMpegTs(h, n))
            {
                result.Kind = SniffKind.MpegTs;
                result.ContainerName = "MPEG-TS";
                return result;
            }

            if (h[0] == 0x00 && h[1] == 0x00 && h[2] == 0x01 && h[3] == 0xBA)
            {
                result.Kind = SniffKind.MpegPs;
                result.ContainerName = "MPEG-PS";
                return result;
            }

            if (IsMpegVideo(h, n))
            {
                result.Kind = SniffKind.MpegVideo;
                result.ContainerName = "MPEG 视频流";
                return result;
            }

            if (h[0] == (byte)'I' && h[1] == (byte)'D' && h[2] == (byte)'3')
            {
                result.Kind = SniffKind.Mp3;
                result.ContainerName = "MP3";
                return result;
            }

            if (IsAacAdts(h))
            {
                result.Kind = SniffKind.AacAdts;
                result.ContainerName = "AAC";
                return result;
            }

            if (IsMp3Frame(h))
            {
                result.Kind = SniffKind.Mp3;
                result.ContainerName = "MP3";
                return result;
            }

            if (h[0] == (byte)'f' && h[1] == (byte)'L' && h[2] == (byte)'a' && h[3] == (byte)'C')
            {
                result.Kind = SniffKind.Flac;
                result.ContainerName = "FLAC";
                return result;
            }

            if (h[0] == (byte)'O' && h[1] == (byte)'g' && h[2] == (byte)'g' && h[3] == (byte)'S')
            {
                result.Kind = SniffKind.Ogg;
                result.ContainerName = "OGG/Opus";
                return result;
            }

            if (h[0] == (byte)'R' && h[1] == (byte)'I' && h[2] == (byte)'F' && h[3] == (byte)'F')
            {
                if (Match(h, n, 8, "WAVE"))
                {
                    result.Kind = SniffKind.Wav;
                    result.ContainerName = "WAV";
                    return result;
                }

                if (Match(h, n, 8, "AVI "))
                {
                    result.Kind = SniffKind.Avi;
                    result.ContainerName = "AVI";
                    return result;
                }

                if (Match(h, n, 8, "WEBP"))
                {
                    result.Kind = SniffKind.NotMedia;
                    return result;
                }
            }

            if (IsAsf(h, n))
            {
                result.Kind = SniffKind.Asf;
                result.ContainerName = "ASF/WMV/WMA";
                return result;
            }

            if (LooksLikeNotMedia(h, n))
            {
                result.Kind = SniffKind.NotMedia;
                return result;
            }

            result.Kind = SniffKind.Unknown;
            return result;
        }

        /// <summary>
        /// 扩展示意：无后缀/后缀与内容不符时给出可读提示。
        /// </summary>
        public static string HintFor(string path, SniffResult result)
        {
            if (result == null || !result.IsLikelyMedia)
            {
                return string.Empty;
            }

            string[] expected;
            if (!ExpectedExtensions.TryGetValue(result.Kind, out expected))
            {
                return string.Empty;
            }

            string extension = Path.GetExtension(path);
            foreach (string item in expected)
            {
                if (string.Equals(item, extension, StringComparison.OrdinalIgnoreCase))
                {
                    return string.Empty;
                }
            }

            if (string.IsNullOrEmpty(extension))
            {
                return "无后缀文件，已按内容识别为 " + result.ContainerName;
            }

            return "后缀 " + extension + " 与实际内容（" + result.ContainerName + "）不符，已按内容识别";
        }

        private static bool IsIsoBmff(byte[] h, int n)
        {
            if (n < 12)
            {
                return false;
            }

            // 前 4 字节是 box 长度：0 表示到文件末尾，1 表示 64 位扩展长度，其余应 >= 8。
            uint size = ((uint)h[0] << 24) | ((uint)h[1] << 16) | ((uint)h[2] << 8) | h[3];
            if (size != 0 && size != 1 && size < 8)
            {
                return false;
            }

            switch (Ascii(h, 4, 4))
            {
                case "ftyp":
                case "styp":
                case "moov":
                case "moof":
                case "mdat":
                case "free":
                case "skip":
                case "wide":
                case "sidx":
                case "uuid":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsIsoImageBrand(byte[] h, int n)
        {
            if (n < 12)
            {
                return false;
            }

            string brand = Ascii(h, 8, 4);
            switch (brand)
            {
                case "heic":
                case "heix":
                case "heim":
                case "heis":
                case "hevc":
                case "hevx":
                case "avif":
                case "avis":
                case "mif1":
                case "msf1":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsMpegTs(byte[] h, int n)
        {
            if (n <= 0)
            {
                return false;
            }

            // 188 字节 TS：0 和 188 处都是 0x47。
            if (h[0] == 0x47 && n > 188 && h[188] == 0x47)
            {
                return true;
            }

            // 192 字节 M2TS：同步字节在 4、196。
            if (n > 196 && h[4] == 0x47 && h[196] == 0x47)
            {
                return true;
            }

            // 204 字节 TS（带 16 字节 FEC）。
            if (n > 204 && h[0] == 0x47 && h[204] == 0x47)
            {
                return true;
            }

            return false;
        }

        private static bool IsMpegVideo(byte[] h, int n)
        {
            if (n < 5 || h[0] != 0 || h[1] != 0 || h[2] != 1)
            {
                return false;
            }

            byte code = h[3];
            if (code == 0xB3 || code == 0xB8)
            {
                return true;
            }

            // H.264 / HEVC 的 Annex-B 起始码（00 00 00 01）。
            if (n > 4 && code == 0 && h[4] == 1)
            {
                return true;
            }

            return false;
        }

        private static bool IsAacAdts(byte[] h)
        {
            // 12 位同步字 0xFFF，layer 必须为 00。
            return h[0] == 0xFF && (h[1] & 0xF6) == 0xF0;
        }

        private static bool IsMp3Frame(byte[] h)
        {
            // 11 位同步字，且 layer 不为 00（00 是 AAC ADTS）。
            return h[0] == 0xFF && (h[1] & 0xE0) == 0xE0 && (h[1] & 0x06) != 0;
        }

        private static bool IsAsf(byte[] h, int n)
        {
            if (n < 16)
            {
                return false;
            }

            byte[] guid = new byte[]
            {
                0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11,
                0xA6, 0xD9, 0x00, 0xAA, 0x00, 0x62, 0xCE, 0x6C
            };

            for (int i = 0; i < guid.Length; i++)
            {
                if (h[i] != guid[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static bool LooksLikeNotMedia(byte[] h, int n)
        {
            if (h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF)
            {
                return true; // JPEG
            }

            if (h[0] == 0x89 && h[1] == 0x50 && h[2] == 0x4E && h[3] == 0x47)
            {
                return true; // PNG
            }

            if (Match(h, n, 0, "GIF87a") || Match(h, n, 0, "GIF89a"))
            {
                return true; // GIF
            }

            if (h[0] == (byte)'B' && h[1] == (byte)'M')
            {
                return true; // BMP
            }

            if (Match(h, n, 0, "II*\0") || Match(h, n, 0, "MM\0*"))
            {
                return true; // TIFF
            }

            if (Match(h, n, 0, "PK\u0003\u0004") || Match(h, n, 0, "PK\u0005\u0006") || Match(h, n, 0, "PK\u0007\u0008"))
            {
                return true; // ZIP / Office / JAR
            }

            if (Match(h, n, 0, "Rar!\u001a\u0007"))
            {
                return true; // RAR
            }

            if (Match(h, n, 0, "7z\u00bc\u00af\u0027\u001c"))
            {
                return true; // 7z
            }

            if (h[0] == 0x1F && h[1] == 0x8B)
            {
                return true; // GZ
            }

            if (Match(h, n, 0, "BZh"))
            {
                return true; // BZ2
            }

            if (h[0] == 0xFD && h[1] == 0x37 && h[2] == 0x7A && h[3] == 0x58 && h[4] == 0x5A)
            {
                return true; // XZ
            }

            if (Match(h, n, 0, "%PDF"))
            {
                return true; // PDF
            }

            if (h[0] == (byte)'M' && h[1] == (byte)'Z')
            {
                return true; // EXE/DLL
            }

            if (Match(h, n, 0, "SQLite format 3\0"))
            {
                return true; // SQLite
            }

            if (Match(h, n, 0, "8BPS"))
            {
                return true; // PSD
            }

            if (h[0] == 0x00 && h[1] == 0x00 && h[2] == 0x01 && h[3] == 0x00)
            {
                return true; // ICO
            }

            if (Match(h, n, 0, "d8:announce"))
            {
                return true; // BitTorrent
            }

            if (Match(h, n, 0, "\u00ef\u00bb\u00bf"))
            {
                return true; // UTF-8 BOM
            }

            if ((h[0] == 0xFF && h[1] == 0xFE) || (h[0] == 0xFE && h[1] == 0xFF))
            {
                return true; // UTF-16 BOM
            }

            return LooksLikeText(h, n);
        }

        private static bool LooksLikeText(byte[] h, int n)
        {
            int sample = Math.Min(n, 2048);
            int printable = 0;

            for (int i = 0; i < sample; i++)
            {
                byte b = h[i];
                if (b == 0)
                {
                    return false;
                }

                if (b == (byte)'\t' || b == (byte)'\r' || b == (byte)'\n' || b == (byte)'\f')
                {
                    printable++;
                    continue;
                }

                if (b >= 0x20 && b != 0x7F)
                {
                    printable++;
                }
            }

            return printable >= sample * 0.92;
        }

        private static bool Match(byte[] data, int length, int offset, string text)
        {
            if (offset < 0 || offset + text.Length > length)
            {
                return false;
            }

            for (int i = 0; i < text.Length; i++)
            {
                if (data[offset + i] != (byte)text[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static string Ascii(byte[] data, int offset, int count)
        {
            var sb = new StringBuilder(count);
            for (int i = 0; i < count; i++)
            {
                sb.Append((char)data[offset + i]);
            }

            return sb.ToString();
        }
    }
}
