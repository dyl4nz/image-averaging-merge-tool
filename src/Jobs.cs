// Turns a request (layers + settings) into a preview picture or a saved result.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace ImageMerge
{
    public class Layer
    {
        public Item Item;
        public double Weight;
    }

    public class Request
    {
        public List<Layer> Layers = new List<Layer>();   // the first one is the base
        public MergeOptions Options = new MergeOptions();
        public int MaxSide = 2000;
        public double Fps = 30, Seconds = 15, Time = 0, Motion = 0.35;
        public bool Audio = true, Jpeg = true;

        public bool IsVideo { get { return Layers.Any(l => l.Item.IsVideo); } }

        public void Size(int maxSide, bool even, out int w, out int h)
        {
            var b = Layers[0].Item;
            double s = Math.Min(1.0, maxSide / (double)Math.Max(b.Width, b.Height));
            w = Math.Max(2, (int)Math.Round(b.Width * s));
            h = Math.Max(2, (int)Math.Round(b.Height * s));
            if (even) { w &= ~1; h &= ~1; }
        }

        // A video base sets the length; otherwise the longest video overlay does.
        public double Length
        {
            get
            {
                var b = Layers[0].Item;
                double d = b.IsVideo ? b.Duration : Layers.Where(l => l.Item.IsVideo).Max(l => l.Item.Duration);
                if (d <= 0) d = 5;
                return Math.Min(d, Seconds);
            }
        }
    }

    public class Job
    {
        public string Id, State = "waiting", File, Error;
        public int Done, Total = 1;
        public volatile bool Cancel;
    }

    public static class Jobs
    {
        // One blend at a time keeps memory in check.
        static readonly object EngineLock = new object();
        static readonly object QueueLock = new object();
        static readonly Dictionary<string, Job> All = new Dictionary<string, Job>();

        public static Bitmap Preview(Request r, int maxSide)
        {
            int w, h;
            r.Size(maxSide, false, out w, out h);
            lock (EngineLock)
            {
                var sources = r.Layers.Where(l => l.Weight > 0).Select(l =>
                {
                    Lab cache = null;
                    return new Source { Weight = l.Weight, Get = () => cache ?? (cache = Media.Still(l.Item, r.Time, w, h, r.Options.Fill)) };
                }).ToList();
                var state = new BlendState();
                if (r.IsVideo && r.Motion > 0) { state.Moving = true; state.Travel = r.Time * r.Motion; }
                return Engine.ToBitmap(Engine.Blend(sources, r.Options, state));
            }
        }

        public static Job Find(string id)
        {
            lock (All) { Job j; return All.TryGetValue(id ?? "", out j) ? j : null; }
        }

        public static Job Start(Request r, string folder)
        {
            var job = new Job { Id = Guid.NewGuid().ToString("N") };
            lock (All) All[job.Id] = job;
            var thread = new Thread(() =>
            {
                lock (QueueLock)
                {
                    string path = null;
                    try
                    {
                        if (job.Cancel) throw new OperationCanceledException();
                        job.State = "working";
                        var ext = r.IsVideo ? ".mp4" : r.Jpeg ? ".jpg" : ".png";
                        var stem = "merge-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                        var name = stem + ext;
                        for (int i = 2; System.IO.File.Exists(System.IO.Path.Combine(folder, name)); i++) name = stem + "-" + i + ext;
                        path = System.IO.Path.Combine(folder, name);
                        if (r.IsVideo) Video(r, job, path); else Image(r, job, path);
                        job.File = name;
                        job.State = "done";
                    }
                    catch (Exception e)
                    {
                        while (e is AggregateException) e = e.InnerException;
                        job.Error = e is OutOfMemoryException ? "The PC ran out of memory. Pick a smaller size." : e.Message;
                        job.State = e is OperationCanceledException ? "cancelled" : "failed";
                        try { if (path != null) System.IO.File.Delete(path); } catch (IOException) { }
                    }
                }
            });
            thread.IsBackground = true;
            thread.Start();
            return job;
        }

        static void Image(Request r, Job job, string path)
        {
            int w, h;
            r.Size(r.MaxSide, false, out w, out h);
            var active = r.Layers.Where(l => l.Weight > 0).ToList();
            job.Total = active.Count;
            // loaded on demand so that many large photos need not all sit in memory
            var sources = active.Select(l => new Source
            {
                Weight = l.Weight,
                Get = () =>
                {
                    if (job.Cancel) throw new OperationCanceledException();
                    job.Done = Math.Min(job.Total, job.Done + 1);
                    return Media.Still(l.Item, 0, w, h, r.Options.Fill);
                }
            }).ToList();
            lock (EngineLock)
            using (var bmp = Engine.ToBitmap(Engine.Blend(sources, r.Options, new BlendState())))
            {
                if (!path.EndsWith(".jpg")) { bmp.Save(path, ImageFormat.Png); return; }
                var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                using (var p = new EncoderParameters(1))
                {
                    p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 95L);
                    bmp.Save(path, codec, p);
                }
            }
        }

        static void Video(Request r, Job job, string path)
        {
            int w, h;
            r.Size(Math.Min(r.MaxSide, 1920), true, out w, out h);
            var active = r.Layers.Where(l => l.Weight > 0).ToList();
            if (active.Count == 0) throw new ArgumentException("Every layer is at 0% strength.");
            var lead = r.Layers.FirstOrDefault(l => l.Item.IsVideo).Item;
            double fps = Math.Max(1, Math.Min(r.Fps, lead.Fps > 0 ? lead.Fps : 30));
            double seconds = r.Length;
            job.Total = Math.Max(1, (int)Math.Round(seconds * fps));
            var audio = r.Audio ? r.Layers.Select(l => l.Item).FirstOrDefault(i => i.HasAudio) : null;

            var readers = new List<Media.Reader>();
            try
            {
                var current = new Lab[active.Count];
                var sources = new List<Source>();
                var videos = new Media.Reader[active.Count];
                for (int i = 0; i < active.Count; i++)
                {
                    int k = i;
                    var item = active[k].Item;
                    if (item.IsVideo) readers.Add(videos[k] = new Media.Reader(item, w, h, fps, r.Options.Fill));
                    else current[k] = Media.Still(item, 0, w, h, r.Options.Fill);
                    sources.Add(new Source { Weight = active[k].Weight, Get = () => current[k] });
                }
                var state = new BlendState { Moving = r.Motion > 0 };
                using (var writer = new Media.Writer(path, w, h, fps, seconds, audio))
                {
                    for (int f = 0; f < job.Total; f++)
                    {
                        if (job.Cancel) throw new OperationCanceledException();
                        for (int k = 0; k < active.Count; k++) if (videos[k] != null) current[k] = videos[k].Next();
                        Lab frame;
                        state.Travel = f / fps * r.Motion;
                        lock (EngineLock) frame = Engine.Blend(sources, r.Options, state);
                        writer.Write(frame);
                        job.Done = f + 1;
                    }
                    writer.Finish();
                }
            }
            finally
            {
                foreach (var reader in readers) reader.Dispose();
            }
        }
    }
}
