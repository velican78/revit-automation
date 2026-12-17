using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitPlugin.BeamReinforcement.Core
{
    [Flags]
    public enum SnapMode
    {
        None = 0,
        /// <summary>К четырём угловым позициям (на защитном слое).</summary>
        Corners = 1,
        /// <summary>К линиям защитного слоя у граней сечения (по X и Y независимо).</summary>
        Faces = 2,
        /// <summary>К сетке 5 мм.</summary>
        Grid = 4,
        /// <summary>К X или Y уже стоящих стержней (выравнивание по горизонтали и вертикали).</summary>
        Bars = 8,
        /// <summary>К линиям ярусов: над или под стоящим стержнем на расстоянии с допустимым зазором.</summary>
        Tiers = 16
    }

    public enum AlignMode
    {
        SameY,
        SameX,
        DistributeHorizontally,
        DistributeVertically
    }

    public class BarInfo
    {
        public int Number { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double DiameterMm { get; set; }
        public double AreaMm2 { get; set; }
        /// <summary>Расстояния от поверхности стержня до граней сечения, мм.</summary>
        public double ToLeftMm { get; set; }
        public double ToRightMm { get; set; }
        public double ToTopMm { get; set; }
        public double ToBottomMm { get; set; }
        /// <summary>Наименьший зазор до соседнего стержня (между поверхностями), мм; null — стержень один.</summary>
        public double? NearestClearMm { get; set; }
        public int? NearestNumber { get; set; }
    }

    public static class BarEditing
    {
        public static (double X, double Y) Snap(BeamSection s, double x, double y, double diameterMm, SnapMode mode, IReadOnlyList<SectionBar> bars, double gridMm = 5.0, double thresholdMm = 25.0)
        {
            double minX = s.BarInsetLeft + diameterMm / 2.0;
            double maxX = s.WidthMm - s.BarInsetRight - diameterMm / 2.0;
            double minY = s.BarInsetBottom + diameterMm / 2.0;
            double maxY = s.HeightMm - s.BarInsetTop - diameterMm / 2.0;
            if (maxX < minX || maxY < minY)
                throw new InvalidOperationException("Сечение слишком мало для стержня такого диаметра.");

            if ((mode & SnapMode.Grid) != 0 && gridMm > 0.0)
            {
                x = Math.Round(x / gridMm) * gridMm;
                y = Math.Round(y / gridMm) * gridMm;
            }

            if ((mode & SnapMode.Bars) != 0 && bars.Count > 0)
            {
                SectionBar nearestX = bars.OrderBy(b => Math.Abs(b.X - x)).First();
                if (Math.Abs(nearestX.X - x) <= thresholdMm) x = nearestX.X;
                SectionBar nearestY = bars.OrderBy(b => Math.Abs(b.Y - y)).First();
                if (Math.Abs(nearestY.Y - y) <= thresholdMm) y = nearestY.Y;
            }

            if ((mode & SnapMode.Tiers) != 0)
            {
                // над/под существующим стержнем: расстояние между осями = (d1 + d2) / 2 + max(d1, d2, 25)
                double bestDy = thresholdMm;
                foreach (SectionBar b in bars)
                {
                    double pitch = (b.DiameterMm + diameterMm) / 2.0 + Math.Max(Math.Max(b.DiameterMm, diameterMm), 25.0);
                    foreach (double candidate in new[] { b.Y + pitch, b.Y - pitch })
                    {
                        double dy = Math.Abs(candidate - y);
                        if (dy <= bestDy && Math.Abs(b.X - x) <= thresholdMm * 2.0)
                        {
                            bestDy = dy;
                            y = candidate;
                            x = b.X;
                        }
                    }
                }
            }

            x = Math.Max(minX, Math.Min(maxX, x));
            y = Math.Max(minY, Math.Min(maxY, y));

            if ((mode & SnapMode.Faces) != 0)
            {
                if (Math.Abs(x - minX) <= thresholdMm) x = minX;
                else if (Math.Abs(x - maxX) <= thresholdMm) x = maxX;
                if (Math.Abs(y - minY) <= thresholdMm) y = minY;
                else if (Math.Abs(y - maxY) <= thresholdMm) y = maxY;
            }

            if ((mode & SnapMode.Corners) != 0)
            {
                double radius = thresholdMm * 2.0;
                foreach (double cx in new[] { minX, maxX })
                    foreach (double cy in new[] { minY, maxY })
                        if (Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) <= radius) { x = cx; y = cy; }
            }

            return (x, y);
        }

        /// <summary>Выравнивание выбранных стержней. За образец берётся первый выбранный.</summary>
        public static void Align(BeamSection s, IReadOnlyList<SectionBar> selected, AlignMode mode)
        {
            if (selected.Count < 2) throw new ArgumentException("Для выравнивания выберите минимум два стержня.");

            switch (mode)
            {
                case AlignMode.SameY:
                    foreach (SectionBar bar in selected) bar.Y = selected[0].Y;
                    break;
                case AlignMode.SameX:
                    foreach (SectionBar bar in selected) bar.X = selected[0].X;
                    break;
                case AlignMode.DistributeHorizontally:
                {
                    if (selected.Count < 3) throw new ArgumentException("Для равномерного распределения выберите минимум три стержня.");
                    List<SectionBar> ordered = selected.OrderBy(b => b.X).ToList();
                    double first = ordered[0].X, last = ordered[ordered.Count - 1].X;
                    for (int i = 1; i < ordered.Count - 1; i++) ordered[i].X = first + (last - first) * i / (ordered.Count - 1);
                    break;
                }
                case AlignMode.DistributeVertically:
                {
                    if (selected.Count < 3) throw new ArgumentException("Для равномерного распределения выберите минимум три стержня.");
                    List<SectionBar> ordered = selected.OrderBy(b => b.Y).ToList();
                    double first = ordered[0].Y, last = ordered[ordered.Count - 1].Y;
                    for (int i = 1; i < ordered.Count - 1; i++) ordered[i].Y = first + (last - first) * i / (ordered.Count - 1);
                    break;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode));
            }
        }

        public static BarInfo Describe(BeamSection s, IReadOnlyList<SectionBar> bars, int index)
        {
            SectionBar b = bars[index];
            double r = b.DiameterMm / 2.0;
            var info = new BarInfo
            {
                Number = index + 1,
                X = b.X,
                Y = b.Y,
                DiameterMm = b.DiameterMm,
                AreaMm2 = Math.PI * b.DiameterMm * b.DiameterMm / 4.0,
                ToLeftMm = b.X - r,
                ToRightMm = s.WidthMm - b.X - r,
                ToBottomMm = b.Y - r,
                ToTopMm = s.HeightMm - b.Y - r
            };

            for (int j = 0; j < bars.Count; j++)
            {
                if (j == index) continue;
                SectionBar c = bars[j];
                double clear = Math.Sqrt((b.X - c.X) * (b.X - c.X) + (b.Y - c.Y) * (b.Y - c.Y)) - (b.DiameterMm + c.DiameterMm) / 2.0;
                if (info.NearestClearMm == null || clear < info.NearestClearMm.Value)
                {
                    info.NearestClearMm = clear;
                    info.NearestNumber = j + 1;
                }
            }
            return info;
        }
    }
}
