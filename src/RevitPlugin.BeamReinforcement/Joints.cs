using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitPlugin.BeamReinforcement.Core
{
    /// <summary>Ось балки в плане, мм.</summary>
    public class BeamAxis
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public double X1 { get; set; }
        public double Y1 { get; set; }
        public double X2 { get; set; }
        public double Y2 { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        /// <summary>Отметка оси балки (среднее по концам), мм.</summary>
        public double ElevationMm { get; set; }
        public string LevelName { get; set; } = "";
        /// <summary>Откуда взяты размеры сечения: «параметры», «имя типа», «габариты» или пусто.</summary>
        public string SizeSource { get; set; } = "";
        public double Length => Math.Sqrt((X2 - X1) * (X2 - X1) + (Y2 - Y1) * (Y2 - Y1));
    }

    public enum JointType
    {
        /// <summary>Г-образный: две балки встречаются концами под углом.</summary>
        Corner,
        /// <summary>Т-образный: балка упирается концом в другую или две балки с одной линии + третья.</summary>
        Tee,
        /// <summary>Пересечение: две балки проходят друг через друга (четыре «луча»).</summary>
        Cross,
        /// <summary>Узел из пяти и более лучей.</summary>
        Complex
    }

    /// <summary>«Луч» балки, выходящий из узла.</summary>
    public class JointArm
    {
        public string BeamId { get; set; } = "";
        public double DirX { get; set; }
        public double DirY { get; set; }
        /// <summary>Балка проходит через узел (даёт два луча).</summary>
        public bool BeamPassesThrough { get; set; }
    }

    public class JointNode
    {
        public int Number { get; set; }
        public JointType Type { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public List<JointArm> Arms { get; } = new List<JointArm>();
        /// <summary>Для Т-узла: балка, упирающаяся в линию двух других лучей.</summary>
        public string? StemBeamId { get; set; }
        /// <summary>Для Г-узла: угол между балками, градусы.</summary>
        public double AngleDegrees { get; set; }
        /// <summary>Пояснения, как определены лучи узла (например, «балка заходит за ось на 180 мм, принята за упирающуюся»).</summary>
        public List<string> Details { get; } = new List<string>();
    }

    /// <summary>Балки одной отметки (этажа) и найденные среди них узлы. Узлы разных этажей не смешиваются.</summary>
    public class LevelJoints
    {
        public int Index { get; set; }
        public string Label { get; set; } = "";
        public double ElevationMm { get; set; }
        public List<BeamAxis> Beams { get; } = new List<BeamAxis>();
        public List<JointNode> Nodes { get; } = new List<JointNode>();
    }

    public static class JointDetector
    {
        /// <summary>Разбивает балки по отметкам (балки с разницей отметок не больше допуска — один этаж) и ищет узлы на каждом этаже отдельно.</summary>
        public static List<LevelJoints> DetectByLevel(IReadOnlyList<BeamAxis> beams, double toleranceMm, double elevationToleranceMm)
        {
            if (elevationToleranceMm < 0.0) throw new ArgumentException("Допуск по высоте не может быть отрицательным.");

            var levels = new List<LevelJoints>();
            LevelJoints? current = null;
            double lastElevation = 0.0;
            foreach (BeamAxis b in beams.OrderBy(b => b.ElevationMm))
            {
                if (current == null || b.ElevationMm - lastElevation > elevationToleranceMm)
                {
                    current = new LevelJoints { Index = levels.Count, ElevationMm = b.ElevationMm };
                    levels.Add(current);
                }
                current.Beams.Add(b);
                lastElevation = b.ElevationMm;
            }

            foreach (LevelJoints level in levels)
            {
                string name = level.Beams.Select(b => b.LevelName).FirstOrDefault(n => !string.IsNullOrEmpty(n)) ?? "";
                level.Label = (name.Length > 0 ? name + ", " : "") + $"отметка {level.ElevationMm:0} мм ({level.Beams.Count} балок)";
                level.Nodes.AddRange(Detect(level.Beams, toleranceMm));
            }
            return levels;
        }

        private const double CollinearToleranceDeg = 10.0;

        /// <summary>Ищет узлы по осям балок в плане (проекция на XY).</summary>
        public static List<JointNode> Detect(IReadOnlyList<BeamAxis> beams, double toleranceMm = 100.0)
        {
            if (toleranceMm <= 0.0) throw new ArgumentException("Допуск поиска узлов должен быть положительным.");

            // 1. Кандидаты: концы балок и точки пересечения серединных частей
            var candidates = new List<(double X, double Y)>();
            foreach (BeamAxis b in beams)
            {
                candidates.Add((b.X1, b.Y1));
                candidates.Add((b.X2, b.Y2));
            }
            for (int i = 0; i < beams.Count; i++)
                for (int j = i + 1; j < beams.Count; j++)
                    if (TryInteriorIntersection(beams[i], beams[j], toleranceMm, out double px, out double py))
                        candidates.Add((px, py));

            // 2. Объединяем близкие точки в центры узлов
            var centers = new List<(double X, double Y, int N)>();
            foreach (var p in candidates)
            {
                int found = -1;
                for (int k = 0; k < centers.Count; k++)
                    if (Dist(p.X, p.Y, centers[k].X, centers[k].Y) <= toleranceMm) { found = k; break; }

                if (found < 0) centers.Add((p.X, p.Y, 1));
                else
                {
                    var c = centers[found];
                    centers[found] = ((c.X * c.N + p.X) / (c.N + 1), (c.Y * c.N + p.Y) / (c.N + 1), c.N + 1);
                }
            }

            // 3. Классифицируем по «лучам»
            var nodes = new List<JointNode>();
            foreach (var c in centers.OrderBy(c => c.X).ThenBy(c => c.Y))
            {
                var node = new JointNode { X = c.X, Y = c.Y };

                // Балки, чья ось проходит через узел
                List<BeamAxis> touching = beams.Where(b => b.Length > 2.0 * toleranceMm && DistanceToSegment(c.X, c.Y, b) <= toleranceMm).ToList();
                foreach (BeamAxis b in touching)
                {
                    double dx = (b.X2 - b.X1) / b.Length, dy = (b.Y2 - b.Y1) / b.Length;

                    // Балка, заходящая за ось другой балки не дальше её полуширины, физически упирается в неё (Т-узел),
                    // а не пересекает: поэтому допуск конца = допуск + полуширина самой широкой из остальных балок узла.
                    double otherHalfWidth = touching.Where(o => o != b).Select(o => o.WidthMm / 2.0).DefaultIfEmpty(0.0).Max();
                    double endTolerance = toleranceMm + otherHalfWidth;
                    double d1 = Dist(c.X, c.Y, b.X1, b.Y1), d2 = Dist(c.X, c.Y, b.X2, b.Y2);
                    string name = string.IsNullOrEmpty(b.Name) ? b.Id : b.Name + " (" + b.Id + ")";

                    if (d1 <= endTolerance)
                    {
                        node.Arms.Add(new JointArm { BeamId = b.Id, DirX = dx, DirY = dy });
                        if (d1 > toleranceMm) node.Details.Add($"Балка {name} заходит за ось на {d1:0} мм (в пределах полуширины {otherHalfWidth:0}) — принята за упирающуюся.");
                    }
                    else if (d2 <= endTolerance)
                    {
                        node.Arms.Add(new JointArm { BeamId = b.Id, DirX = -dx, DirY = -dy });
                        if (d2 > toleranceMm) node.Details.Add($"Балка {name} заходит за ось на {d2:0} мм (в пределах полуширины {otherHalfWidth:0}) — принята за упирающуюся.");
                    }
                    else
                    {
                        node.Arms.Add(new JointArm { BeamId = b.Id, DirX = dx, DirY = dy, BeamPassesThrough = true });
                        node.Arms.Add(new JointArm { BeamId = b.Id, DirX = -dx, DirY = -dy, BeamPassesThrough = true });
                        node.Details.Add($"Балка {name} проходит через узел (до ближайшего конца {Math.Min(d1, d2):0} мм).");
                    }
                }

                if (node.Arms.Select(a => a.BeamId).Distinct().Count() < 2) continue;
                if (!Classify(node)) continue;
                nodes.Add(node);
            }

            for (int i = 0; i < nodes.Count; i++) nodes[i].Number = i + 1;
            return nodes;
        }

        private static bool Classify(JointNode node)
        {
            int n = node.Arms.Count;
            if (n == 2)
            {
                double angle = AngleBetween(node.Arms[0], node.Arms[1]);
                if (angle > 180.0 - CollinearToleranceDeg || angle < CollinearToleranceDeg) return false;
                node.Type = JointType.Corner;
                node.AngleDegrees = angle;
                return true;
            }

            if (n == 3)
            {
                node.Type = JointType.Tee;
                for (int i = 0; i < 3; i++)
                    for (int j = i + 1; j < 3; j++)
                        if (AngleBetween(node.Arms[i], node.Arms[j]) >= 180.0 - CollinearToleranceDeg)
                            node.StemBeamId = node.Arms[3 - i - j].BeamId;
                return true;
            }

            node.Type = n == 4 ? JointType.Cross : JointType.Complex;
            return n >= 4;
        }

        private static double AngleBetween(JointArm a, JointArm b)
        {
            double dot = Math.Max(-1.0, Math.Min(1.0, a.DirX * b.DirX + a.DirY * b.DirY));
            return Math.Acos(dot) * 180.0 / Math.PI;
        }

        private static double Dist(double x1, double y1, double x2, double y2)
            => Math.Sqrt((x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2));

        private static double DistanceToSegment(double px, double py, BeamAxis b)
        {
            double dx = b.X2 - b.X1, dy = b.Y2 - b.Y1;
            double lenSq = dx * dx + dy * dy;
            double t = lenSq < 1e-9 ? 0.0 : ((px - b.X1) * dx + (py - b.Y1) * dy) / lenSq;
            t = Math.Max(0.0, Math.Min(1.0, t));
            return Dist(px, py, b.X1 + t * dx, b.Y1 + t * dy);
        }

        /// <summary>Пересечение серединных частей двух балок (обе точки не ближе допуска к концам).</summary>
        private static bool TryInteriorIntersection(BeamAxis a, BeamAxis b, double tolerance, out double x, out double y)
        {
            x = y = 0.0;
            double rx = a.X2 - a.X1, ry = a.Y2 - a.Y1;
            double sx = b.X2 - b.X1, sy = b.Y2 - b.Y1;
            double denom = rx * sy - ry * sx;
            if (Math.Abs(denom) < 1e-9) return false;

            double qpx = b.X1 - a.X1, qpy = b.Y1 - a.Y1;
            double t = (qpx * sy - qpy * sx) / denom;
            double u = (qpx * ry - qpy * rx) / denom;

            double lenA = a.Length, lenB = b.Length;
            if (lenA <= 0.0 || lenB <= 0.0) return false;
            if (t * lenA <= tolerance || (1.0 - t) * lenA <= tolerance) return false;
            if (u * lenB <= tolerance || (1.0 - u) * lenB <= tolerance) return false;

            x = a.X1 + t * rx;
            y = a.Y1 + t * ry;
            return true;
        }
    }
}
