using System;
using System.Collections.Generic;

namespace RevitPlugin.BeamReinforcement.Core
{
    public class BeamSection
    {
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public double CoverTopMm { get; set; } = 25.0;
        public double CoverBottomMm { get; set; } = 25.0;
        public double CoverSideMm { get; set; } = 25.0;

        /// <summary>Диаметр хомута, мм (0 — хомутов нет).</summary>
        public double StirrupDiameterMm { get; set; }

        /// <summary>
        /// true — защитный слой считается до хомута (стержни лежат внутри хомута и касаются его);
        /// false — до поверхности рабочего стержня (хомут оказывается между стержнем и гранью).
        /// </summary>
        public bool CoverMeasuredToStirrup { get; set; } = true;

        private double Extra => CoverMeasuredToStirrup ? StirrupDiameterMm : 0.0;

        /// <summary>Расстояние от грани до поверхности рабочего стержня.</summary>
        public double BarInsetLeft => CoverSideMm + Extra;
        public double BarInsetRight => CoverSideMm + Extra;
        public double BarInsetTop => CoverTopMm + Extra;
        public double BarInsetBottom => CoverBottomMm + Extra;

        /// <summary>Расстояние от грани до наружной поверхности хомута.</summary>
        public double StirrupOuterInsetSide => CoverMeasuredToStirrup ? CoverSideMm : Math.Max(0.0, CoverSideMm - StirrupDiameterMm);
        public double StirrupOuterInsetTop => CoverMeasuredToStirrup ? CoverTopMm : Math.Max(0.0, CoverTopMm - StirrupDiameterMm);
        public double StirrupOuterInsetBottom => CoverMeasuredToStirrup ? CoverBottomMm : Math.Max(0.0, CoverBottomMm - StirrupDiameterMm);
    }

    /// <summary>Продольный стержень в сечении. X — от левой грани, Y — от нижней грани, мм.</summary>
    public class SectionBar
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double DiameterMm { get; set; }
    }

    public class SectionEvaluation
    {
        public int BarCount { get; set; }
        public double BarsAreaMm2 { get; set; }
        public double SectionAreaMm2 { get; set; }
        public double ReinforcementPercent { get; set; }
        public List<string> Warnings { get; } = new List<string>();
    }

    public static class SectionLayoutCalculator
    {
        private const double MinClearSpacingMm = 25.0;
        private const int MaxWarnings = 5;

        /// <summary>
        /// Автораскладка по периметру: по countAcross стержней в верхнем и нижнем ряду (1-й ярус)
        /// и по countAlongHeight стержней на каждой боковой грани (считая угловые).
        /// Дополнительно — 2-й ярус снизу и/или сверху (secondTier*, 0 — нет).
        /// Зазор между ярусами — tierGapMm или max(диаметр, 25 мм).
        /// </summary>
        public static List<SectionBar> BuildAutoLayout(BeamSection s, int countAcross, int countAlongHeight,
            double topDiameterMm, double bottomDiameterMm, double sideDiameterMm,
            int secondTierBottom = 0, int secondTierTop = 0, double? tierGapMm = null)
        {
            ValidateSection(s);
            if (countAcross < 2) throw new ArgumentException("Количество стержней по ширине должно быть не меньше 2.");
            if (countAlongHeight < 2) throw new ArgumentException("Количество стержней по высоте должно быть не меньше 2.");
            if (topDiameterMm <= 0.0 || bottomDiameterMm <= 0.0 || sideDiameterMm <= 0.0)
                throw new ArgumentException("Диаметры стержней должны быть положительными.");
            if (secondTierBottom < 0 || secondTierTop < 0) throw new ArgumentException("Количество стержней во 2-м ярусе не может быть отрицательным.");
            if (tierGapMm.HasValue && tierGapMm.Value < 0.0) throw new ArgumentException("Зазор между ярусами не может быть отрицательным.");

            double maxD = Math.Max(topDiameterMm, Math.Max(bottomDiameterMm, sideDiameterMm));
            double xLeft = s.BarInsetLeft + maxD / 2.0;
            double xRight = s.WidthMm - s.BarInsetRight - maxD / 2.0;
            double yBottom = s.BarInsetBottom + bottomDiameterMm / 2.0;
            double yTop = s.HeightMm - s.BarInsetTop - topDiameterMm / 2.0;
            if (xRight <= xLeft || yTop <= yBottom)
                throw new InvalidOperationException("Сечение слишком мало для заданных защитных слоёв и диаметров.");

            var bars = new List<SectionBar>();
            for (int i = 0; i < countAcross; i++)
            {
                double x = xLeft + (xRight - xLeft) * i / (countAcross - 1);
                bars.Add(new SectionBar { X = x, Y = yTop, DiameterMm = topDiameterMm });
                bars.Add(new SectionBar { X = x, Y = yBottom, DiameterMm = bottomDiameterMm });
            }

            int middle = countAlongHeight - 2;
            for (int j = 1; j <= middle; j++)
            {
                double y = yBottom + (yTop - yBottom) * j / (middle + 1);
                bars.Add(new SectionBar { X = xLeft, Y = y, DiameterMm = sideDiameterMm });
                bars.Add(new SectionBar { X = xRight, Y = y, DiameterMm = sideDiameterMm });
            }

            if (secondTierBottom > 0)
            {
                double gap = tierGapMm ?? Math.Max(bottomDiameterMm, MinClearSpacingMm);
                AddTier(bars, secondTierBottom, countAcross, xLeft, xRight, yBottom + bottomDiameterMm + gap, bottomDiameterMm);
            }
            if (secondTierTop > 0)
            {
                double gap = tierGapMm ?? Math.Max(topDiameterMm, MinClearSpacingMm);
                AddTier(bars, secondTierTop, countAcross, xLeft, xRight, yTop - topDiameterMm - gap, topDiameterMm);
            }
            return bars;
        }

        /// <summary>2-й ярус: при том же количестве, что в 1-м, стержни стоят над стержнями 1-го яруса, иначе равномерно по ширине.</summary>
        private static void AddTier(List<SectionBar> bars, int count, int firstTierCount, double xLeft, double xRight, double y, double diameter)
        {
            for (int i = 0; i < count; i++)
            {
                double x;
                if (count == 1) x = (xLeft + xRight) / 2.0;
                else if (count == firstTierCount) x = xLeft + (xRight - xLeft) * i / (firstTierCount - 1);
                else x = xLeft + (xRight - xLeft) * i / (count - 1);
                bars.Add(new SectionBar { X = x, Y = y, DiameterMm = diameter });
            }
        }

        /// <summary>Площадь арматуры, процент армирования и предупреждения (защитный слой, зазоры между стержнями).</summary>
        public static SectionEvaluation Evaluate(BeamSection s, IReadOnlyList<SectionBar> bars)
        {
            ValidateSection(s);
            var result = new SectionEvaluation
            {
                BarCount = bars.Count,
                SectionAreaMm2 = s.WidthMm * s.HeightMm
            };

            int warningCount = 0;
            void Warn(string text)
            {
                warningCount++;
                if (result.Warnings.Count < MaxWarnings) result.Warnings.Add(text);
            }

            for (int i = 0; i < bars.Count; i++)
            {
                SectionBar b = bars[i];
                double r = b.DiameterMm / 2.0;
                result.BarsAreaMm2 += Math.PI * b.DiameterMm * b.DiameterMm / 4.0;

                if (b.X - r < s.BarInsetLeft - 0.01 || s.WidthMm - b.X - r < s.BarInsetRight - 0.01 ||
                    b.Y - r < s.BarInsetBottom - 0.01 || s.HeightMm - b.Y - r < s.BarInsetTop - 0.01)
                    Warn($"Стержень №{i + 1} не выдерживает защитный слой{(s.CoverMeasuredToStirrup ? " (с учётом хомута)" : "")}.");

                for (int j = i + 1; j < bars.Count; j++)
                {
                    SectionBar c = bars[j];
                    double centers = Math.Sqrt((b.X - c.X) * (b.X - c.X) + (b.Y - c.Y) * (b.Y - c.Y));
                    double clear = centers - (b.DiameterMm + c.DiameterMm) / 2.0;
                    double required = Math.Max(Math.Max(b.DiameterMm, c.DiameterMm), MinClearSpacingMm);
                    if (clear < required - 0.01)
                        Warn($"Стержни №{i + 1} и №{j + 1}: зазор {clear:0} мм, нужно не меньше {required:0} мм.");
                }
            }

            if (warningCount > result.Warnings.Count)
                result.Warnings.Add($"…и ещё предупреждений: {warningCount - result.Warnings.Count}.");

            result.ReinforcementPercent = result.SectionAreaMm2 > 0.0 ? result.BarsAreaMm2 / result.SectionAreaMm2 * 100.0 : 0.0;
            return result;
        }

        private static void ValidateSection(BeamSection s)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            if (s.WidthMm <= 0.0 || s.HeightMm <= 0.0) throw new ArgumentException("Размеры сечения должны быть положительными.");
            if (s.CoverTopMm < 0.0 || s.CoverBottomMm < 0.0 || s.CoverSideMm < 0.0) throw new ArgumentException("Защитный слой не может быть отрицательным.");
            if (s.StirrupDiameterMm < 0.0) throw new ArgumentException("Диаметр хомута не может быть отрицательным.");
        }
    }
}
