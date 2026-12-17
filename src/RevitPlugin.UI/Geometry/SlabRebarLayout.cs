using System;
using System.Collections.Generic;
using System.Linq;
using RevitPlugin.FrogChairs.Core;

namespace RevitPlugin.UI.Geometry
{
    public sealed class SlabBarSegment
    {
        public double StartXmm { get; set; }
        public double StartYmm { get; set; }
        public double EndXmm { get; set; }
        public double EndYmm { get; set; }
        public double CenterZmm { get; set; }
        public double DiameterMm { get; set; }
        public bool AlongX { get; set; }
        public string LayerName { get; set; } = "";
    }

    public sealed class SlabBarLayer
    {
        public bool Enabled { get; set; }
        public bool AlongX { get; set; }
        public double DiameterMm { get; set; }
        public double SpacingMm { get; set; }
        public double CenterZmm { get; set; }
        public double EdgeClearanceMm { get; set; }
        public double OpeningClearanceMm { get; set; }
        public string Name { get; set; } = "";
    }

    public static class SlabRebarLayout
    {
        private sealed class Crossing
        {
            public double Position { get; set; }
            public double EdgeClearance { get; set; }
        }

        private sealed class Interval
        {
            public double Start { get; set; }
            public double End { get; set; }
        }

        public static List<SlabBarSegment> Generate(
            Polygon2D outer,
            IReadOnlyList<Polygon2D> openings,
            IReadOnlyList<SlabBarLayer> layers,
            double angleRad = 0.0)
        {
            // сетка повёрнута на угол angleRad: раскладываем в повёрнутой системе координат и возвращаем стержни обратно
            if (Math.Abs(angleRad) > 1e-9)
            {
                Polygon2D localOuter = Rotate(outer, -angleRad);
                List<Polygon2D> localOpenings = openings.Select(opening => Rotate(opening, -angleRad)).ToList();
                double cos = Math.Cos(angleRad), sin = Math.Sin(angleRad);
                return Generate(localOuter, localOpenings, layers, 0.0).Select(segment => new SlabBarSegment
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

            Validate(outer, layers);
            var result = new List<SlabBarSegment>();
            foreach (SlabBarLayer layer in layers.Where(x => x.Enabled))
            {
                GetBounds(outer, out double minX, out double maxX, out double minY, out double maxY);
                double start = layer.AlongX ? minY : minX;
                double end = layer.AlongX ? maxY : maxX;
                double first = start + layer.EdgeClearanceMm;
                double last = end - layer.EdgeClearanceMm;
                if (first > last) continue;

                int count = (int)Math.Floor((last - first) / layer.SpacingMm) + 1;
                if (count > 10000)
                    throw new ArgumentException($"Слой «{layer.Name}»: интервал даёт более 10 000 стержней; увеличьте шаг.");

                foreach (double scan in ScanPositions(first, last, count, layer))
                {
                    List<Interval> allowed = GetIntervals(outer, scan, layer.AlongX, layer.EdgeClearanceMm);
                    foreach (Polygon2D opening in openings)
                    {
                        foreach (Interval hole in GetIntervals(opening, scan, layer.AlongX, 0.0))
                            allowed = Subtract(allowed, hole.Start - layer.OpeningClearanceMm, hole.End + layer.OpeningClearanceMm);
                    }

                    foreach (Interval segment in allowed.Where(interval => interval.End - interval.Start >= Math.Max(2.0 * layer.DiameterMm, 50.0)))
                    {
                        result.Add(new SlabBarSegment
                        {
                            AlongX = layer.AlongX,
                            StartXmm = layer.AlongX ? segment.Start : scan,
                            StartYmm = layer.AlongX ? scan : segment.Start,
                            EndXmm = layer.AlongX ? segment.End : scan,
                            EndYmm = layer.AlongX ? scan : segment.End,
                            CenterZmm = layer.CenterZmm,
                            DiameterMm = layer.DiameterMm,
                            LayerName = layer.Name
                        });
                    }
                }
            }
            return result;
        }

        /// <summary>Положения стержней по шагу; если у дальнего края остаётся доборный шаг, ставится замыкающий стержень у края.</summary>
        private static IEnumerable<double> ScanPositions(double first, double last, int count, SlabBarLayer layer)
        {
            for (int i = 0; i < count; i++) yield return first + i * layer.SpacingMm;
            double lastRegular = first + (count - 1) * layer.SpacingMm;
            if (last - lastRegular >= Math.Max(50.0, 2.0 * layer.DiameterMm)) yield return last;
        }

        /// <summary>Поворот контура вокруг начала координат на angleRad (против часовой стрелки).</summary>
        public static Polygon2D Rotate(Polygon2D polygon, double angleRad)
        {
            double cos = Math.Cos(angleRad), sin = Math.Sin(angleRad);
            var result = new Polygon2D();
            foreach (Point2D vertex in polygon.Vertices)
                result.Vertices.Add(new Point2D(vertex.X * cos - vertex.Y * sin, vertex.X * sin + vertex.Y * cos));
            return result;
        }

        /// <summary>
        /// Стержни одного направления в прямоугольнике усиления: распределяются равномерно с отступом margin от границ
        /// прямоугольника и обрезаются по контуру плиты и проёмам.
        /// </summary>
        public static List<SlabBarSegment> GenerateInRect(Polygon2D outer, IReadOnlyList<Polygon2D> openings,
            double minX, double maxX, double minY, double maxY, double margin, SlabBarLayer layer)
        {
            var result = new List<SlabBarSegment>();
            if (layer.DiameterMm <= 0.0 || layer.SpacingMm <= 0.0) return result;

            double scanLow = layer.AlongX ? minY : minX, scanHigh = layer.AlongX ? maxY : maxX;
            double alongLow = layer.AlongX ? minX : minY, alongHigh = layer.AlongX ? maxX : maxY;
            double usable = scanHigh - scanLow - 2.0 * margin;
            if (usable < 0.0) return result;

            int count = (int)Math.Floor(usable / layer.SpacingMm + 1e-9) + 1;
            if (count > 2000)
                throw new ArgumentException($"Слой «{layer.Name}»: более 2 000 стержней в одном прямоугольнике; увеличьте шаг.");
            double first = scanLow + margin + (usable - (count - 1) * layer.SpacingMm) / 2.0;

            for (int i = 0; i < count; i++)
            {
                double scan = first + i * layer.SpacingMm;
                List<Interval> allowed = GetIntervals(outer, scan, layer.AlongX, layer.EdgeClearanceMm);
                foreach (Polygon2D opening in openings)
                {
                    foreach (Interval hole in GetIntervals(opening, scan, layer.AlongX, 0.0))
                        allowed = Subtract(allowed, hole.Start - layer.OpeningClearanceMm, hole.End + layer.OpeningClearanceMm);
                }

                foreach (Interval interval in allowed)
                {
                    double start = Math.Max(interval.Start, alongLow);
                    double end = Math.Min(interval.End, alongHigh);
                    if (end - start < Math.Max(2.0 * layer.DiameterMm, 50.0)) continue;
                    result.Add(new SlabBarSegment
                    {
                        AlongX = layer.AlongX,
                        StartXmm = layer.AlongX ? start : scan,
                        StartYmm = layer.AlongX ? scan : start,
                        EndXmm = layer.AlongX ? end : scan,
                        EndYmm = layer.AlongX ? scan : end,
                        CenterZmm = layer.CenterZmm,
                        DiameterMm = layer.DiameterMm,
                        LayerName = layer.Name
                    });
                }
            }
            return result;
        }

        private static List<Interval> GetIntervals(Polygon2D polygon, double scan, bool alongX, double clearance)
        {
            var crossings = new List<Crossing>();
            for (int i = 0; i < polygon.Vertices.Count; i++)
            {
                Point2D a = polygon.Vertices[i];
                Point2D b = polygon.Vertices[(i + 1) % polygon.Vertices.Count];
                double aScan = alongX ? a.Y : a.X;
                double bScan = alongX ? b.Y : b.X;
                if ((aScan <= scan && bScan > scan) || (bScan <= scan && aScan > scan))
                {
                    double t = (scan - aScan) / (bScan - aScan);
                    double alongA = alongX ? a.X : a.Y;
                    double alongB = alongX ? b.X : b.Y;
                    double position = alongA + t * (alongB - alongA);
                    double scanDelta = Math.Abs(bScan - aScan);
                    double edgeLength = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                    crossings.Add(new Crossing
                    {
                        Position = position,
                        EdgeClearance = clearance * edgeLength / scanDelta
                    });
                }
            }

            crossings.Sort((a, b) => a.Position.CompareTo(b.Position));
            var intervals = new List<Interval>();
            for (int i = 0; i + 1 < crossings.Count; i += 2)
            {
                double start = crossings[i].Position + crossings[i].EdgeClearance;
                double end = crossings[i + 1].Position - crossings[i + 1].EdgeClearance;
                if (end > start) intervals.Add(new Interval { Start = start, End = end });
            }
            return intervals;
        }

        private static List<Interval> Subtract(List<Interval> source, double cutStart, double cutEnd)
        {
            var result = new List<Interval>();
            foreach (Interval interval in source)
            {
                if (cutEnd <= interval.Start || cutStart >= interval.End)
                {
                    result.Add(interval);
                    continue;
                }
                if (cutStart > interval.Start)
                    result.Add(new Interval { Start = interval.Start, End = Math.Min(cutStart, interval.End) });
                if (cutEnd < interval.End)
                    result.Add(new Interval { Start = Math.Max(cutEnd, interval.Start), End = interval.End });
            }
            return result;
        }

        private static void Validate(Polygon2D outer, IReadOnlyList<SlabBarLayer> layers)
        {
            if (outer == null || outer.Vertices.Count < 3)
                throw new ArgumentException("Контур плиты должен содержать не менее трёх вершин.");
            foreach (SlabBarLayer layer in layers.Where(x => x.Enabled))
            {
                if (double.IsNaN(layer.DiameterMm) || double.IsInfinity(layer.DiameterMm) || layer.DiameterMm <= 0.0)
                    throw new ArgumentException($"Слой «{layer.Name}»: диаметр должен быть положительным.");
                if (double.IsNaN(layer.SpacingMm) || double.IsInfinity(layer.SpacingMm) || layer.SpacingMm <= 0.0)
                    throw new ArgumentException($"Слой «{layer.Name}»: шаг должен быть положительным.");
                if (layer.EdgeClearanceMm < 0.0 || layer.OpeningClearanceMm < 0.0
                    || double.IsNaN(layer.EdgeClearanceMm) || double.IsInfinity(layer.EdgeClearanceMm)
                    || double.IsNaN(layer.OpeningClearanceMm) || double.IsInfinity(layer.OpeningClearanceMm))
                    throw new ArgumentException($"Слой «{layer.Name}»: отступы должны быть конечными и неотрицательными.");
            }
        }

        private static void GetBounds(Polygon2D polygon, out double minX, out double maxX, out double minY, out double maxY)
        {
            polygon.GetBoundingBox(out minX, out maxX, out minY, out maxY);
        }
    }
}
