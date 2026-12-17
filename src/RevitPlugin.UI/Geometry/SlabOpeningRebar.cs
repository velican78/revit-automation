using System;
using System.Collections.Generic;
using RevitPlugin.FrogChairs.Core;

namespace RevitPlugin.UI.Geometry
{
    /// <summary>
    /// Параметры армирования проёма в плите (мм): дополнительные стержни вдоль сторон, угловые диагональные стержни
    /// и хомуты по сторонам. Проём берётся по ограничивающему прямоугольнику его контура.
    /// </summary>
    public sealed class SlabOpeningSpec
    {
        /// <summary>Проёмы с меньшим меньшим размером не армируются.</summary>
        public double MinSizeMm { get; set; }

        public bool AddBottom { get; set; }
        public bool AddTop { get; set; }
        public double AddDiameterMm { get; set; }
        /// <summary>Количество дополнительных стержней с каждой стороны проёма.</summary>
        public int AddCount { get; set; }
        public double AddSpacingMm { get; set; }
        /// <summary>От грани проёма до оси первого дополнительного стержня.</summary>
        public double AddOffsetMm { get; set; }
        /// <summary>На сколько стержень заходит за угол проёма.</summary>
        public double AddAnchorMm { get; set; }
        public double AddBottomXz { get; set; }
        public double AddBottomYz { get; set; }
        public double AddTopXz { get; set; }
        public double AddTopYz { get; set; }

        public bool DiagBottom { get; set; }
        public bool DiagTop { get; set; }
        public double DiagDiameterMm { get; set; }
        public double DiagLengthMm { get; set; }
        /// <summary>Смещение середины стержня от угла проёма наружу по биссектрисе угла.</summary>
        public double DiagOffsetMm { get; set; }
        public double DiagBottomZ { get; set; }
        public double DiagTopZ { get; set; }

        public bool Stirrups { get; set; }
        public double StirDiameterMm { get; set; }
        public double StirSpacingMm { get; set; }
        public double StirCornerOffsetMm { get; set; }
        /// <summary>От грани проёма до ближней стороны хомута (по оси стержня).</summary>
        public double StirStartMm { get; set; }
        /// <summary>Ширина хомута поперёк края проёма (по осям стержня).</summary>
        public double StirWidthMm { get; set; }
        public double StirZBottomMm { get; set; }
        public double StirZTopMm { get; set; }
    }

    /// <summary>Армирование проёмов плиты: дополнительные, диагональные стержни и хомуты.</summary>
    public static class SlabOpeningRebar
    {
        private const double Sqrt2 = 1.4142135623730951;

        public static int CountOpenings(IReadOnlyList<Polygon2D> openings, SlabOpeningSpec spec)
        {
            int count = 0;
            foreach (Polygon2D opening in openings)
            {
                opening.GetBoundingBox(out double x0, out double x1, out double y0, out double y1);
                if (Math.Min(x1 - x0, y1 - y0) >= spec.MinSizeMm) count++;
            }
            return count;
        }

        /// <summary>Дополнительные стержни вдоль сторон проёма и диагональные стержни в его углах.</summary>
        public static List<SlabBarSegment> GenerateBars(IReadOnlyList<Polygon2D> openings, SlabOpeningSpec spec)
        {
            var result = new List<SlabBarSegment>();
            foreach (Polygon2D opening in openings)
            {
                opening.GetBoundingBox(out double x0, out double x1, out double y0, out double y1);
                if (Math.Min(x1 - x0, y1 - y0) < spec.MinSizeMm) continue;

                if (spec.AddBottom || spec.AddTop)
                {
                    double anchor = spec.AddAnchorMm;
                    for (int k = 0; k < spec.AddCount; k++)
                    {
                        double shift = spec.AddOffsetMm + k * spec.AddSpacingMm;
                        if (spec.AddBottom)
                        {
                            AddAlongX(result, x0 - anchor, x1 + anchor, y1 + shift, spec.AddBottomXz, spec.AddDiameterMm, "Проём: доп. низ X");
                            AddAlongX(result, x0 - anchor, x1 + anchor, y0 - shift, spec.AddBottomXz, spec.AddDiameterMm, "Проём: доп. низ X");
                            AddAlongY(result, y0 - anchor, y1 + anchor, x1 + shift, spec.AddBottomYz, spec.AddDiameterMm, "Проём: доп. низ Y");
                            AddAlongY(result, y0 - anchor, y1 + anchor, x0 - shift, spec.AddBottomYz, spec.AddDiameterMm, "Проём: доп. низ Y");
                        }
                        if (spec.AddTop)
                        {
                            AddAlongX(result, x0 - anchor, x1 + anchor, y1 + shift, spec.AddTopXz, spec.AddDiameterMm, "Проём: доп. верх X");
                            AddAlongX(result, x0 - anchor, x1 + anchor, y0 - shift, spec.AddTopXz, spec.AddDiameterMm, "Проём: доп. верх X");
                            AddAlongY(result, y0 - anchor, y1 + anchor, x1 + shift, spec.AddTopYz, spec.AddDiameterMm, "Проём: доп. верх Y");
                            AddAlongY(result, y0 - anchor, y1 + anchor, x0 - shift, spec.AddTopYz, spec.AddDiameterMm, "Проём: доп. верх Y");
                        }
                    }
                }

                if (spec.DiagBottom || spec.DiagTop)
                {
                    // стержень перпендикулярен биссектрисе угла, то есть пересекает трещину, идущую от угла проёма под 45°
                    double[][] corners =
                    {
                        new[] { x0, y0, -1.0, -1.0 }, new[] { x1, y0, 1.0, -1.0 },
                        new[] { x1, y1, 1.0, 1.0 }, new[] { x0, y1, -1.0, 1.0 }
                    };
                    foreach (double[] corner in corners)
                    {
                        double sx = corner[2] / Sqrt2, sy = corner[3] / Sqrt2;
                        double cx = corner[0] + sx * spec.DiagOffsetMm, cy = corner[1] + sy * spec.DiagOffsetMm;
                        double dx = -sy, dy = sx;
                        double half = spec.DiagLengthMm / 2.0;
                        if (spec.DiagBottom) AddDiagonal(result, cx, cy, dx, dy, half, spec.DiagBottomZ, spec.DiagDiameterMm, "Проём: диагональный низ");
                        if (spec.DiagTop) AddDiagonal(result, cx, cy, dx, dy, half, spec.DiagTopZ, spec.DiagDiameterMm, "Проём: диагональный верх");
                    }
                }
            }
            return result;
        }

        private static void AddAlongX(List<SlabBarSegment> list, double xFrom, double xTo, double y, double z, double d, string name)
            => list.Add(new SlabBarSegment { AlongX = true, StartXmm = xFrom, StartYmm = y, EndXmm = xTo, EndYmm = y, CenterZmm = z, DiameterMm = d, LayerName = name });

        private static void AddAlongY(List<SlabBarSegment> list, double yFrom, double yTo, double x, double z, double d, string name)
            => list.Add(new SlabBarSegment { AlongX = false, StartXmm = x, StartYmm = yFrom, EndXmm = x, EndYmm = yTo, CenterZmm = z, DiameterMm = d, LayerName = name });

        private static void AddDiagonal(List<SlabBarSegment> list, double cx, double cy, double dx, double dy, double half, double z, double d, string name)
            => list.Add(new SlabBarSegment
            {
                AlongX = false,
                StartXmm = cx - dx * half,
                StartYmm = cy - dy * half,
                EndXmm = cx + dx * half,
                EndYmm = cy + dy * half,
                CenterZmm = z,
                DiameterMm = d,
                LayerName = name
            });

        /// <summary>
        /// Хомуты по четырём сторонам проёма: замкнутые прямоугольники в вертикальной плоскости, перпендикулярной стороне.
        /// Положение — точка на грани проёма, направление стороны и нормаль наружу (в тело плиты).
        /// </summary>
        public static List<SlabUBarPlacement> GenerateStirrups(Polygon2D outer, IReadOnlyList<Polygon2D> openings, SlabOpeningSpec spec)
        {
            var result = new List<SlabUBarPlacement>();
            double step = Math.Max(1.0, spec.StirSpacingMm);
            foreach (Polygon2D opening in openings)
            {
                opening.GetBoundingBox(out double x0, out double x1, out double y0, out double y1);
                if (Math.Min(x1 - x0, y1 - y0) < spec.MinSizeMm) continue;

                // (начало стороны X, Y, направление, нормаль наружу, длина стороны)
                double[][] sides =
                {
                    new[] { x0, y1, 1.0, 0.0, 0.0, 1.0, x1 - x0 },
                    new[] { x0, y0, 1.0, 0.0, 0.0, -1.0, x1 - x0 },
                    new[] { x1, y0, 0.0, 1.0, 1.0, 0.0, y1 - y0 },
                    new[] { x0, y0, 0.0, 1.0, -1.0, 0.0, y1 - y0 }
                };
                foreach (double[] side in sides)
                {
                    double length = side[6];
                    double usable = length - 2.0 * spec.StirCornerOffsetMm;
                    if (usable < 0.0) continue;
                    int count = (int)Math.Floor(usable / step + 1e-9) + 1;
                    double first = spec.StirCornerOffsetMm + (usable - (count - 1) * step) / 2.0;
                    for (int k = 0; k < count; k++)
                    {
                        double t = first + k * step;
                        double px = side[0] + side[2] * t, py = side[1] + side[3] * t;
                        double probe = spec.StirStartMm + spec.StirWidthMm / 2.0;
                        if (!SlabExtraRebar.Inside(outer, px + side[4] * probe, py + side[5] * probe)) continue;
                        result.Add(new SlabUBarPlacement
                        {
                            EdgeXmm = px,
                            EdgeYmm = py,
                            DirX = side[2],
                            DirY = side[3],
                            NormalX = side[4],
                            NormalY = side[5]
                        });
                    }
                }
            }
            return result;
        }
    }
}
