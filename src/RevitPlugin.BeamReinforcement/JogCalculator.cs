using System;

namespace RevitPlugin.BeamReinforcement.Core
{
    public class JogResult
    {
        /// <summary>Требуемое смещение оси стержня (расстояние между осями пересекающихся стержней), мм.</summary>
        public double OffsetMm { get; set; }
        /// <summary>Длина участка, на котором стержень уходит в сторону (по оси стержня), мм.</summary>
        public double RunMm { get; set; }
        /// <summary>Длина наклонного участка, мм.</summary>
        public double InclinedLengthMm { get; set; }
        /// <summary>Прибавка к длине стержня на один отгиб (в одну сторону), мм.</summary>
        public double ExtraLengthPerBendMm { get; set; }
        public double AngleDegrees { get; set; }
    }

    /// <summary>
    /// Отгиб стержня для обхода пересекающегося стержня: смещаем ось на (d1 + d2) / 2 + зазор,
    /// наклонный участок задаётся уклоном 1 : slopeRun (по умолчанию 1 : 6).
    /// </summary>
    public static class JogCalculator
    {
        /// <param name="crossedBarDiameterMm">Диаметр стержня, который обходим.</param>
        /// <param name="jogBarDiameterMm">Диаметр стержня, который делает отгиб.</param>
        /// <param name="clearGapMm">Зазор между стержнями; если не задан — max(d1, d2, 25 мм).</param>
        /// <param name="slopeRun">Уклон отгиба 1 : slopeRun (1 = 45°, 6 ≈ 9.5°).</param>
        public static JogResult Calculate(double crossedBarDiameterMm, double jogBarDiameterMm, double? clearGapMm = null, double slopeRun = 6.0)
        {
            if (crossedBarDiameterMm <= 0.0 || jogBarDiameterMm <= 0.0) throw new ArgumentException("Диаметры должны быть положительными.");
            if (slopeRun < 1.0) throw new ArgumentException("Уклон отгиба не может быть круче 1 : 1 (45°).");
            double gap = clearGapMm ?? Math.Max(Math.Max(crossedBarDiameterMm, jogBarDiameterMm), 25.0);
            if (gap < 0.0) throw new ArgumentException("Зазор не может быть отрицательным.");

            double offset = (crossedBarDiameterMm + jogBarDiameterMm) / 2.0 + gap;
            double run = offset * slopeRun;
            double inclined = Math.Sqrt(offset * offset + run * run);
            return new JogResult
            {
                OffsetMm = offset,
                RunMm = run,
                InclinedLengthMm = inclined,
                ExtraLengthPerBendMm = inclined - run,
                AngleDegrees = Math.Atan(1.0 / slopeRun) * 180.0 / Math.PI
            };
        }
    }
}
