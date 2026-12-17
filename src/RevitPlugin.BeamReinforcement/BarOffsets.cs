using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitPlugin.BeamReinforcement.Core
{
    /// <summary>
    /// Участок стержня, на котором он смещён по высоте сечения на Value мм (со знаком). Координаты — вдоль балки, мм.
    /// Вне участка смещение плавно сходит на нет наклонным участком (уклон 1:6), если RampBefore / RampAfter.
    /// </summary>
    public readonly struct OffsetSpan
    {
        public OffsetSpan(double from, double to, double value, bool rampBefore, bool rampAfter)
        {
            From = from; To = to; Value = value; RampBefore = rampBefore; RampAfter = rampAfter;
        }

        public double From { get; }
        public double To { get; }
        public double Value { get; }
        public bool RampBefore { get; }
        public bool RampAfter { get; }

        internal double RampBeforeMm => RampBefore ? BarOffsetProfile.Slope * Math.Abs(Value) : 0.0;
        internal double RampAfterMm => RampAfter ? BarOffsetProfile.Slope * Math.Abs(Value) : 0.0;
    }

    /// <summary>Ломаная оси стержня с плавными отгибами: по участкам смещения строит точки (s, смещение по высоте).</summary>
    public static class BarOffsetProfile
    {
        /// <summary>Длина наклонного участка на 1 мм смещения.</summary>
        public const double Slope = 6.0;

        public static List<(double S, double Offset)> Points(double startMm, double endMm, IEnumerable<OffsetSpan> spans)
        {
            if (endMm <= startMm) throw new ArgumentException("Конец стержня должен быть правее начала.");

            // участки внутри стержня; пересекающиеся (вместе с наклонными участками) объединяются в один
            var list = new List<OffsetSpan>();
            foreach (OffsetSpan s in spans.OrderBy(x => x.From))
            {
                double from = Math.Max(s.From, startMm), to = Math.Min(s.To, endMm);
                if (to - from < 0.5 || Math.Abs(s.Value) < 0.01) continue;
                list.Add(new OffsetSpan(from, to, s.Value, s.RampBefore && s.From >= startMm, s.RampAfter && s.To <= endMm));
            }

            var merged = new List<OffsetSpan>();
            foreach (OffsetSpan s in list)
            {
                if (merged.Count > 0)
                {
                    OffsetSpan cur = merged[merged.Count - 1];
                    if (s.From - s.RampBeforeMm < cur.To + cur.RampAfterMm)
                    {
                        double value = Math.Abs(s.Value) > Math.Abs(cur.Value) ? s.Value : cur.Value;
                        bool after = s.To >= cur.To ? s.RampAfter : cur.RampAfter;
                        merged[merged.Count - 1] = new OffsetSpan(cur.From, Math.Max(cur.To, s.To), value, cur.RampBefore, after);
                        continue;
                    }
                }
                merged.Add(s);
            }

            var breaks = new SortedSet<double> { startMm, endMm };
            foreach (OffsetSpan s in merged)
            {
                foreach (double v in new[] { s.From - s.RampBeforeMm, s.From, s.To, s.To + s.RampAfterMm })
                    breaks.Add(Math.Min(endMm, Math.Max(startMm, Math.Round(v, 2))));
            }

            var points = new List<(double S, double Offset)>();
            foreach (double s in breaks)
            {
                if (points.Count > 0 && s - points[points.Count - 1].S < 0.01) continue;
                points.Add((s, Evaluate(merged, s)));
            }

            // лишние точки на прямых участках убираются
            for (int i = points.Count - 2; i >= 1; i--)
            {
                var a = points[i - 1]; var b = points[i]; var c = points[i + 1];
                if (Math.Abs((b.Offset - a.Offset) * (c.S - b.S) - (c.Offset - b.Offset) * (b.S - a.S)) < 1e-6) points.RemoveAt(i);
            }
            return points;
        }

        private static double Evaluate(List<OffsetSpan> spans, double s)
        {
            foreach (OffsetSpan sp in spans)
            {
                if (s >= sp.From - 1e-9 && s <= sp.To + 1e-9) return sp.Value;
                double rb = sp.RampBeforeMm, ra = sp.RampAfterMm;
                if (rb > 0.0 && s > sp.From - rb && s < sp.From) return sp.Value * (s - (sp.From - rb)) / rb;
                if (ra > 0.0 && s > sp.To && s < sp.To + ra) return sp.Value * (1.0 - (s - sp.To) / ra);
            }
            return 0.0;
        }
    }
}
