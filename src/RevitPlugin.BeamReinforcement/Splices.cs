using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitPlugin.BeamReinforcement.Core
{
    /// <summary>Способ соединения стержней по длине (по аналогии с вариантами разделения арматуры в ModPlus).</summary>
    public enum SpliceKind
    {
        /// <summary>Не разделять: стержень идёт одним куском.</summary>
        None,
        /// <summary>Нахлёст: соседние стержни перекрываются на длину нахлёста.</summary>
        Lap,
        /// <summary>Механическое соединение: стержни встык, на каждом стыке муфта.</summary>
        Mechanical,
        /// <summary>Стык встык с зазором (без муфты, для арматуры, соединяемой сваркой или другим способом).</summary>
        Butt
    }

    public class SpliceOptions
    {
        public SpliceKind Kind { get; set; } = SpliceKind.None;
        /// <summary>Длина стандартного стержня, мм.</summary>
        public double StockLengthMm { get; set; } = 11700.0;
        /// <summary>Длина нахлёста, мм (для Lap).</summary>
        public double LapLengthMm { get; set; }
        /// <summary>Длина нахлёста в зависимости от диаметра стержня (например, по норме); если задана, LapLengthMm не используется.</summary>
        public Func<double, double>? LapLengthResolver { get; set; }
        /// <summary>Разбежка = длина нахлёста, округлённая вверх до 50 мм (вместо StaggerMm).</summary>
        public bool AutoStagger { get; set; }
        /// <summary>Разбежка стыков: каждый второй стержень в ряду сдвигается к началу на эту величину, мм (0 — без разбежки).</summary>
        public double StaggerMm { get; set; }
        /// <summary>Длина муфты, мм (для Mechanical). Только для информации и учёта, длину стержней не меняет.</summary>
        public double CouplerLengthMm { get; set; }
        /// <summary>Зазор между торцами, мм (для Butt).</summary>
        public double GapMm { get; set; }
    }

    public class BarPiece
    {
        public double StartMm { get; set; }
        public double EndMm { get; set; }
        public double LengthMm => EndMm - StartMm;
    }

    public class BarSplicePlan
    {
        public List<BarPiece> Pieces { get; } = new List<BarPiece>();
        public int SpliceCount => Math.Max(0, Pieces.Count - 1);
        public double TotalLengthMm => Pieces.Sum(p => p.LengthMm);
    }

    /// <summary>
    /// Разбежка стыков: стержни делятся на группы, стыки соседних групп сдвинуты друг от друга минимум на 1,3 длины нахлёста
    /// (ближе стыки считаются находящимися в одном сечении). Группы чередуются по стержням в ряду, а соседние ряды сдвинуты на одну группу,
    /// чтобы стыки верхних и нижних стержней тоже не совпадали.
    /// </summary>
    public static class SpliceStagger
    {
        public const int Groups = 3;
        public const double MinSpacingFactor = 1.3;

        /// <summary>Номер группы разбежки для каждого стержня (в порядке списка).</summary>
        public static int[] GroupsFor(IReadOnlyList<SectionBar> bars)
        {
            var result = new int[bars.Count];
            var rows = bars.Select((bar, index) => (Bar: bar, Index: index))
                .GroupBy(t => Math.Round(t.Bar.Y / 5.0))
                .OrderByDescending(g => g.Key)
                .ToList();
            for (int r = 0; r < rows.Count; r++)
            {
                int k = 0;
                foreach (var item in rows[r].OrderBy(t => t.Bar.X))
                {
                    result[item.Index] = (r + k) % Groups;
                    k++;
                }
            }
            return result;
        }

        /// <summary>Шаг между группами, мм: автоматически 1,3·lap (округлено вверх до 50 мм), иначе заданная вручную разбежка.</summary>
        public static double UnitMm(SpliceOptions options, double lapMm)
            => options.AutoStagger ? Math.Ceiling(MinSpacingFactor * lapMm / 50.0) * 50.0 : options.StaggerMm;
    }

    public static class SplicePlanner
    {
        /// <summary>Разбивает стержень с учётом группы разбежки; если сдвиг группы не помещается в длину стержня, берётся ближайшая меньшая группа.</summary>
        public static BarSplicePlan PlanStaggered(double barLengthMm, SpliceOptions options, double lapMm, int group,
            IReadOnlyList<(double From, double To)>? keepOut = null)
        {
            var local = new SpliceOptions
            {
                Kind = options.Kind,
                StockLengthMm = options.StockLengthMm,
                LapLengthMm = lapMm,
                CouplerLengthMm = options.CouplerLengthMm,
                GapMm = options.GapMm
            };

            double unit = SpliceStagger.UnitMm(options, lapMm);
            double lap = options.Kind == SpliceKind.Lap ? lapMm : 0.0;
            double maxShift = options.StockLengthMm - lap - 51.0;
            int g = Math.Max(0, group);
            while (g > 0 && g * unit > maxShift) g--;

            local.StaggerMm = g * unit;
            return Plan(barLengthMm, local, g > 0 && local.StaggerMm > 0.0, keepOut);
        }

        /// <summary>
        /// Сдвигает конец куска (стык) назад, если стык попадает в запретную зону (узел колонны); сдвиг группы разбежки сохраняется,
        /// поэтому стыки соседних стержней по-прежнему разнесены. Если сдвинуть нельзя, стык остаётся.
        /// </summary>
        private static double AvoidKeepOut(double end, double start, double lap, double gap, double stagger, IReadOnlyList<(double From, double To)>? keepOut)
        {
            if (keepOut == null || keepOut.Count == 0) return end;
            const double margin = 50.0;
            double half = lap > 0.0 ? 0.0 : 50.0;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                double from = end - lap - half, to = end + gap + half;
                bool hit = false;
                foreach (var zone in keepOut)
                {
                    if (zone.To <= zone.From || to <= zone.From || from >= zone.To) continue;
                    double candidate = zone.From - margin - gap - half - stagger;
                    if (candidate - start < lap + 300.0) return end;
                    end = candidate;
                    hit = true;
                    break;
                }
                if (!hit) return end;
            }
            return end;
        }

        /// <summary>Разбивает стержень длиной barLengthMm на куски не длиннее StockLengthMm. shifted — стержень со смещённым стыком (разбежка).</summary>
        public static BarSplicePlan Plan(double barLengthMm, SpliceOptions o, bool shifted, IReadOnlyList<(double From, double To)>? keepOut = null)
        {
            if (barLengthMm <= 0.0) throw new ArgumentException("Длина стержня должна быть положительной.");
            if (o.StockLengthMm <= 0.0) throw new ArgumentException("Длина стандартного стержня должна быть положительной.");

            var plan = new BarSplicePlan();
            if (o.Kind == SpliceKind.None || barLengthMm <= o.StockLengthMm)
            {
                plan.Pieces.Add(new BarPiece { StartMm = 0.0, EndMm = barLengthMm });
                return plan;
            }

            double lap = o.Kind == SpliceKind.Lap ? o.LapLengthMm : 0.0;
            double gap = o.Kind == SpliceKind.Butt ? o.GapMm : 0.0;
            if (o.Kind == SpliceKind.Lap && lap <= 0.0) throw new ArgumentException("Для нахлёста задайте длину нахлёста.");
            if (o.StockLengthMm <= lap + 1.0) throw new ArgumentException("Длина стандартного стержня должна быть больше длины нахлёста.");

            double stagger = shifted ? o.StaggerMm : 0.0;
            if (stagger >= o.StockLengthMm - lap - 1.0) throw new ArgumentException("Разбежка стыков слишком большая для выбранной длины стержня.");

            double start = 0.0;
            double end = o.StockLengthMm - stagger;
            while (true)
            {
                if (end >= barLengthMm - 1e-6)
                {
                    plan.Pieces.Add(new BarPiece { StartMm = start, EndMm = barLengthMm });
                    break;
                }

                end = AvoidKeepOut(end, start, lap, gap, stagger, keepOut);
                plan.Pieces.Add(new BarPiece { StartMm = start, EndMm = end });
                start = end - lap + gap;
                end = start + o.StockLengthMm;
            }
            return plan;
        }
    }
}
