using System;
using System.Collections.Generic;
using System.Linq;
using RevitPlugin.FrogChairs.Core;

namespace RevitPlugin.UI.Geometry
{
    /// <summary>Прямоугольник усиления в плане (мм): место дополнительной (усиливающей) сетки.</summary>
    public sealed class SlabPatchRect
    {
        /// <summary>Границы в системе координат прямоугольника (повёрнута на AngleRad вокруг начала координат).</summary>
        public double MinX { get; set; }
        public double MaxX { get; set; }
        public double MinY { get; set; }
        public double MaxY { get; set; }
        /// <summary>Поворот, рад; 0 — стороны параллельны осям X и Y.</summary>
        public double AngleRad { get; set; }

        public static SlabPatchRect Create(double centerX, double centerY, double width, double height, double angleRad)
        {
            double cos = Math.Cos(angleRad), sin = Math.Sin(angleRad);
            double u = centerX * cos + centerY * sin, v = -centerX * sin + centerY * cos;
            return new SlabPatchRect { MinX = u - width / 2.0, MaxX = u + width / 2.0, MinY = v - height / 2.0, MaxY = v + height / 2.0, AngleRad = angleRad };
        }

        public double CenterX => ToWorldX((MinX + MaxX) / 2.0, (MinY + MaxY) / 2.0);
        public double CenterY => ToWorldY((MinX + MaxX) / 2.0, (MinY + MaxY) / 2.0);

        private double ToWorldX(double u, double v) => u * Math.Cos(AngleRad) - v * Math.Sin(AngleRad);
        private double ToWorldY(double u, double v) => u * Math.Sin(AngleRad) + v * Math.Cos(AngleRad);

        public bool Contains(double x, double y)
        {
            double cos = Math.Cos(AngleRad), sin = Math.Sin(AngleRad);
            double u = x * cos + y * sin, v = -x * sin + y * cos;
            return u >= MinX && u <= MaxX && v >= MinY && v <= MaxY;
        }

        /// <summary>Углы прямоугольника в мировых координатах.</summary>
        public Point2D[] Corners() => new[]
        {
            new Point2D(ToWorldX(MinX, MinY), ToWorldY(MinX, MinY)), new Point2D(ToWorldX(MaxX, MinY), ToWorldY(MaxX, MinY)),
            new Point2D(ToWorldX(MaxX, MaxY), ToWorldY(MaxX, MaxY)), new Point2D(ToWorldX(MinX, MaxY), ToWorldY(MinX, MaxY))
        };
    }

    /// <summary>Ось балки (ригеля) в плане, мм: линия, вдоль которой ставятся надопорные стержни.</summary>
    public sealed class SlabBeamLine
    {
        public double X1 { get; set; }
        public double Y1 { get; set; }
        public double X2 { get; set; }
        public double Y2 { get; set; }
    }

    /// <summary>Зона усиления: набор прямоугольников с общими параметрами сетки.</summary>
    public sealed class SlabZoneDef
    {
        public string Name { get; set; } = "";
        /// <summary>0 — низ, 1 — верх, 2 — верх и низ.</summary>
        public int Layer { get; set; }
        public double DiameterMm { get; set; }
        public double SpacingMm { get; set; }
        public List<SlabPatchRect> Rects { get; set; } = new List<SlabPatchRect>();
    }

    /// <summary>Прямоугольник, внутри которого лягушки поднимаются/опускаются на высоту усиливающих сеток.</summary>
    public sealed class SlabFrogZone
    {
        public SlabPatchRect Rect { get; set; } = new SlabPatchRect();
        public double BottomMm { get; set; }
        public double TopMm { get; set; }
    }

    /// <summary>Параметры усиливающей арматуры плиты (мм). Отметки осей стержней заданы заранее.</summary>
    public sealed class SlabExtraSpec
    {
        public string ZoneName { get; set; } = "";
        public bool PatchBottom { get; set; }
        public bool PatchTop { get; set; }
        public double PatchDiameterMm { get; set; }
        public double PatchSpacingMm { get; set; }
        public double PatchMarginMm { get; set; }
        public double PatchBottomXz { get; set; }
        public double PatchBottomYz { get; set; }
        public double PatchTopXz { get; set; }
        public double PatchTopYz { get; set; }
        /// <summary>Высота, занимаемая нижней / верхней усиливающей сеткой (для лягушек в зоне усиления).</summary>
        public double PatchBottomStackMm { get; set; }
        public double PatchTopStackMm { get; set; }
        public double EdgeClearanceMm { get; set; }
        public double OpeningClearanceMm { get; set; }

        public bool SupportBars { get; set; }
        public double SuDiameterMm { get; set; }
        public double SuSpacingMm { get; set; }
        public double SuLengthMm { get; set; }
        public double SuZmm { get; set; }
        public double SuEndOffsetMm { get; set; }
    }

    /// <summary>Усиливающие сетки и надопорные стержни вдоль балок.</summary>
    public static class SlabExtraRebar
    {
        public static List<SlabBarSegment> Generate(Polygon2D outer, IReadOnlyList<Polygon2D> openings,
            IReadOnlyList<SlabPatchRect> rects, IReadOnlyList<SlabBeamLine> beams, SlabExtraSpec spec)
        {
            var result = new List<SlabBarSegment>();

            if (spec.PatchBottom || spec.PatchTop)
            {
                foreach (SlabPatchRect rect in rects)
                {
                    if (spec.PatchBottom)
                    {
                        result.AddRange(Patch(outer, openings, rect, spec, true, spec.PatchBottomXz, spec.ZoneName + ": низ X"));
                        result.AddRange(Patch(outer, openings, rect, spec, false, spec.PatchBottomYz, spec.ZoneName + ": низ Y"));
                    }
                    if (spec.PatchTop)
                    {
                        result.AddRange(Patch(outer, openings, rect, spec, true, spec.PatchTopXz, spec.ZoneName + ": верх X"));
                        result.AddRange(Patch(outer, openings, rect, spec, false, spec.PatchTopYz, spec.ZoneName + ": верх Y"));
                    }
                }
            }

            if (spec.SupportBars)
                foreach (SlabBeamLine beam in beams)
                    AddSupportBars(result, outer, openings, beam, spec);

            return result;
        }

        private static List<SlabBarSegment> Patch(Polygon2D outer, IReadOnlyList<Polygon2D> openings, SlabPatchRect rect,
            SlabExtraSpec spec, bool alongX, double z, string name)
        {
            var layer = new SlabBarLayer
            {
                Enabled = true,
                AlongX = alongX,
                DiameterMm = spec.PatchDiameterMm,
                SpacingMm = spec.PatchSpacingMm,
                CenterZmm = z,
                EdgeClearanceMm = spec.EdgeClearanceMm,
                OpeningClearanceMm = spec.OpeningClearanceMm,
                Name = name
            };
            if (Math.Abs(rect.AngleRad) < 1e-9)
                return SlabRebarLayout.GenerateInRect(outer, openings, rect.MinX, rect.MaxX, rect.MinY, rect.MaxY, spec.PatchMarginMm, layer);

            // повёрнутый прямоугольник: раскладка в его системе координат и возврат стержней обратно
            double angle = rect.AngleRad, cos = Math.Cos(angle), sin = Math.Sin(angle);
            Polygon2D localOuter = SlabRebarLayout.Rotate(outer, -angle);
            List<Polygon2D> localOpenings = openings.Select(opening => SlabRebarLayout.Rotate(opening, -angle)).ToList();
            return SlabRebarLayout.GenerateInRect(localOuter, localOpenings, rect.MinX, rect.MaxX, rect.MinY, rect.MaxY, spec.PatchMarginMm, layer)
                .Select(segment => new SlabBarSegment
                {
                    AlongX = segment.AlongX,
                    StartXmm = segment.StartXmm * cos - segment.StartYmm * sin,
                    StartYmm = segment.StartXmm * sin + segment.StartYmm * cos,
                    EndXmm = segment.EndXmm * cos - segment.EndYmm * sin,
                    EndYmm = segment.EndXmm * sin + segment.EndYmm * cos,
                    CenterZmm = segment.CenterZmm,
                    DiameterMm = segment.DiameterMm,
                    LayerName = segment.LayerName
                }).ToList();
        }

        /// <summary>Надопорные стержни перпендикулярно оси балки с заданным шагом, обрезанные по контуру плиты и проёмам.</summary>
        private static void AddSupportBars(List<SlabBarSegment> result, Polygon2D outer, IReadOnlyList<Polygon2D> openings,
            SlabBeamLine beam, SlabExtraSpec spec)
        {
            double dx = beam.X2 - beam.X1, dy = beam.Y2 - beam.Y1;
            double length = Math.Sqrt(dx * dx + dy * dy);
            double usable = length - 2.0 * spec.SuEndOffsetMm;
            if (usable < 0.0 || spec.SuSpacingMm <= 0.0) return;

            double ux = dx / length, uy = dy / length;
            double nx = -uy, ny = ux;
            int count = (int)Math.Floor(usable / spec.SuSpacingMm + 1e-9) + 1;
            if (count > 5000)
                throw new ArgumentException("Надопорные стержни: более 5000 на одной балке; увеличьте шаг.");
            double first = spec.SuEndOffsetMm + (usable - (count - 1) * spec.SuSpacingMm) / 2.0;
            double half = spec.SuLengthMm / 2.0;

            for (int k = 0; k < count; k++)
            {
                double t = first + k * spec.SuSpacingMm;
                double cx = beam.X1 + ux * t, cy = beam.Y1 + uy * t;
                double ax = cx - nx * half, ay = cy - ny * half;
                double bx = cx + nx * half, by = cy + ny * half;
                foreach (double[] part in InsideIntervals(outer, openings, ax, ay, bx, by))
                {
                    double sx = ax + (bx - ax) * part[0], sy = ay + (by - ay) * part[0];
                    double ex = ax + (bx - ax) * part[1], ey = ay + (by - ay) * part[1];
                    double partLength = Math.Sqrt((ex - sx) * (ex - sx) + (ey - sy) * (ey - sy));
                    if (partLength < 150.0) continue;
                    result.Add(new SlabBarSegment
                    {
                        AlongX = Math.Abs(nx) > Math.Abs(ny),
                        StartXmm = sx,
                        StartYmm = sy,
                        EndXmm = ex,
                        EndYmm = ey,
                        CenterZmm = spec.SuZmm,
                        DiameterMm = spec.SuDiameterMm,
                        LayerName = "Надопорные над балкой"
                    });
                }
            }
        }

        /// <summary>Обрезает стержни по контуру плиты и проёмам; участки короче 150 мм отбрасываются.</summary>
        public static List<SlabBarSegment> ClipToSlab(IEnumerable<SlabBarSegment> source, Polygon2D outer, IReadOnlyList<Polygon2D> openings)
        {
            var result = new List<SlabBarSegment>();
            foreach (SlabBarSegment s in source)
            {
                foreach (double[] part in InsideIntervals(outer, openings, s.StartXmm, s.StartYmm, s.EndXmm, s.EndYmm))
                {
                    double sx = s.StartXmm + (s.EndXmm - s.StartXmm) * part[0], sy = s.StartYmm + (s.EndYmm - s.StartYmm) * part[0];
                    double ex = s.StartXmm + (s.EndXmm - s.StartXmm) * part[1], ey = s.StartYmm + (s.EndYmm - s.StartYmm) * part[1];
                    if (Math.Sqrt((ex - sx) * (ex - sx) + (ey - sy) * (ey - sy)) < 150.0) continue;
                    result.Add(new SlabBarSegment
                    {
                        AlongX = s.AlongX,
                        StartXmm = sx,
                        StartYmm = sy,
                        EndXmm = ex,
                        EndYmm = ey,
                        CenterZmm = s.CenterZmm,
                        DiameterMm = s.DiameterMm,
                        LayerName = s.LayerName
                    });
                }
            }
            return result;
        }

        private static List<double[]> InsideIntervals(Polygon2D outer, IReadOnlyList<Polygon2D> openings,
            double x1, double y1, double x2, double y2)
        {
            var ts = new List<double> { 0.0, 1.0 };
            AddCrossings(ts, outer, x1, y1, x2, y2);
            foreach (Polygon2D opening in openings) AddCrossings(ts, opening, x1, y1, x2, y2);
            ts.Sort();

            var result = new List<double[]>();
            for (int i = 0; i + 1 < ts.Count; i++)
            {
                double a = ts[i], b = ts[i + 1];
                if (b - a < 1e-9) continue;
                double m = (a + b) / 2.0;
                double mx = x1 + (x2 - x1) * m, my = y1 + (y2 - y1) * m;
                bool inside = Inside(outer, mx, my) && !openings.Any(opening => Inside(opening, mx, my));
                if (!inside) continue;
                if (result.Count > 0 && Math.Abs(result[result.Count - 1][1] - a) < 1e-9) result[result.Count - 1][1] = b;
                else result.Add(new[] { a, b });
            }
            return result;
        }

        private static void AddCrossings(List<double> ts, Polygon2D polygon, double x1, double y1, double x2, double y2)
        {
            double rx = x2 - x1, ry = y2 - y1;
            int n = polygon.Vertices.Count;
            for (int i = 0; i < n; i++)
            {
                Point2D a = polygon.Vertices[i];
                Point2D b = polygon.Vertices[(i + 1) % n];
                double sx = b.X - a.X, sy = b.Y - a.Y;
                double denom = rx * sy - ry * sx;
                if (Math.Abs(denom) < 1e-9) continue;
                double qx = a.X - x1, qy = a.Y - y1;
                double t = (qx * sy - qy * sx) / denom;
                double u = (qx * ry - qy * rx) / denom;
                if (t > 0.0 && t < 1.0 && u >= 0.0 && u <= 1.0) ts.Add(t);
            }
        }

        internal static bool Inside(Polygon2D polygon, double x, double y)
        {
            bool inside = false;
            int n = polygon.Vertices.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Point2D a = polygon.Vertices[i], b = polygon.Vertices[j];
                if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }
            return inside;
        }
    }

    /// <summary>
    /// Разрезка длинных стержней на прутки стандартной длины с нахлёстом (в диаметрах). Стыки соседних стержней
    /// разносятся по длине (разбежка): стержни слоя по очереди получают одну из phases фаз, у каждой фазы первый пруток
    /// короче на долю длины прутка, поэтому стыки не оказываются в одном сечении.
    /// </summary>
    public static class SlabBarSplitter
    {
        public static List<SlabBarSegment> Split(IEnumerable<SlabBarSegment> source, double stockLengthMm, double lapFactor, int phases = 2)
        {
            var result = new List<SlabBarSegment>();
            var counters = new Dictionary<string, int>();
            phases = Math.Max(1, Math.Min(phases, 4));
            foreach (SlabBarSegment s in source)
            {
                double dx = s.EndXmm - s.StartXmm, dy = s.EndYmm - s.StartYmm;
                double length = Math.Sqrt(dx * dx + dy * dy);
                double lap = lapFactor * s.DiameterMm;
                if (stockLengthMm <= 0.0 || length <= stockLengthMm + 1e-6 || stockLengthMm <= lap * 2.0)
                {
                    result.Add(s);
                    continue;
                }

                string key = s.LayerName + "|" + s.AlongX;
                counters.TryGetValue(key, out int index);
                counters[key] = index + 1;
                int phase = index % phases;
                double firstLength = Math.Min(stockLengthMm, Math.Max(stockLengthMm * (1.0 - (double)phase / phases), lap * 2.0 + 100.0));

                double ux = dx / length, uy = dy / length;
                double start = 0.0;
                for (int piece = 0; ; piece++)
                {
                    double end = Math.Min(length, start + (piece == 0 ? firstLength : stockLengthMm));
                    // соседние прутки внахлёст смещаем на диаметр поперёк, чтобы не накладывались в одну ось
                    double shift = piece % 2 == 1 ? s.DiameterMm : 0.0;
                    result.Add(new SlabBarSegment
                    {
                        AlongX = s.AlongX,
                        StartXmm = s.StartXmm + ux * start - uy * shift,
                        StartYmm = s.StartYmm + uy * start + ux * shift,
                        EndXmm = s.StartXmm + ux * end - uy * shift,
                        EndYmm = s.StartYmm + uy * end + ux * shift,
                        CenterZmm = s.CenterZmm,
                        DiameterMm = s.DiameterMm,
                        LayerName = s.LayerName
                    });
                    if (end >= length - 1e-6) break;
                    start = end - lap;
                }
            }
            return result;
        }
    }
}
