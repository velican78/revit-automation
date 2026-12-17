using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitPlugin.BeamReinforcement.Core
{
    /// <summary>
    /// Угловые стержни и гиб хомута: в углу хомут идёт дугой (внутренний диаметр гиба задаёт тип арматуры), и стержень,
    /// стоящий вплотную к обеим ножкам, пересекает эту дугу. Угловые стержни сдвигаются по диагонали внутрь ровно настолько, чтобы лечь в гиб.
    /// </summary>
    public static class BendClearance
    {
        /// <summary>Расстояние от осей обеих ножек до центра углового стержня диаметром barD, при котором он не задевает дугу гиба, мм.</summary>
        public static double RequiredOffset(double barDiameterMm, double stirrupDiameterMm, double bendInnerDiameterMm)
        {
            double rIn = bendInnerDiameterMm / 2.0;
            double rCentre = rIn + stirrupDiameterMm / 2.0;
            double a0 = barDiameterMm / 2.0 + stirrupDiameterMm / 2.0;
            double a = rIn >= barDiameterMm / 2.0
                ? rCentre - (rIn - barDiameterMm / 2.0) / Math.Sqrt(2.0)       // стержень целиком внутри дуги
                : rCentre + (rIn + barDiameterMm / 2.0) / Math.Sqrt(2.0);      // гиб меньше стержня: стержень уходит за центр дуги
            return Math.Max(a0, a);
        }

        /// <summary>Копии стержней со смещёнными угловыми; bendInnerDiameterMm ≤ 0 — без изменений. Стержень в углу двух петель сразу (между ножками соседних хомутов) сдвигается только по высоте.</summary>
        public static List<SectionBar> Apply(IReadOnlyList<SectionBar> bars, IReadOnlyList<StirrupLoop> loops, double stirrupDiameterMm, double bendInnerDiameterMm)
        {
            var result = bars.Select(b => new SectionBar { X = b.X, Y = b.Y, DiameterMm = b.DiameterMm }).ToList();
            if (bendInnerDiameterMm <= 0.0 || stirrupDiameterMm <= 0.0 || loops.Count == 0) return result;

            var shiftX = new double[bars.Count];
            var shiftY = new double[bars.Count];
            var corners = new List<(int Bar, int Sx, int Sy, double Extra)>();

            foreach (StirrupLoop loop in loops)
            {
                var cs = new[] { (X: loop.Left, Y: loop.Top, Sx: 1, Sy: -1), (X: loop.Right, Y: loop.Top, Sx: -1, Sy: -1), (X: loop.Right, Y: loop.Bottom, Sx: -1, Sy: 1), (X: loop.Left, Y: loop.Bottom, Sx: 1, Sy: 1) };
                foreach (var c in cs)
                {
                    for (int i = 0; i < bars.Count; i++)
                    {
                        double a0 = bars[i].DiameterMm / 2.0 + stirrupDiameterMm / 2.0;
                        double ax = (bars[i].X - c.X) * c.Sx, ay = (bars[i].Y - c.Y) * c.Sy;
                        if (Math.Abs(ax - a0) > 1.5 || Math.Abs(ay - a0) > 1.5) continue;   // не угловой стержень этой петли
                        double extra = RequiredOffset(bars[i].DiameterMm, stirrupDiameterMm, bendInnerDiameterMm) - a0;
                        if (extra > 0.05) corners.Add((i, c.Sx, c.Sy, extra));
                    }
                }
            }

            foreach (var group in corners.GroupBy(c => c.Bar))
            {
                var list = group.ToList();
                double extra = list.Max(c => c.Extra);
                bool sandwiched = list.Select(c => c.Sx).Distinct().Count() > 1;   // ножки с двух сторон: по ширине сдвигать некуда
                if (sandwiched)
                {
                    shiftY[group.Key] = list[0].Sy * extra * 2.0;
                }
                else
                {
                    shiftX[group.Key] = list[0].Sx * extra;
                    shiftY[group.Key] = list[0].Sy * extra;
                }
            }

            for (int i = 0; i < result.Count; i++)
            {
                result[i].X += shiftX[i];
                result[i].Y += shiftY[i];
            }
            return result;
        }
    }
}
