using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitPlugin.BeamReinforcement.Core
{
    /// <summary>Кусок продольного стержня. Координаты вдоль оси балки от начала стержня, мм.</summary>
    public class PlannedPiece
    {
        public double StartMm { get; set; }
        public double EndMm { get; set; }
        /// <summary>Смещение по высоте сечения (для соседних кусков в нахлёсте, чтобы они не сливались), мм.</summary>
        public double ShiftYMm { get; set; }
        public double ShiftXMm { get; set; }
        /// <summary>Нахлёст с предыдущим / со следующим куском, мм (0 — нет). Кусок с нахлёстами смещается по высоте на LapOffsetMm только в зоне нахлёста.</summary>
        public double LapStartMm { get; set; }
        public double LapEndMm { get; set; }
        public double LapOffsetMm { get; set; }
    }

    public class PlannedBar
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double DiameterMm { get; set; }
        /// <summary>Смещение по высоте (мм, к центру сечения) заделки в колонну у начала / у конца балки: обход стержней другой балки в колонне; 0 — без отгиба.</summary>
        public double StartJogMm { get; set; }
        public double EndJogMm { get; set; }
        public List<PlannedPiece> Pieces { get; } = new List<PlannedPiece>();
    }

    public class PlannedStirrup
    {
        /// <summary>Положение вдоль балки от её начала, мм.</summary>
        public double PositionMm { get; set; }
        public double Left { get; set; }
        public double Right { get; set; }
        public double Bottom { get; set; }
        public double Top { get; set; }
        public double DiameterMm { get; set; }
        /// <summary>Угол замка: 0 верх-лево, 1 верх-право, 2 низ-право, 3 низ-лево.</summary>
        public int Corner { get; set; }
        public HookKind Kind { get; set; }
        public int LoopNumber { get; set; }
        /// <summary>Расстояние от угла замка до начала и до конца контура вдоль ножек, мм: концы стержня стоят у центра углового стержня, и гибы замков охватывают его.</summary>
        public double StartInsetMm { get; set; }
        public double EndInsetMm { get; set; }
    }

    /// <summary>Что создать в одной балке: продольные стержни (с кусками) и хомуты, в координатах сечения и балки (мм).</summary>
    public class BeamRebarPlan
    {
        public double LengthMm { get; set; }
        public double EndCoverMm { get; set; }
        /// <summary>На сколько продольные стержни заходят в колонну у начала / у конца балки, мм (сверх длины балки за вычетом защитных слоёв).</summary>
        public double StartExtensionMm { get; set; }
        public double EndExtensionMm { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public List<PlannedBar> Bars { get; } = new List<PlannedBar>();
        public List<PlannedStirrup> Stirrups { get; } = new List<PlannedStirrup>();

        /// <summary>Замечания расчёта (например, стержни не удалось развести без пересечения).</summary>
        public List<string> Warnings { get; } = new List<string>();

        public int LongitudinalPieceCount => Bars.Sum(b => b.Pieces.Count);
    }

    public static class BeamRebarPlanner
    {
        /// <param name="stirrupPositionsMm">Положения хомутов вдоль балки от её начала.</param>
        /// <param name="hooks">Замки по петлям (может быть короче числа петель — тогда замок в верхнем левом углу, 135°).</param>
        public static BeamRebarPlan Build(BeamSection section, IReadOnlyList<SectionBar> bars, IReadOnlyList<StirrupLoop> loops, IReadOnlyList<HookSpec> hooks,
            IReadOnlyList<double> stirrupPositionsMm, double lengthMm, double endCoverMm, SpliceOptions options,
            double startExtensionMm = 0.0, double endExtensionMm = 0.0, double stirrupBendDiameterMm = 0.0,
            IReadOnlyList<SupportZone>? spliceKeepOut = null)
        {
            if (section == null) throw new ArgumentNullException(nameof(section));
            // угловые стержни ложатся в гиб хомута, а не пересекают его дугу
            bars = BendClearance.Apply(bars, loops, section.StirrupDiameterMm, stirrupBendDiameterMm);
            startExtensionMm = Math.Max(0.0, startExtensionMm);
            endExtensionMm = Math.Max(0.0, endExtensionMm);
            double barLength = lengthMm - 2.0 * endCoverMm + startExtensionMm + endExtensionMm;
            if (barLength <= 0.0) throw new InvalidOperationException("Защитный слой с торцов больше длины балки.");

            var plan = new BeamRebarPlan { LengthMm = lengthMm, EndCoverMm = endCoverMm, StartExtensionMm = startExtensionMm, EndExtensionMm = endExtensionMm, WidthMm = section.WidthMm, HeightMm = section.HeightMm };

            int[] staggerGroups = SpliceStagger.GroupsFor(bars);
            // стыки не должны попадать в узлы колонн: зоны опор переводятся в координаты, отсчитываемые от начала стержня
            List<(double From, double To)>? keepOut = null;
            if (spliceKeepOut != null && spliceKeepOut.Count > 0)
            {
                double barStart = endCoverMm - startExtensionMm;
                keepOut = new List<(double From, double To)>();
                foreach (SupportZone zone in spliceKeepOut) keepOut.Add((zone.FromMm - barStart, zone.ToMm - barStart));
            }
            int clashes = 0;
            for (int i = 0; i < bars.Count; i++)
            {
                SectionBar bar = bars[i];
                double d = Math.Round(bar.DiameterMm, 1);
                double lap = options.LapLengthResolver != null ? options.LapLengthResolver(d) : options.LapLengthMm;
                BarSplicePlan splice = SplicePlanner.PlanStaggered(barLength, options, lap, staggerGroups[i], keepOut);

                var planned = new PlannedBar { X = bar.X, Y = bar.Y, DiameterMm = bar.DiameterMm };
                for (int p = 0; p < splice.Pieces.Count; p++)
                {
                    BarPiece piece = splice.Pieces[p];
                    var item = new PlannedPiece { StartMm = piece.StartMm, EndMm = piece.EndMm };

                    // куски внахлёст лежат на одной оси: каждый второй уводится вбок, чтобы не пересекать соседний кусок и другие стержни
                    if (options.Kind == SpliceKind.Lap && p % 2 == 1)
                    {
                        if (!TryOffset(bar, bars, i, section, out double shiftX, out double shiftY)) clashes++;
                        item.LapOffsetMm = shiftY;
                        item.LapStartMm = Math.Max(0.0, splice.Pieces[p - 1].EndMm - piece.StartMm);
                        item.LapEndMm = p + 1 < splice.Pieces.Count ? Math.Max(0.0, piece.EndMm - splice.Pieces[p + 1].StartMm) : 0.0;
                    }
                    planned.Pieces.Add(item);
                }
                plan.Bars.Add(planned);
            }
            if (clashes > 0)
                plan.Warnings.Add($"Стержней, которые в нахлёсте не удалось развести без пересечения с соседними: {clashes}. Увеличьте расстояние между стержнями.");

            // Петли, которые пересекаются в сечении, лежали бы в одной плоскости и пересекали друг друга:
            // каждой следующей пересекающейся петле даётся сдвиг вдоль балки на диаметр хомута (с зазором 1 мм).
            double[] loopShift = LoopShifts(loops, section.StirrupDiameterMm);
            var insets = loops.Select(l => HookInsets(l, bars, section.StirrupDiameterMm)).ToList();

            for (int n = 0; n < stirrupPositionsMm.Count; n++)
            {
                for (int i = 0; i < loops.Count; i++)
                {
                    StirrupLoop loop = loops[i];
                    HookSpec? hook = i < hooks.Count ? hooks[i] : null;
                    plan.Stirrups.Add(new PlannedStirrup
                    {
                        PositionMm = Math.Min(stirrupPositionsMm[n] + loopShift[i], Math.Max(0.0, lengthMm - endCoverMm)),
                        Left = loop.Left, Right = loop.Right, Bottom = loop.Bottom, Top = loop.Top,
                        DiameterMm = section.StirrupDiameterMm,
                        Corner = hook != null ? hook.CornerFor(n) : 0,
                        StartInsetMm = insets[i][(hook != null ? hook.CornerFor(n) : 0) % 4].Start,
                        EndInsetMm = insets[i][(hook != null ? hook.CornerFor(n) : 0) % 4].End,
                        Kind = hook != null ? hook.Kind : HookKind.Hook135,
                        LoopNumber = i + 1
                    });
                }
            }
            return plan;
        }

        /// <summary>Для каждого из четырёх углов петли: на сколько концы стержня отступают от угла вдоль ножек (проекция центра ближайшего стержня на ножки).</summary>
        public static (double Start, double End)[] HookInsets(StirrupLoop loop, IReadOnlyList<SectionBar> bars, double stirrupDiameterMm)
        {
            // углы: верх-лево, верх-право, низ-право, низ-лево; контур начинается в углу и идёт к следующему, заканчивается на ножке от предыдущего
            var v = new[] { (X: loop.Left, Y: loop.Top), (X: loop.Right, Y: loop.Top), (X: loop.Right, Y: loop.Bottom), (X: loop.Left, Y: loop.Bottom) };
            var result = new (double Start, double End)[4];
            double fallback = Math.Max(3.0 * stirrupDiameterMm, 20.0);
            for (int c = 0; c < 4; c++)
            {
                var v0 = v[c]; var v1 = v[(c + 1) % 4]; var v3 = v[(c + 3) % 4];
                double l1 = Math.Sqrt((v1.X - v0.X) * (v1.X - v0.X) + (v1.Y - v0.Y) * (v1.Y - v0.Y));
                double l3 = Math.Sqrt((v3.X - v0.X) * (v3.X - v0.X) + (v3.Y - v0.Y) * (v3.Y - v0.Y));
                if (l1 < 1.0 || l3 < 1.0 || bars.Count == 0) { result[c] = (fallback, fallback); continue; }

                SectionBar? near = null; double best = double.MaxValue;
                foreach (SectionBar b in bars)
                {
                    double dd = (b.X - v0.X) * (b.X - v0.X) + (b.Y - v0.Y) * (b.Y - v0.Y);
                    if (dd < best) { best = dd; near = b; }
                }
                if (near == null || Math.Sqrt(best) > 70.0) { result[c] = (fallback, fallback); continue; }

                double rx = near.X - v0.X, ry = near.Y - v0.Y;
                double s = rx * (v1.X - v0.X) / l1 + ry * (v1.Y - v0.Y) / l1;
                double e = rx * (v3.X - v0.X) / l3 + ry * (v3.Y - v0.Y) / l3;
                result[c] = (Math.Min(Math.Max(s, stirrupDiameterMm), 60.0), Math.Min(Math.Max(e, stirrupDiameterMm), 60.0));
            }
            return result;
        }

        /// <summary>Сдвиг каждой петли вдоль балки: жадная раскраска — петля получает наименьший номер, не занятый ранее пересекающимися петлями.</summary>
        public static double[] LoopShifts(IReadOnlyList<StirrupLoop> loops, double stirrupDiameterMm)
        {
            var color = new int[loops.Count];
            for (int i = 0; i < loops.Count; i++)
            {
                var used = new HashSet<int>();
                for (int j = 0; j < i; j++)
                {
                    bool overlap = loops[i].Left < loops[j].Right && loops[j].Left < loops[i].Right
                        && loops[i].Bottom < loops[j].Top && loops[j].Bottom < loops[i].Top;
                    if (overlap) used.Add(color[j]);
                }
                int c = 0;
                while (used.Contains(c)) c++;
                color[i] = c;
            }
            return color.Select(c => c * (stirrupDiameterMm + 1.0)).ToArray();
        }

        /// <summary>Смещение куска внахлёст на диаметр стержня по высоте. false — свободного места нет.</summary>
        private static bool TryOffset(SectionBar bar, IReadOnlyList<SectionBar> all, int selfIndex, BeamSection section, out double shiftX, out double shiftY)
        {
            double d = bar.DiameterMm;
            // только по высоте: отгиб куска нахлёста лежит в вертикальной плоскости стержня (сначала к центру сечения, затем от центра)
            var candidates = new[]
            {
                (X: 0.0, Y: (bar.Y < section.HeightMm / 2.0 ? 1.0 : -1.0) * d),
                (X: 0.0, Y: (bar.Y < section.HeightMm / 2.0 ? -1.0 : 1.0) * d)
            };

            foreach (var c in candidates)
            {
                double x = bar.X + c.X, y = bar.Y + c.Y;
                bool inside = x - d / 2.0 >= 0.0 && x + d / 2.0 <= section.WidthMm && y - d / 2.0 >= 0.0 && y + d / 2.0 <= section.HeightMm;
                bool free = true;
                for (int j = 0; j < all.Count && free; j++)
                {
                    if (j == selfIndex) continue;
                    double dx = x - all[j].X, dy = y - all[j].Y;
                    if (Math.Sqrt(dx * dx + dy * dy) < (d + all[j].DiameterMm) / 2.0 + 1.0) free = false;
                }
                if (inside && free)
                {
                    shiftX = c.X;
                    shiftY = c.Y;
                    return true;
                }
            }
            shiftX = 0.0;
            shiftY = 0.0;
            return false;
        }
    }
}
