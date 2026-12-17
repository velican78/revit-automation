using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitPlugin.BeamReinforcement.Core
{
    public enum QuantityDisplay
    {
        Pieces,
        RunningMeters,
        Both
    }

    public class QuantityLine
    {
        public string Name { get; set; } = "";
        public double DiameterMm { get; set; }
        public int Count { get; set; }
        public double LengthEachMm { get; set; }
        /// <summary>Позиция учитывается только штуками (например, муфты): без метров и массы.</summary>
        public bool CountOnly { get; set; }
        public double TotalLengthM => Count * LengthEachMm / 1000.0;
        /// <summary>Масса по формуле d²/162 кг/м.</summary>
        public double MassKg => CountOnly ? 0.0 : TotalLengthM * DiameterMm * DiameterMm / 162.0;

        public string Format(QuantityDisplay display)
        {
            if (CountOnly) return $"{Name} ⌀{DiameterMm:0.#}: {Count} шт.";
            string pieces = $"{Count} шт. × {LengthEachMm:0} мм";
            string meters = $"{TotalLengthM:0.0} м.п., {MassKg:0.0} кг";
            switch (display)
            {
                case QuantityDisplay.Pieces: return $"{Name} ⌀{DiameterMm:0.#}: {pieces}";
                case QuantityDisplay.RunningMeters: return $"{Name} ⌀{DiameterMm:0.#}: {meters}";
                default: return $"{Name} ⌀{DiameterMm:0.#}: {pieces} = {meters}";
            }
        }
    }

    public static class QuantityCalculator
    {
        /// <summary>Продольные стержни по диаметрам. Длина стержня = длина балки − 2 × защитный слой с торцов (без нахлёстов и выпусков).</summary>
        public static List<QuantityLine> Longitudinal(IReadOnlyList<SectionBar> bars, double beamLengthMm, double endCoverMm)
        {
            double barLength = beamLengthMm - 2.0 * endCoverMm;
            if (barLength <= 0.0) throw new InvalidOperationException("Защитный слой с торцов больше длины балки.");

            return bars
                .GroupBy(b => Math.Round(b.DiameterMm, 1))
                .OrderByDescending(g => g.Key)
                .Select(g => new QuantityLine { Name = "Продольные", DiameterMm = g.Key, Count = g.Count(), LengthEachMm = barLength })
                .ToList();
        }

        /// <summary>
        /// Продольные стержни с учётом соединения по длине: куски по диаметрам и муфты.
        /// Разбежка: в каждом ряду (одинаковый Y) каждый второй стержень идёт со сдвигом стыка.
        /// </summary>
        public static List<QuantityLine> LongitudinalSpliced(IReadOnlyList<SectionBar> bars, double beamLengthMm, double endCoverMm, SpliceOptions options)
        {
            double barLength = beamLengthMm - 2.0 * endCoverMm;
            if (barLength <= 0.0) throw new InvalidOperationException("Защитный слой с торцов больше длины балки.");

            var pieces = new Dictionary<(double D, double L), int>();
            var couplers = new Dictionary<double, int>();

            int[] staggerGroups = SpliceStagger.GroupsFor(bars);
            for (int i = 0; i < bars.Count; i++)
            {
                SectionBar bar = bars[i];
                double d = Math.Round(bar.DiameterMm, 1);
                double lap = options.LapLengthResolver != null ? options.LapLengthResolver(d) : options.LapLengthMm;
                BarSplicePlan plan = SplicePlanner.PlanStaggered(barLength, options, lap, staggerGroups[i]);

                foreach (BarPiece piece in plan.Pieces)
                {
                    var key = (d, Math.Round(piece.LengthMm, 0));
                    pieces[key] = pieces.TryGetValue(key, out int c) ? c + 1 : 1;
                }
                if (options.Kind == SpliceKind.Mechanical && plan.SpliceCount > 0)
                    couplers[d] = couplers.TryGetValue(d, out int cc) ? cc + plan.SpliceCount : plan.SpliceCount;
            }

            var lines = pieces
                .OrderByDescending(p => p.Key.D).ThenByDescending(p => p.Key.L)
                .Select(p => new QuantityLine { Name = "Продольные", DiameterMm = p.Key.D, Count = p.Value, LengthEachMm = p.Key.L })
                .ToList();
            lines.AddRange(couplers.OrderByDescending(c => c.Key)
                .Select(c => new QuantityLine { Name = "Муфты", DiameterMm = c.Key, Count = c.Value, LengthEachMm = options.CouplerLengthMm, CountOnly = true }));
            return lines;
        }

        public static QuantityLine Stirrups(int count, double diameterMm, double perimeterMm)
        {
            return new QuantityLine { Name = "Хомуты", DiameterMm = diameterMm, Count = count, LengthEachMm = perimeterMm };
        }
    }
}
