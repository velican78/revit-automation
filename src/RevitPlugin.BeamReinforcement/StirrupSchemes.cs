using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RevitPlugin.BeamReinforcement.Core
{
    public enum StirrupSchemeKind
    {
        /// <summary>Один хомут по периметру сечения (по защитному слою).</summary>
        SingleOuter,
        /// <summary>Несколько хомутов: каждый охватывает не более K стержней по ширине (на всех ярусах).</summary>
        Windows,
        /// <summary>Петли заданы пользователем.</summary>
        Manual
    }

    /// <summary>Хомут в сечении: прямоугольник по осевой линии, мм от левой/нижней грани.</summary>
    public class StirrupLoop
    {
        public double Left { get; set; }
        public double Bottom { get; set; }
        public double Right { get; set; }
        public double Top { get; set; }
        public int FirstColumn { get; set; }
        public int LastColumn { get; set; }
        public double WidthMm => Right - Left;
        public double HeightMm => Top - Bottom;
        public double PerimeterMm => 2.0 * (WidthMm + HeightMm);
    }

    /// <summary>Петля, заданная вручную: колонки стержней (с 1) и смещение в двух направлениях.</summary>
    public class ManualLoopSpec
    {
        public int FirstColumn { get; set; }
        public int LastColumn { get; set; }
        public double ShiftXMm { get; set; }
        public double ShiftYMm { get; set; }
    }

    public static class StirrupSchemeBuilder
    {
        private const double ColumnToleranceMm = 10.0;

        /// <summary>Вертикальные «колонны» стержней: различные X (с допуском), по возрастанию.</summary>
        public static List<double> Columns(IReadOnlyList<SectionBar> bars)
        {
            var columns = new List<double>();
            foreach (double x in bars.Select(b => b.X).OrderBy(x => x))
                if (columns.Count == 0 || x - columns[columns.Count - 1] > ColumnToleranceMm) columns.Add(x);
            return columns;
        }

        public static List<StirrupLoop> Build(BeamSection s, IReadOnlyList<SectionBar> bars, StirrupSchemeKind kind, int barsPerStirrup, IReadOnlyList<ManualLoopSpec>? manual)
        {
            double d = s.StirrupDiameterMm;
            if (d <= 0.0) throw new InvalidOperationException("Диаметр хомута должен быть больше 0.");

            var outer = new StirrupLoop
            {
                Left = s.StirrupOuterInsetSide + d / 2.0,
                Right = s.WidthMm - s.StirrupOuterInsetSide - d / 2.0,
                Bottom = s.StirrupOuterInsetBottom + d / 2.0,
                Top = s.HeightMm - s.StirrupOuterInsetTop - d / 2.0
            };
            if (outer.WidthMm <= 0.0 || outer.HeightMm <= 0.0)
                throw new InvalidOperationException("Сечение слишком мало для хомута с таким защитным слоем.");

            List<double> columns = Columns(bars);
            outer.FirstColumn = 0;
            outer.LastColumn = Math.Max(0, columns.Count - 1);

            if (kind == StirrupSchemeKind.SingleOuter || bars.Count == 0)
                return new List<StirrupLoop> { outer };

            var loops = new List<StirrupLoop>();
            if (kind == StirrupSchemeKind.Windows)
            {
                if (barsPerStirrup < 2) throw new ArgumentException("В хомуте должно быть не меньше 2 стержней по ширине.");
                int n = columns.Count;
                if (n <= barsPerStirrup) return new List<StirrupLoop> { outer };

                int first = 0;
                while (true)
                {
                    int last = Math.Min(first + barsPerStirrup - 1, n - 1);
                    // каждый хомут охватывает ровно K стержней: последний сдвигается назад, чтобы не охватывать меньше (4 стержня, K = 3: 1–3 и 2–4)
                    if (last == n - 1) first = Math.Max(0, n - barsPerStirrup);
                    if (loops.Count == 0 || loops[loops.Count - 1].FirstColumn != first || loops[loops.Count - 1].LastColumn != last)
                        loops.Add(FromColumns(s, bars, columns, first, last, outer));
                    if (last == n - 1) break;
                    first = last;
                }
                return loops;
            }

            if (manual == null || manual.Count == 0) throw new ArgumentException("Не задано ни одной петли хомута.");
            foreach (ManualLoopSpec spec in manual)
            {
                if (spec.FirstColumn < 1 || spec.LastColumn < spec.FirstColumn || spec.LastColumn > columns.Count)
                    throw new ArgumentException($"Петля {spec.FirstColumn}-{spec.LastColumn}: колонки стержней от 1 до {columns.Count}.");
                StirrupLoop loop = FromColumns(s, bars, columns, spec.FirstColumn - 1, spec.LastColumn - 1, outer);
                loop.Left += spec.ShiftXMm; loop.Right += spec.ShiftXMm;
                loop.Bottom += spec.ShiftYMm; loop.Top += spec.ShiftYMm;
                loops.Add(loop);
            }
            return loops;
        }

        /// <summary>Формат строк: «1-3;dx;dy» или «1-3» (колонки с 1, смещения в мм).</summary>
        public static List<ManualLoopSpec> ParseManual(string text)
        {
            var specs = new List<ManualLoopSpec>();
            int lineNo = 0;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                lineNo++;

                string[] parts = line.Split(';');
                string[] range = parts[0].Trim().Split('-');
                double dx = 0.0, dy = 0.0;
                if (range.Length != 2 || !int.TryParse(range[0].Trim(), out int a) || !int.TryParse(range[1].Trim(), out int b)
                    || (parts.Length > 1 && !double.TryParse(parts[1].Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out dx))
                    || (parts.Length > 2 && !double.TryParse(parts[2].Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out dy))
                    || parts.Length > 3)
                    throw new FormatException($"Петли хомутов, строка {lineNo}: нужно «колонки;dx;dy», например 1-3;0;0.");

                specs.Add(new ManualLoopSpec { FirstColumn = a, LastColumn = b, ShiftXMm = dx, ShiftYMm = dy });
            }
            return specs;
        }

        private static StirrupLoop FromColumns(BeamSection s, IReadOnlyList<SectionBar> bars, List<double> columns, int first, int last, StirrupLoop outer)
        {
            double d = s.StirrupDiameterMm;
            double xMin = columns[first] - ColumnToleranceMm, xMax = columns[last] + ColumnToleranceMm;
            var inside = bars.Where(b => b.X >= xMin && b.X <= xMax).ToList();

            // хомут плотно охватывает стержни: осевая линия на половину диаметра хомута от поверхности стержней
            double left = inside.Min(b => b.X - b.DiameterMm / 2.0) - d / 2.0;
            double right = inside.Max(b => b.X + b.DiameterMm / 2.0) + d / 2.0;
            double bottom = inside.Min(b => b.Y - b.DiameterMm / 2.0) - d / 2.0;
            double top = inside.Max(b => b.Y + b.DiameterMm / 2.0) + d / 2.0;

            return new StirrupLoop
            {
                Left = Math.Max(left, outer.Left),
                Right = Math.Min(right, outer.Right),
                Bottom = Math.Max(bottom, outer.Bottom),
                Top = Math.Min(top, outer.Top),
                FirstColumn = first,
                LastColumn = last
            };
        }
    }
}
