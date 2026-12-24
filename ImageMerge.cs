// Image Merge: blends several pictures without the usual brown/grey "mud".
// Build (Windows):  C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /optimize+ ImageMerge.cs
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ImageMerge
{
    public enum MergeMode { Vivid, Detail, Patchwork, Plain }

    public class MergeOptions
    {
        public MergeMode Mode = MergeMode.Vivid;
        public double Boost = 1.0;      // 0..2
        public int MaxSide = 2000;
        public bool Fill = true;        // crop to fill, otherwise fit with borders
        public int Seed = 1;
    }

    // Colours are handled in OKLab: L = lightness, a/b = colour. That lets us
    // average the pictures and then put back the colour strength and contrast
    // which averaging cancels out.
    class Lab
    {
        public readonly int W, H;
        public float[] L, A, B;
        public Lab(int w, int h) { W = w; H = h; L = new float[w * h]; A = new float[w * h]; B = new float[w * h]; }
    }

    public static class Engine
    {
        static readonly float[] ToLinear = BuildToLinear();
        static float[] BuildToLinear()
        {
            var t = new float[256];
            for (int i = 0; i < 256; i++)
            {
                double c = i / 255.0;
                t[i] = (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
            }
            return t;
        }

        static byte ToSrgb(double c)
        {
            if (c <= 0) return 0;
            if (c >= 1) return 255;
            double v = c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
            return (byte)(v * 255 + 0.5);
        }

        public static Bitmap LoadOriented(string path)
        {
            using (var ms = new MemoryStream(File.ReadAllBytes(path)))
            using (var img = Image.FromStream(ms))
            {
                int orientation = 1;
                if (Array.IndexOf(img.PropertyIdList, 0x0112) >= 0)
                    orientation = BitConverter.ToUInt16(img.GetPropertyItem(0x0112).Value, 0);
                var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    g.DrawImage(img, new Rectangle(0, 0, img.Width, img.Height));
                }
                RotateFlipType[] turns = {
                    RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipX,
                    RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX, RotateFlipType.Rotate90FlipX,
                    RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone };
                if (orientation > 1 && orientation < 9) bmp.RotateFlip(turns[orientation]);
                return bmp;
            }
        }

        static Lab LoadLab(string path, ref int w, ref int h, MergeOptions o)
        {
            using (var src = LoadOriented(path))
            {
                if (w == 0) // the first picture sets the output size
                {
                    double s = Math.Min(1.0, o.MaxSide / (double)Math.Max(src.Width, src.Height));
                    w = Math.Max(1, (int)Math.Round(src.Width * s));
                    h = Math.Max(1, (int)Math.Round(src.Height * s));
                }
                using (var canvas = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(canvas))
                    using (var attr = new ImageAttributes())
                    {
                        g.Clear(Color.Black);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        attr.SetWrapMode(WrapMode.TileFlipXY);
                        double sx = w / (double)src.Width, sy = h / (double)src.Height;
                        double s = o.Fill ? Math.Max(sx, sy) : Math.Min(sx, sy);
                        int dw = (int)Math.Ceiling(src.Width * s), dh = (int)Math.Ceiling(src.Height * s);
                        g.DrawImage(src, new Rectangle((w - dw) / 2, (h - dh) / 2, dw, dh),
                                    0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attr);
                    }
                    return ToLab(canvas);
                }
            }
        }

        static Lab ToLab(Bitmap bmp)
        {
            int w = bmp.Width, h = bmp.Height;
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            var px = new byte[data.Stride * h];
            Marshal.Copy(data.Scan0, px, 0, px.Length);
            int stride = data.Stride;
            bmp.UnlockBits(data);
            var lab = new Lab(w, h);
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    int p = y * stride + x * 3, i = y * w + x;
                    double b = ToLinear[px[p]], g = ToLinear[px[p + 1]], r = ToLinear[px[p + 2]];
                    double l = Math.Pow(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b, 1.0 / 3);
                    double m = Math.Pow(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b, 1.0 / 3);
                    double s = Math.Pow(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b, 1.0 / 3);
                    lab.L[i] = (float)(0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s);
                    lab.A[i] = (float)(1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s);
                    lab.B[i] = (float)(0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
                }
            });
            return lab;
        }

        static Bitmap ToBitmap(Lab lab)
        {
            int w = lab.W, h = lab.H;
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            var px = new byte[data.Stride * h];
            int stride = data.Stride;
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    int p = y * stride + x * 3, i = y * w + x;
                    double L = lab.L[i], A = lab.A[i], B = lab.B[i];
                    double l = L + 0.3963377774 * A + 0.2158037573 * B;
                    double m = L - 0.1055613458 * A - 0.0638541728 * B;
                    double s = L - 0.0894841775 * A - 1.2914855480 * B;
                    l = l * l * l; m = m * m * m; s = s * s * s;
                    px[p + 2] = ToSrgb(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s);
                    px[p + 1] = ToSrgb(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s);
                    px[p] = ToSrgb(-0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s);
                }
            });
            Marshal.Copy(px, 0, data.Scan0, px.Length);
            bmp.UnlockBits(data);
            return bmp;
        }

        static void MeanStd(float[] v, out double mean, out double std)
        {
            double s = 0, q = 0;
            for (int i = 0; i < v.Length; i++) { s += v[i]; q += (double)v[i] * v[i]; }
            mean = s / v.Length;
            std = Math.Sqrt(Math.Max(0, q / v.Length - mean * mean));
        }

        public static Bitmap Merge(IList<string> paths, MergeOptions o, Action<int, int> progress)
        {
            if (paths.Count == 0) throw new ArgumentException("Add some images first.");
            if (o.Mode == MergeMode.Plain) return PlainAverage(paths, o, progress);

            int w = 0, h = 0, n = paths.Count;
            Lab output = null;
            float[] sumW = null, sumCW = null, sumA = null, sumB = null, sumC = null;
            float[][] detail = null;
            float[] baseSum = null;
            var rnd = new Random(o.Seed);
            double targetStd = 0;

            for (int k = 0; k < n; k++)
            {
                if (progress != null) progress(k + 1, n);
                Lab img;
                try { img = LoadLab(paths[k], ref w, ref h, o); }
                catch (Exception e) { throw new IOException("Could not read " + Path.GetFileName(paths[k]) + ": " + e.Message); }

                if (output == null)
                {
                    output = new Lab(w, h);
                    int c = w * h;
                    sumW = new float[c]; sumCW = new float[c]; sumA = new float[c]; sumB = new float[c]; sumC = new float[c];
                }
                double mean, std;
                MeanStd(img.L, out mean, out std);
                targetStd += std / n;

                float[] region = o.Mode == MergeMode.Patchwork ? Noise(w, h, n, rnd) : null;

                // Take most of each picture's overall tint out first; stacked warm tints are
                // what turn a blend brown. Patchwork keeps the original colours.
                float castA = 0, castB = 0;
                float[] salience = null;
                if (region == null)
                {
                    double ma, mb, unused;
                    MeanStd(img.A, out ma, out unused);
                    MeanStd(img.B, out mb, out unused);
                    double cast = 0.75 * Math.Min(1.0, o.Boost);
                    castA = (float)(cast * ma); castB = (float)(cast * mb);
                    var c = new float[w * h];
                    for (int i = 0; i < c.Length; i++)
                    {
                        float a = img.A[i] - castA, b = img.B[i] - castB;
                        c[i] = (float)Math.Sqrt(a * a + b * b);
                    }
                    salience = Blur(c, w, h, 3);
                }

                Parallel.For(0, w * h, i =>
                {
                    float a = img.A[i] - castA, b = img.B[i] - castB;
                    float chroma = (float)Math.Sqrt(a * a + b * b);
                    // The most colourful picture in each area decides the colour there.
                    float cw = 0;
                    if (salience != null)
                    {
                        float q = salience[i] * 10f;
                        cw = q * q * q * q + 1e-6f;
                    }
                    float lw = 1f;
                    if (region != null)
                    {
                        lw = (float)Math.Exp(14 * region[i]);
                        cw = lw;
                    }
                    else if (o.Mode == MergeMode.Vivid)
                    {
                        // Distinctive lights and darks count for more than mid-grey.
                        float d = img.L[i] - (float)mean;
                        lw = 0.03f + d * d;
                    }
                    output.L[i] += lw * img.L[i];
                    sumW[i] += lw;
                    sumA[i] += cw * a;
                    sumB[i] += cw * b;
                    sumCW[i] += cw;
                    sumC[i] += cw * chroma;
                });

                if (o.Mode == MergeMode.Detail) AddPyramid(img.L, w, h, ref baseSum, ref detail);
            }

            for (int i = 0; i < w * h; i++) output.L[i] /= sumW[i];
            if (o.Mode == MergeMode.Detail) output.L = Collapse(baseSum, detail, w, h, n);

            // Put back the contrast that averaging removed.
            double m0, s0;
            MeanStd(output.L, out m0, out s0);
            double contrast = Math.Max(1.0, Math.Min(2.2, targetStd / Math.Max(s0, 1e-4)));
            contrast = 1 + (contrast - 1) * o.Boost;

            Parallel.For(0, w * h, i =>
            {
                output.L[i] = (float)SoftClip(m0 + (output.L[i] - m0) * contrast);
                double a = sumA[i] / sumCW[i], b = sumB[i] / sumCW[i];
                double have = Math.Sqrt(a * a + b * b);
                double want = sumC[i] / sumCW[i];
                // Opposite hues cancel towards grey: restore the typical colour strength.
                double gain = Math.Min(2.5, want / Math.Max(have, 1e-5));
                gain = Math.Max(0, 1 + (gain - 1) * o.Boost) * (1 + 0.15 * o.Boost);
                output.A[i] = (float)(a * gain);
                output.B[i] = (float)(b * gain);
            });
            return ToBitmap(output);
        }

        // Rolls off values near black and white instead of clipping them flat.
        static double SoftClip(double v)
        {
            const double knee = 0.12;
            if (v > 1 - knee) return 1 - knee * Math.Exp(-(v - (1 - knee)) / knee);
            if (v < knee) return knee * Math.Exp((v - knee) / knee);
            return v;
        }

        static Bitmap PlainAverage(IList<string> paths, MergeOptions o, Action<int, int> progress)
        {
            int w = 0, h = 0, n = paths.Count;
            Lab sum = null;
            for (int k = 0; k < n; k++)
            {
                if (progress != null) progress(k + 1, n);
                var img = LoadLab(paths[k], ref w, ref h, o);
                if (sum == null) sum = new Lab(w, h);
                for (int i = 0; i < w * h; i++) { sum.L[i] += img.L[i] / n; sum.A[i] += img.A[i] / n; sum.B[i] += img.B[i] / n; }
            }
            return ToBitmap(sum);
        }

        static float[] Blur(float[] plane, int w, int h, int levels)
        {
            var ws = new List<int> { w }; var hs = new List<int> { h };
            var cur = plane;
            for (int l = 0; l < levels && Math.Min(ws[l], hs[l]) > 4; l++)
            {
                ws.Add((ws[l] + 1) / 2); hs.Add((hs[l] + 1) / 2);
                cur = Down(cur, ws[l], hs[l], ws[l + 1], hs[l + 1]);
            }
            for (int l = ws.Count - 2; l >= 0; l--) cur = Up(cur, ws[l + 1], hs[l + 1], ws[l], hs[l]);
            return cur;
        }

        // Smooth random blobs in 0..1, one field per picture.
        static float[] Noise(int w, int h, int n, Random rnd)
        {
            double cell = Math.Max(w, h) / (1.5 + Math.Sqrt(n));
            int gw = (int)(w / cell) + 2, gh = (int)(h / cell) + 2;
            var grid = new float[gw * gh];
            for (int i = 0; i < grid.Length; i++) grid[i] = (float)rnd.NextDouble();
            var f = new float[w * h];
            Parallel.For(0, h, y =>
            {
                double gy = y / cell; int y0 = (int)gy; double ty = gy - y0; ty = ty * ty * (3 - 2 * ty);
                for (int x = 0; x < w; x++)
                {
                    double gx = x / cell; int x0 = (int)gx; double tx = gx - x0; tx = tx * tx * (3 - 2 * tx);
                    int p = y0 * gw + x0;
                    double top = grid[p] + (grid[p + 1] - grid[p]) * tx;
                    double bot = grid[p + gw] + (grid[p + gw + 1] - grid[p + gw]) * tx;
                    f[y * w + x] = (float)(top + (bot - top) * ty);
                }
            });
            return f;
        }

        // ---- Detail fusion: keep the strongest edge/texture found in any picture ----

        const int Levels = 6;

        static void Sizes(int w, int h, out int[] ws, out int[] hs)
        {
            var lw = new List<int> { w }; var lh = new List<int> { h };
            while (lw.Count < Levels && Math.Min(w, h) > 8) { w = (w + 1) / 2; h = (h + 1) / 2; lw.Add(w); lh.Add(h); }
            ws = lw.ToArray(); hs = lh.ToArray();
        }

        static float[] Down(float[] s, int w, int h, int nw, int nh)
        {
            float[] k = { 1 / 16f, 4 / 16f, 6 / 16f, 4 / 16f, 1 / 16f };
            var tmp = new float[nw * h];
            var d = new float[nw * nh];
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < nw; x++)
                    for (int j = -2; j <= 2; j++)
                        tmp[y * nw + x] += k[j + 2] * s[y * w + Math.Max(0, Math.Min(w - 1, 2 * x + j))];
            });
            Parallel.For(0, nh, y =>
            {
                for (int x = 0; x < nw; x++)
                    for (int j = -2; j <= 2; j++)
                        d[y * nw + x] += k[j + 2] * tmp[Math.Max(0, Math.Min(h - 1, 2 * y + j)) * nw + x];
            });
            return d;
        }

        static float[] Up(float[] s, int sw, int sh, int w, int h)
        {
            var d = new float[w * h];
            Parallel.For(0, h, y =>
            {
                int y0 = y / 2, y1 = Math.Min(sh - 1, y0 + (y & 1));
                for (int x = 0; x < w; x++)
                {
                    int x0 = x / 2, x1 = Math.Min(sw - 1, x0 + (x & 1));
                    d[y * w + x] = 0.25f * (s[y0 * sw + x0] + s[y0 * sw + x1] + s[y1 * sw + x0] + s[y1 * sw + x1]);
                }
            });
            return d;
        }

        static void AddPyramid(float[] plane, int w, int h, ref float[] baseSum, ref float[][] detail)
        {
            int[] ws, hs;
            Sizes(w, h, out ws, out hs);
            if (detail == null) detail = new float[ws.Length - 1][];
            var cur = plane;
            for (int l = 0; l < ws.Length - 1; l++)
            {
                var next = Down(cur, ws[l], hs[l], ws[l + 1], hs[l + 1]);
                var up = Up(next, ws[l + 1], hs[l + 1], ws[l], hs[l]);
                if (detail[l] == null) detail[l] = new float[cur.Length];
                for (int i = 0; i < cur.Length; i++)
                {
                    float d = cur[i] - up[i];
                    if (Math.Abs(d) > Math.Abs(detail[l][i])) detail[l][i] = d;
                }
                cur = next;
            }
            if (baseSum == null) baseSum = new float[cur.Length];
            for (int i = 0; i < cur.Length; i++) baseSum[i] += cur[i];
        }

        static float[] Collapse(float[] baseSum, float[][] detail, int w, int h, int n)
        {
            int[] ws, hs;
            Sizes(w, h, out ws, out hs);
            var cur = new float[baseSum.Length];
            for (int i = 0; i < cur.Length; i++) cur[i] = baseSum[i] / n;
            for (int l = ws.Length - 2; l >= 0; l--)
            {
                cur = Up(cur, ws[l + 1], hs[l + 1], ws[l], hs[l]);
                for (int i = 0; i < cur.Length; i++) cur[i] += detail[l][i];
            }
            return cur;
        }
    }

    public class MainForm : Form
    {
        readonly List<string> paths = new List<string>();
        readonly ListBox list = new ListBox();
        readonly ComboBox mode = new ComboBox(), size = new ComboBox();
        readonly TrackBar boost = new TrackBar();
        readonly CheckBox fill = new CheckBox();
        readonly Button merge = new Button(), save = new Button(), shuffle = new Button();
        readonly PictureBox preview = new PictureBox();
        readonly Label status = new Label(), help = new Label(), boostLabel = new Label();
        int seed = 1;
        bool busy;

        static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" };
        static readonly string[] Explanations = {
            "Blends everything evenly, then restores colour and contrast. A good default.",
            "Keeps the sharpest edges and textures from every picture. Crisp double exposure.",
            "Each area mostly comes from one picture, with soft transitions. Best for many images.",
            "Ordinary pixel average (the muddy one), for comparison." };

        public MainForm()
        {
            Text = "Image Merge";
            ClientSize = new Size(1040, 660);
            MinimumSize = new Size(800, 620);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);
            AllowDrop = true;

            var side = new Panel { Dock = DockStyle.Left, Width = 290 };
            var add = Btn("Add images...", 12, 12, 130);
            var remove = Btn("Remove", 148, 12, 62);
            var clear = Btn("Clear", 216, 12, 62);
            list.SetBounds(12, 48, 266, 190);
            list.SelectionMode = SelectionMode.MultiExtended;
            list.HorizontalScrollbar = true;
            list.IntegralHeight = false;
            var hint = Lbl("Drag and drop works too. The first image sets the size and shape.", 12, 242, 36);
            var up = Btn("Move to top", 12, 280, 130);

            var l1 = Lbl("Merge style", 12, 320, 18);
            mode.SetBounds(12, 340, 266, 24);
            mode.DropDownStyle = ComboBoxStyle.DropDownList;
            mode.Items.AddRange(new object[] { "Vivid blend", "Detail fusion", "Soft patchwork", "Plain average" });
            help.SetBounds(12, 368, 266, 36);
            mode.SelectedIndexChanged += (s, e) =>
            {
                help.Text = Explanations[mode.SelectedIndex];
                shuffle.Enabled = mode.SelectedIndex == (int)MergeMode.Patchwork;
                boost.Enabled = mode.SelectedIndex != (int)MergeMode.Plain;
            };
            mode.SelectedIndex = 0;

            boostLabel.SetBounds(12, 410, 266, 18);
            boost.SetBounds(8, 430, 274, 45);
            boost.Minimum = 0; boost.Maximum = 200; boost.TickFrequency = 50; boost.Value = 100;
            boost.ValueChanged += (s, e) => boostLabel.Text = "Colour and contrast boost: " + boost.Value + "%";
            boostLabel.Text = "Colour and contrast boost: 100%";

            var l2 = Lbl("Max output size (longest side)", 12, 480, 18);
            size.SetBounds(12, 500, 130, 24);
            size.DropDownStyle = ComboBoxStyle.DropDownList;
            size.Items.AddRange(new object[] { "1080", "2000", "4000" });
            size.SelectedIndex = 1;
            fill.Text = "Crop to fill";
            fill.Checked = true;
            fill.SetBounds(160, 501, 118, 22);

            merge.Text = "Merge"; merge.SetBounds(12, 538, 170, 34);
            shuffle.Text = "Shuffle"; shuffle.SetBounds(188, 538, 90, 34);
            shuffle.Enabled = false;
            save.Text = "Save result..."; save.SetBounds(12, 578, 266, 30);
            save.Enabled = false;

            side.Controls.AddRange(new Control[] { add, remove, clear, list, hint, up, l1, mode, help,
                boostLabel, boost, l2, size, fill, merge, shuffle, save });

            preview.Dock = DockStyle.Fill;
            preview.SizeMode = PictureBoxSizeMode.Zoom;
            preview.BackColor = Color.FromArgb(32, 32, 34);
            status.Dock = DockStyle.Bottom;
            status.Height = 24;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.Text = "Add two or more images, then press Merge.";

            Controls.Add(preview);
            Controls.Add(side);
            Controls.Add(status);

            add.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Multiselect = true, Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff|All files|*.*" })
                    if (d.ShowDialog(this) == DialogResult.OK) AddFiles(d.FileNames);
            };
            remove.Click += (s, e) =>
            {
                for (int i = list.SelectedIndices.Count - 1; i >= 0; i--) paths.RemoveAt(list.SelectedIndices[i]);
                RefreshList();
            };
            clear.Click += (s, e) => { paths.Clear(); RefreshList(); };
            up.Click += (s, e) =>
            {
                int i = list.SelectedIndex;
                if (i <= 0) return;
                var p = paths[i]; paths.RemoveAt(i); paths.Insert(0, p);
                RefreshList();
                list.SetSelected(0, true);
            };
            merge.Click += (s, e) => RunMerge();
            shuffle.Click += (s, e) => { seed++; RunMerge(); };
            save.Click += (s, e) => SaveResult();

            DragEventHandler enter = (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragEventHandler drop = (s, e) => { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null) AddFiles(f); };
            foreach (Control c in new Control[] { this, list, preview })
            {
                c.AllowDrop = true;
                c.DragEnter += enter;
                c.DragDrop += drop;
            }
        }

        static Button Btn(string text, int x, int y, int w)
        {
            var b = new Button { Text = text };
            b.SetBounds(x, y, w, 28);
            return b;
        }

        static Label Lbl(string text, int x, int y, int h)
        {
            var l = new Label { Text = text };
            l.SetBounds(x, y, 266, h);
            return l;
        }

        public void AddFiles(IEnumerable<string> files)
        {
            foreach (var f in files)
                if (Array.IndexOf(Extensions, Path.GetExtension(f).ToLowerInvariant()) >= 0 && !paths.Contains(f))
                    paths.Add(f);
            RefreshList();
        }

        void RefreshList()
        {
            list.Items.Clear();
            foreach (var p in paths) list.Items.Add(Path.GetFileName(p));
            status.Text = paths.Count + " image(s).";
        }

        void RunMerge()
        {
            if (busy) return;
            if (paths.Count < 2) { MessageBox.Show(this, "Add at least two images.", Text); return; }
            var options = new MergeOptions
            {
                Mode = (MergeMode)mode.SelectedIndex,
                Boost = boost.Value / 100.0,
                MaxSide = int.Parse((string)size.SelectedItem),
                Fill = fill.Checked,
                Seed = seed
            };
            var files = paths.ToArray();
            busy = true;
            merge.Enabled = save.Enabled = false;
            UseWaitCursor = true;
            status.Text = "Working...";
            var worker = new Thread(() =>
            {
                Bitmap result = null;
                string error = null;
                try
                {
                    result = Engine.Merge(files, options, (k, n) =>
                        BeginInvoke((Action)(() => status.Text = "Merging image " + k + " of " + n + "...")));
                }
                catch (OutOfMemoryException) { error = "Out of memory. Choose a smaller output size."; }
                catch (AggregateException e) { error = e.InnerException.Message; }
                catch (Exception e) { error = e.Message; }
                BeginInvoke((Action)(() => Finished(result, error)));
            });
            worker.IsBackground = true;
            worker.Start();
        }

        void Finished(Bitmap result, string error)
        {
            busy = false;
            merge.Enabled = true;
            UseWaitCursor = false;
            if (error != null)
            {
                status.Text = error;
                save.Enabled = preview.Image != null;
                MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var old = preview.Image;
            preview.Image = result;
            if (old != null) old.Dispose();
            save.Enabled = true;
            status.Text = "Done: " + result.Width + " x " + result.Height + " pixels.";
        }

        void SaveResult()
        {
            using (var d = new SaveFileDialog { Filter = "PNG|*.png|JPEG|*.jpg", FileName = "merged.png", DefaultExt = "png" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    Program.Save((Bitmap)preview.Image, d.FileName);
                    status.Text = "Saved " + d.FileName;
                }
                catch (Exception e) { MessageBox.Show(this, "Could not save: " + e.Message, Text); }
            }
        }
    }

    static class Program
    {
        public static void Save(Bitmap bmp, string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext != ".jpg" && ext != ".jpeg") { bmp.Save(path, ImageFormat.Png); return; }
            foreach (var codec in ImageCodecInfo.GetImageEncoders())
                if (codec.FormatID == ImageFormat.Jpeg.Guid)
                    using (var p = new EncoderParameters(1))
                    {
                        p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 95L);
                        bmp.Save(path, codec, p);
                        return;
                    }
        }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var form = new MainForm();
            if (args.Length > 0) form.AddFiles(args); // "drag files onto the exe"
            Application.Run(form);
        }
    }
}
