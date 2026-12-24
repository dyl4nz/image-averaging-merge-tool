// The straightforward averaging types.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ImageMerge
{
    public static partial class Engine
    {
        static float[] Linear(Lab x, int i)
        {
            float l = x.L[i] + 0.3963377774f * x.A[i] + 0.2158037573f * x.B[i];
            float m = x.L[i] - 0.1055613458f * x.A[i] - 0.0638541728f * x.B[i];
            float s = x.L[i] - 0.0894841775f * x.A[i] - 1.2914855480f * x.B[i];
            l = l * l * l; m = m * m * m; s = s * s * s;
            return new[] {
                Math.Max(0, Math.Min(1, 4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s)),
                Math.Max(0, Math.Min(1, -1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s)),
                Math.Max(0, Math.Min(1, -0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s)) };
        }

        static void SetLinear(Lab x, int i, float r, float g, float b)
        {
            double l = Math.Pow(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b, 1.0 / 3);
            double m = Math.Pow(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b, 1.0 / 3);
            double s = Math.Pow(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b, 1.0 / 3);
            x.L[i] = (float)(0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s);
            x.A[i] = (float)(1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s);
            x.B[i] = (float)(0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
        }

        // Plain averages the perceived colour; long exposure averages the light itself.
        static Lab Mean(IList<Source> s, bool light)
        {
            Lab sum = null;
            double total = 0;
            foreach (var src in s)
            {
                var img = src.Get();
                float u = (float)src.Weight;
                total += u;
                if (sum == null) sum = new Lab(img.W, img.H);
                var acc = sum;
                Parallel.For(0, img.W * img.H, i =>
                {
                    if (light)
                    {
                        var c = Linear(img, i);
                        acc.L[i] += u * c[0]; acc.A[i] += u * c[1]; acc.B[i] += u * c[2];
                    }
                    else { acc.L[i] += u * img.L[i]; acc.A[i] += u * img.A[i]; acc.B[i] += u * img.B[i]; }
                });
            }
            float t = (float)total;
            Parallel.For(0, sum.W * sum.H, i =>
            {
                if (light) SetLinear(sum, i, sum.L[i] / t, sum.A[i] / t, sum.B[i] / t);
                else { sum.L[i] /= t; sum.A[i] /= t; sum.B[i] /= t; }
            });
            return sum;
        }

        // The middle value: things present in only one picture or frame vanish.
        static Lab Median(IList<Source> s)
        {
            int n = s.Count;
            var all = new Lab[n];
            var weight = new double[n];
            double half = 0;
            for (int k = 0; k < n; k++) { all[k] = s[k].Get(); weight[k] = s[k].Weight; half += weight[k] / 2; }
            var o = new Lab(all[0].W, all[0].H);
            Parallel.For(0, o.H, y =>
            {
                var v = new float[n];
                var u = new double[n];
                for (int x = 0; x < o.W; x++)
                {
                    int i = y * o.W + x;
                    for (int c = 0; c < 3; c++)
                    {
                        for (int k = 0; k < n; k++)
                        {
                            float val = c == 0 ? all[k].L[i] : c == 1 ? all[k].A[i] : all[k].B[i];
                            int j = k;
                            while (j > 0 && v[j - 1] > val) { v[j] = v[j - 1]; u[j] = u[j - 1]; j--; }
                            v[j] = val; u[j] = weight[k];
                        }
                        double seen = 0;
                        int m = 0;
                        while (m < n - 1 && (seen += u[m]) < half - 1e-9) m++;
                        float r = (m < n - 1 && Math.Abs(seen - half) < 1e-9) ? (v[m] + v[m + 1]) / 2 : v[m];
                        if (c == 0) o.L[i] = r; else if (c == 1) o.A[i] = r; else o.B[i] = r;
                    }
                }
            });
            return o;
        }

        // Layer each overlay onto the base; strength works as opacity.
        static Lab Composite(IList<Source> s, MergeMode mode)
        {
            var first = s[0].Get();
            var o = new Lab(first.W, first.H);
            Array.Copy(first.L, o.L, o.L.Length); Array.Copy(first.A, o.A, o.A.Length); Array.Copy(first.B, o.B, o.B.Length);
            for (int k = 1; k < s.Count; k++)
            {
                var img = s[k].Get();
                float op = (float)Math.Min(1.0, s[k].Weight);
                Parallel.For(0, o.W * o.H, i =>
                {
                    if (mode == MergeMode.Screen)
                    {
                        var a = Linear(o, i); var b = Linear(img, i);
                        for (int c = 0; c < 3; c++) a[c] = 1 - (1 - a[c]) * (1 - op * b[c]);
                        SetLinear(o, i, a[0], a[1], a[2]);
                    }
                    else if (mode == MergeMode.Lighten ? img.L[i] > o.L[i] : img.L[i] < o.L[i])
                    {
                        o.L[i] += op * (img.L[i] - o.L[i]);
                        o.A[i] += op * (img.A[i] - o.A[i]);
                        o.B[i] += op * (img.B[i] - o.B[i]);
                    }
                });
            }
            return o;
        }

        // Each pixel comes from whichever layer differs most from the average there.
        static Lab Standout(IList<Source> s)
        {
            var mean = Mean(s, false);
            var o = new Lab(mean.W, mean.H);
            var best = new float[o.W * o.H];
            for (int i = 0; i < best.Length; i++) best[i] = -1;
            foreach (var src in s)
            {
                var img = src.Get();
                float u = (float)src.Weight;
                Parallel.For(0, o.W * o.H, i =>
                {
                    float l = img.L[i] - mean.L[i], a = img.A[i] - mean.A[i], b = img.B[i] - mean.B[i];
                    float d = u * (l * l + 2 * (a * a + b * b));
                    if (d > best[i]) { best[i] = d; o.L[i] = img.L[i]; o.A[i] = img.A[i]; o.B[i] = img.B[i]; }
                });
            }
            return o;
        }
    }
}
