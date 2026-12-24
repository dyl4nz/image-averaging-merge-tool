// Uploaded pictures and videos, and everything that talks to FFmpeg.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ImageMerge
{
    public class Item
    {
        public string Id, Name, Path, Thumb;
        public bool IsVideo, HasAudio;
        public int Width, Height;
        public double Duration, Fps;
    }

    public static class Media
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly string[] VideoTypes = { ".mp4", ".mov", ".m4v", ".avi", ".mkv", ".webm", ".3gp", ".gif" };
        public static string Ffmpeg = Find();

        static string Find()
        {
            bool windows = System.IO.Path.DirectorySeparatorChar == '\\';
            string exe = windows ? "ffmpeg.exe" : "ffmpeg";
            string here = AppDomain.CurrentDomain.BaseDirectory;
            var places = new List<string> { here, System.IO.Path.Combine(here, "ffmpeg"), System.IO.Path.Combine(here, "ffmpeg", "bin") };
            places.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator));
            // winget installs are linked here even before PATH is refreshed
            places.Add(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links"));
            foreach (var dir in places)
            {
                try
                {
                    var p = System.IO.Path.Combine(dir, exe);
                    if (dir.Length > 0 && File.Exists(p)) return p;
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        static string Quote(string s) { return "\"" + s + "\""; }

        public static Process Start(string args, bool stdin, bool stdout)
        {
            if (Ffmpeg == null) throw new InvalidOperationException("Video needs FFmpeg. Run get-ffmpeg.bat on the PC, then restart Image Merge.");
            var p = new Process();
            p.StartInfo = new ProcessStartInfo(Ffmpeg, "-hide_banner " + args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true, RedirectStandardInput = stdin, RedirectStandardOutput = stdout
            };
            p.Start();
            return p;
        }

        // Runs FFmpeg to the end and returns what it printed.
        static string Run(string args)
        {
            using (var p = Start(args, false, false))
            {
                var text = p.StandardError.ReadToEnd();
                p.WaitForExit();
                return text;
            }
        }

        public static Item Open(string id, string name, string path)
        {
            var item = new Item { Id = id, Name = name, Path = path, Thumb = path + ".thumb.jpg" };
            var ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
            item.IsVideo = Array.IndexOf(VideoTypes, ext) >= 0 && !(ext == ".gif" && Ffmpeg == null);
            if (item.IsVideo)
            {
                var info = Run("-i " + Quote(path));
                var d = Regex.Match(info, @"Duration: (\d+):(\d+):([\d.]+)");
                if (d.Success) item.Duration = int.Parse(d.Groups[1].Value) * 3600 + int.Parse(d.Groups[2].Value) * 60 + double.Parse(d.Groups[3].Value, Inv);
                var f = Regex.Match(info, @"([\d.]+) fps");
                item.Fps = f.Success ? double.Parse(f.Groups[1].Value, Inv) : 25;
                item.HasAudio = info.Contains("Audio:");
            }
            var still = path;
            if (item.IsVideo || !CanRead(path))
            {
                // first frame of a video, or a picture format Windows cannot open (WebP, HEIC...)
                still = path + ".png";
                if (Ffmpeg == null || !Frame(path, 0, still))
                    throw new InvalidDataException("Could not read " + name + ". Is it a picture or video?");
                if (!item.IsVideo) item.Path = still;
            }
            using (var bmp = Engine.LoadOriented(still))
            {
                item.Width = bmp.Width; item.Height = bmp.Height;
                double s = 320.0 / Math.Max(bmp.Width, bmp.Height);
                using (var small = Place(bmp, Math.Max(1, (int)(bmp.Width * s)), Math.Max(1, (int)(bmp.Height * s)), true))
                    small.Save(item.Thumb, ImageFormat.Jpeg);
            }
            return item;
        }

        static bool CanRead(string path)
        {
            try { using (var b = Engine.LoadOriented(path)) return true; }
            catch (Exception) { return false; }
        }

        static bool Frame(string video, double time, string to)
        {
            if (File.Exists(to)) File.Delete(to);
            Run("-ss " + time.ToString("0.###", Inv) + " -i " + Quote(video) + " -frames:v 1 -y " + Quote(to));
            return File.Exists(to);
        }

        // Scales a picture onto a w x h canvas, cropping (fill) or bordering (fit).
        static Bitmap Place(Bitmap src, int w, int h, bool fill)
        {
            var canvas = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(canvas))
            using (var attr = new ImageAttributes())
            {
                g.Clear(Color.Black);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                attr.SetWrapMode(WrapMode.TileFlipXY);
                double sx = w / (double)src.Width, sy = h / (double)src.Height;
                double s = fill ? Math.Max(sx, sy) : Math.Min(sx, sy);
                int dw = (int)Math.Ceiling(src.Width * s), dh = (int)Math.Ceiling(src.Height * s);
                g.DrawImage(src, new Rectangle((w - dw) / 2, (h - dh) / 2, dw, dh), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attr);
            }
            return canvas;
        }

        public static Lab Still(Item item, double time, int w, int h, bool fill)
        {
            string path = item.Path, temp = null;
            if (item.IsVideo)
            {
                temp = item.Path + ".at.png";
                double t = item.Duration > 0.2 ? time % (item.Duration - 0.1) : 0;
                if (!Frame(item.Path, t, temp) && !Frame(item.Path, 0, temp)) throw new InvalidDataException("Could not read a frame of " + item.Name);
                path = temp;
            }
            using (var src = Engine.LoadOriented(path))
            using (var placed = Place(src, w, h, fill))
                return Engine.ToLab(placed);
        }

        // Streams a video as raw frames at the output size, looping when it runs out.
        public class Reader : IDisposable
        {
            readonly Process p;
            readonly byte[] buffer;
            readonly int w, h;
            readonly string name;

            public Reader(Item item, int width, int height, double fps, bool fill)
            {
                w = width; h = height; name = item.Name;
                buffer = new byte[w * h * 3];
                string size = w + ":" + h;
                string fit = fill
                    ? "scale=" + size + ":force_original_aspect_ratio=increase,crop=" + size
                    : "scale=" + size + ":force_original_aspect_ratio=decrease,pad=" + size + ":(ow-iw)/2:(oh-ih)/2";
                p = Start("-loglevel error -stream_loop -1 -i " + Quote(item.Path) + " -an -vf \"fps=" + fps.ToString("0.###", Inv) + "," + fit
                    + "\" -pix_fmt bgr24 -f rawvideo -", false, true);
                p.ErrorDataReceived += (s, e) => { };
                p.BeginErrorReadLine();
            }

            public Lab Next()
            {
                var stream = p.StandardOutput.BaseStream;
                int got = 0;
                while (got < buffer.Length)
                {
                    int n = stream.Read(buffer, got, buffer.Length - got);
                    if (n <= 0) throw new InvalidDataException("Could not decode " + name);
                    got += n;
                }
                return Engine.FromBgr(buffer, w, h, w * 3);
            }

            public void Dispose()
            {
                try { if (!p.HasExited) p.Kill(); } catch (InvalidOperationException) { }
                p.Dispose();
            }
        }

        // Encodes raw frames to an MP4 that phones can play.
        public class Writer : IDisposable
        {
            readonly Process p;
            readonly byte[] buffer;
            readonly StringBuilder log = new StringBuilder();

            public Writer(string path, int w, int h, double fps, double seconds, Item audio)
            {
                buffer = new byte[w * h * 3];
                var args = "-loglevel error -f rawvideo -pix_fmt bgr24 -s " + w + "x" + h + " -r " + fps.ToString("0.###", Inv) + " -i - ";
                if (audio != null) args += "-i " + Quote(audio.Path) + " -map 0:v:0 -map 1:a:0 -c:a aac -b:a 160k -af apad -shortest ";
                args += "-c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p -movflags +faststart -t " + seconds.ToString("0.###", Inv) + " -y " + Quote(path);
                p = Start(args, true, false);
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (log) log.AppendLine(e.Data); };
                p.BeginErrorReadLine();
            }

            public void Write(Lab frame)
            {
                Engine.ToBgr(frame, buffer, frame.W * 3);
                try { p.StandardInput.BaseStream.Write(buffer, 0, buffer.Length); }
                catch (IOException) { Fail(); }
            }

            public void Finish()
            {
                p.StandardInput.Close();
                p.WaitForExit();
                if (p.ExitCode != 0) Fail();
            }

            void Fail()
            {
                p.WaitForExit(3000);
                lock (log) throw new IOException("FFmpeg could not write the video. " + log.ToString().Trim());
            }

            public void Dispose()
            {
                try { if (!p.HasExited) p.Kill(); } catch (InvalidOperationException) { }
                p.Dispose();
            }
        }
    }
}
