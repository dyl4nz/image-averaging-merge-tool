// Blending engine: takes one frame from each layer and returns one blended frame.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ImageMerge
{
    // The first five are "smart" styles that restore colour and contrast.
    public enum MergeMode { Vivid, Detail, Patchwork, Stripes, Rings, Plain, Exposure, Median, Lighten, Darken, Screen, Standout }

    public class MergeOptions
    {
        public MergeMode Mode = MergeMode.Vivid;
        public double Boost = 1.0;      // 0..2
        public bool Fill = true;        // crop to fill, otherwise fit with borders
        public int Seed = 1;
    }

    // One picture (or one video frame) taking part in a blend.
    public class Source
    {
        public Func<Lab> Get;
        public double Weight = 1.0;
    }

    // Kept across the frames of a video so the masks stay still and the
    // exposure does not flicker.
    public class BlendState
    {
        // For video: how far the moving styles have travelled by this frame.
        public bool Moving;
        public double Travel;
        internal readonly Dictionary<int, double> MaskTravel = new Dictionary<int, double>();
        internal readonly Dictionary<int, float[]> Masks = new Dictionary<int, float[]>();
        internal readonly Dictionary<string, double> Smooth = new Dictionary<string, double>();

        internal double Ease(string key, double value)
        {
            double old;
            if (Smooth.TryGetValue(key, out old)) value = old * 0.85 + value * 0.15;
            Smooth[key] = value;
            return value;
        }
    }

    // Colours are handled in OKLab: L = lightness, a/b = colour. That lets us
    // average the pictures and then put back the colour strength and contrast
    // which averaging cancels out.
    public class Lab
    {
        public readonly int W, H;
        public float[] L, A, B;
        public Lab(int w, int h) { W = w; H = h; L = new float[w * h]; A = new float[w * h]; B = new float[w * h]; }
    }

    public static partial class Engine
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

        public static Lab ToLab(Bitmap bmp)
        {
            int w = bmp.Width, h = bmp.Height;
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            var px = new byte[data.Stride * h];
            Marshal.Copy(data.Scan0, px, 0, px.Length);
            int stride = data.Stride;
            bmp.UnlockBits(data);
            return FromBgr(px, w, h, stride);
        }

        public static Lab FromBgr(byte[] px, int w, int h, int stride)
        {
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

        public static Bitmap ToBitmap(Lab lab)
        {
            int w = lab.W, h = lab.H;
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            var px = new byte[data.Stride * h];
            ToBgr(lab, px, data.Stride);
            Marshal.Copy(px, 0, data.Scan0, px.Length);
            bmp.UnlockBits(data);
            return bmp;
        }

        public static void ToBgr(Lab lab, byte[] px, int stride)
        {
            int w = lab.W, h = lab.H;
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
        }

        static void MeanStd(float[] v, out double mean, out double std)
        {
            double s = 0, q = 0;
            for (int i = 0; i < v.Length; i++) { s += v[i]; q += (double)v[i] * v[i]; }
            mean = s / v.Length;
            std = Math.Sqrt(Math.Max(0, q / v.Length - mean * mean));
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
        static float[] Noise(int w, int h, int n, Random rnd, Random pace, double travel)
        {
            double cell = Math.Max(w, h) / (1.5 + Math.Sqrt(n));
            int gw = (int)(w / cell) + 2, gh = (int)(h / cell) + 2;
            var grid = new float[gw * gh];
            for (int i = 0; i < grid.Length; i++)
            {
                // Each grid point swings between 0 and 1 at its own pace, so the
                // patches change shape without ever washing out. At travel 0 the
                // value is just the random starting one.
                double start = rnd.NextDouble();
                double rate = (0.3 + 0.5 * pace.NextDouble()) * (pace.Next(2) == 0 ? -1 : 1);
                double p = start / 2 + travel * rate;
                grid[i] = (float)(1 - Math.Abs(2 * (p - Math.Floor(p)) - 1));
            }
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

        static void AddPyramid(float[] plane, int w, int h, float weight, ref float[] baseSum, ref float[][] detail)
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
                    float e = d * Math.Min(1f, weight);
                    if (Math.Abs(e) > Math.Abs(detail[l][i])) detail[l][i] = e;
                }
                cur = next;
            }
            if (baseSum == null) baseSum = new float[cur.Length];
            for (int i = 0; i < cur.Length; i++) baseSum[i] += cur[i] * weight;
        }

        static float[] Collapse(float[] baseSum, float[][] detail, int w, int h, double total)
        {
            int[] ws, hs;
            Sizes(w, h, out ws, out hs);
            var cur = new float[baseSum.Length];
            for (int i = 0; i < cur.Length; i++) cur[i] = (float)(baseSum[i] / total);
            for (int l = ws.Length - 2; l >= 0; l--)
            {
                cur = Up(cur, ws[l + 1], hs[l + 1], ws[l], hs[l]);
                for (int i = 0; i < cur.Length; i++) cur[i] += detail[l][i];
            }
            return cur;
        }

        // ---- Blending ----

        public static Lab Blend(IList<Source> s, MergeOptions o, BlendState state)
        {
            if (s.Count == 0) throw new ArgumentException("Every layer is at 0% strength.");
            switch (o.Mode)
            {
                case MergeMode.Plain:
                case MergeMode.Exposure: return Mean(s, o.Mode == MergeMode.Exposure);
                case MergeMode.Median: return Median(s);
                case MergeMode.Lighten:
                case MergeMode.Darken:
                case MergeMode.Screen: return Composite(s, o.Mode);
                case MergeMode.Standout: return Standout(s);
                default: return Smart(s, o, state);
            }
        }

        static bool Masked(MergeMode m)
        {
            return m == MergeMode.Patchwork || m == MergeMode.Stripes || m == MergeMode.Rings;
        }

        // Where layer k shows through, 0..1, for the styles that split up the frame.
        static float[] Mask(MergeMode mode, int k, int n, int w, int h, int seed, BlendState state)
        {
            float[] f;
            double at;
            if (state.Masks.TryGetValue(k, out f) && state.MaskTravel.TryGetValue(k, out at) && at == state.Travel) return f;
            if (mode == MergeMode.Patchwork)
                f = Noise(w, h, n, new Random(seed * 7919 + k), new Random(seed * 104729 + k), state.Travel);
            else
            {
                f = new float[w * h];
                int slot = (k + seed - 1) % n;
                bool rings = mode == MergeMode.Rings;
                double rmax = Math.Sqrt((double)w * w + (double)h * h) / 2.0;
                var mask = f;
                bool wrap = state.Moving;
                double travel = state.Travel;
                Parallel.For(0, h, y =>
                {
                    for (int x = 0; x < w; x++)
                    {
                        double t = rings
                            ? Math.Sqrt((x - w / 2.0) * (x - w / 2.0) + (y - h / 2.0) * (y - h / 2.0)) / rmax
                            : x / (double)w;
                        double d = t * n - travel - (slot + 0.5);
                        if (wrap) d -= n * Math.Floor(d / n + 0.5);   // bands leaving one side come back on the other
                        mask[y * w + x] = (float)Math.Max(0, Math.Min(1, 1 - (Math.Abs(d) - 0.35) / 0.3));
                    }
                });
            }
            state.Masks[k] = f;
            state.MaskTravel[k] = state.Travel;
            return f;
        }

        static Lab Smart(IList<Source> s, MergeOptions o, BlendState state)
        {
            int n = s.Count, w = 0, h = 0;
            Lab output = null;
            float[] sumW = null, sumCW = null, sumA = null, sumB = null, sumC = null;
            float[][] detail = null;
            float[] baseSum = null;
            double targetStd = 0, totalWeight = 0;

            for (int k = 0; k < n; k++)
            {
                Lab img = s[k].Get();
                float u = (float)s[k].Weight;
                if (output == null)
                {
                    w = img.W; h = img.H;
                    output = new Lab(w, h);
                    int c = w * h;
                    sumW = new float[c]; sumCW = new float[c]; sumA = new float[c]; sumB = new float[c]; sumC = new float[c];
                }
                double mean, std;
                MeanStd(img.L, out mean, out std);
                targetStd += std * u;
                totalWeight += u;

                float[] region = Masked(o.Mode) ? Mask(o.Mode, k, n, w, h, o.Seed, state) : null;

                // Take most of each picture's overall tint out first; stacked warm tints are
                // what turn a blend brown. The masked styles keep the original colours.
                float castA = 0, castB = 0;
                float[] salience = null;
                if (region == null)
                {
                    double ma, mb, unused;
                    MeanStd(img.A, out ma, out unused);
                    MeanStd(img.B, out mb, out unused);
                    double cast = 0.75 * Math.Min(1.0, o.Boost);
                    castA = (float)state.Ease("a" + k, cast * ma);
                    castB = (float)state.Ease("b" + k, cast * mb);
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
                    float cw = 0, lw = u;
                    if (region != null)
                    {
                        lw = u * (float)Math.Exp(14 * region[i]);
                        cw = lw;
                    }
                    else
                    {
                        // The most colourful picture in each area decides the colour there.
                        float q = salience[i] * 10f;
                        cw = u * (q * q * q * q + 1e-6f);
                        if (o.Mode == MergeMode.Vivid)
                        {
                            float d = img.L[i] - (float)mean;
                            lw = u * (0.03f + d * d);
                        }
                    }
                    output.L[i] += lw * img.L[i];
                    sumW[i] += lw;
                    sumA[i] += cw * a;
                    sumB[i] += cw * b;
                    sumCW[i] += cw;
                    sumC[i] += cw * chroma;
                });

                if (o.Mode == MergeMode.Detail) AddPyramid(img.L, w, h, u, ref baseSum, ref detail);
            }

            for (int i = 0; i < w * h; i++) output.L[i] /= sumW[i];
            if (o.Mode == MergeMode.Detail) output.L = Collapse(baseSum, detail, w, h, totalWeight);
            targetStd /= totalWeight;

            // Put back the contrast that averaging removed.
            double m0, s0;
            MeanStd(output.L, out m0, out s0);
            double contrast = Math.Max(1.0, Math.Min(2.2, targetStd / Math.Max(s0, 1e-4)));
            contrast = state.Ease("contrast", 1 + (contrast - 1) * o.Boost);
            m0 = state.Ease("mean", m0);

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
            return output;
        }
        // Rolls off values near black and white instead of clipping them flat.
        static double SoftClip(double v)
        {
            const double knee = 0.12;
            if (v > 1 - knee) return 1 - knee * Math.Exp(-(v - (1 - knee)) / knee);
            if (v < knee) return knee * Math.Exp((v - knee) / knee);
            return v;
        }
    }
}
