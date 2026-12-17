using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitPlugin.UI.Geometry
{
    /// <summary>Ячейка между опорами (пролёт): центр, размеры вдоль осей u/v и угол системы осей.</summary>
    public sealed class SpanCell
    {
        public double CenterX { get; set; }
        public double CenterY { get; set; }
        public double SizeU { get; set; }
        public double SizeV { get; set; }
        public double AngleRad { get; set; }
    }

    /// <summary>
    /// Автоматический поиск центров пролётов по линиям опор (оси, балки) и точкам (колонны).
    /// Основное направление — самый частый угол линий (по модулю 90°); ячейки строятся между соседними линиями.
    /// Линии берутся целиком, без учёта их длины.
    /// </summary>
    public static class SlabSpanFinder
    {
        private const double MergeToleranceMm = 50.0;
        private const double MinCellMm = 300.0;

        public static List<SpanCell> FindCells(IReadOnlyList<SlabBeamLine> lines, IReadOnlyList<double[]> points, out string? problem)
        {
            problem = null;
            var cells = new List<SpanCell>();

            var weights = new double[90];
            foreach (SlabBeamLine line in lines)
            {
                double dx = line.X2 - line.X1, dy = line.Y2 - line.Y1;
                double length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 1.0) continue;
                double degrees = Math.Atan2(dy, dx) * 180.0 / Math.PI;
                double remainder = ((degrees % 90.0) + 90.0) % 90.0;
                weights[(int)Math.Round(remainder) % 90] += length;
            }
            int best = 0;
            for (int i = 1; i < 90; i++)
                if (weights[i] > weights[best]) best = i;
            double theta = best * Math.PI / 180.0;
            if (best > 45) theta -= Math.PI / 2.0;
            double cos = Math.Cos(theta), sin = Math.Sin(theta);

            var us = new List<double>();
            var vs = new List<double>();
            foreach (SlabBeamLine line in lines)
            {
                double dx = line.X2 - line.X1, dy = line.Y2 - line.Y1;
                if (Math.Sqrt(dx * dx + dy * dy) < 1.0) continue;
                double local = (((Math.Atan2(dy, dx) - theta) * 180.0 / Math.PI) % 180.0 + 180.0) % 180.0;
                double ua = line.X1 * cos + line.Y1 * sin, va = -line.X1 * sin + line.Y1 * cos;
                double ub = line.X2 * cos + line.Y2 * sin, vb = -line.X2 * sin + line.Y2 * cos;
                if (local < 2.0 || local > 178.0) vs.Add((va + vb) / 2.0);      // параллельна оси u: постоянное v
                else if (Math.Abs(local - 90.0) < 2.0) us.Add((ua + ub) / 2.0); // перпендикулярна: постоянное u
            }
            foreach (double[] point in points)
            {
                us.Add(point[0] * cos + point[1] * sin);
                vs.Add(-point[0] * sin + point[1] * cos);
            }

            List<double> u = Merge(us), v = Merge(vs);
            if (u.Count < 2 || v.Count < 2)
            {
                problem = "Недостаточно опор: нужно минимум две линии в каждом из двух направлений (оси, балки, колонны).";
                return cells;
            }

            for (int i = 0; i + 1 < u.Count; i++)
            {
                for (int j = 0; j + 1 < v.Count; j++)
                {
                    double sizeU = u[i + 1] - u[i], sizeV = v[j + 1] - v[j];
                    if (sizeU < MinCellMm || sizeV < MinCellMm) continue;
                    double cu = (u[i] + u[i + 1]) / 2.0, cv = (v[j] + v[j + 1]) / 2.0;
                    cells.Add(new SpanCell
                    {
                        CenterX = cu * cos - cv * sin,
                        CenterY = cu * sin + cv * cos,
                        SizeU = sizeU,
                        SizeV = sizeV,
                        AngleRad = Math.Abs(theta) < 1e-9 ? 0.0 : theta
                    });
                }
            }
            return cells;
        }

        private static List<double> Merge(List<double> values)
        {
            var sorted = values.OrderBy(value => value).ToList();
            var result = new List<double>();
            var cluster = new List<double>();
            foreach (double value in sorted)
            {
                if (cluster.Count > 0 && value - cluster[cluster.Count - 1] > MergeToleranceMm)
                {
                    result.Add(cluster.Average());
                    cluster.Clear();
                }
                cluster.Add(value);
            }
            if (cluster.Count > 0) result.Add(cluster.Average());
            return result;
        }
    }
}
