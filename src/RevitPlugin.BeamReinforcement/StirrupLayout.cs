using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitPlugin.BeamReinforcement.Core
{
    /// <summary>Участок балки с постоянным шагом хомутов. Координаты — вдоль оси балки, мм.</summary>
    public class StirrupZone
    {
        public double StartMm { get; set; }
        public double EndMm { get; set; }
        public double StepMm { get; set; }
        /// <summary>Ставить ли хомут и на конце зоны (зона упирается в колонну).</summary>
        public bool IncludeEnd { get; set; }
    }

    /// <summary>Опора балки (колонна) — участок вдоль оси балки, мм. Для свободного торца From = To.</summary>
    public class SupportZone
    {
        public SupportZone(double fromMm, double toMm) { FromMm = fromMm; ToMm = toMm; }
        public double FromMm { get; }
        public double ToMm { get; }
    }

    /// <summary>Шаги и длина зоны хомутов у опор по норме (сейсмика: ШНК 2.03.01-24 / СП 63 — ориентировочно, по тексту нормы не проверено).</summary>
    public static class StirrupNorms
    {
        /// <summary>Длина зоны у опоры ≥ 1,5h; шаг в ней ≤ min(h/4, 6d, 150); в середине пролёта ≤ min(h/2, 300). d — наименьший диаметр продольных стержней.</summary>
        public static (double DenseLengthMm, double DenseStepMm, double MainStepMm) Seismic(double heightMm, double minLongitudinalDiameterMm)
        {
            if (heightMm <= 0.0) throw new ArgumentException("Высота сечения должна быть положительной.");
            double d = minLongitudinalDiameterMm > 0.0 ? minLongitudinalDiameterMm : 20.0;
            double dense = Math.Min(Math.Min(heightMm / 4.0, 6.0 * d), 150.0);
            double main = Math.Min(heightMm / 2.0, 300.0);
            return (Math.Ceiling(1.5 * heightMm / 10.0) * 10.0, Math.Floor(dense / 5.0) * 5.0, Math.Floor(main / 5.0) * 5.0);
        }
    }

    public class StirrupLayoutResult
    {
        public List<double> PositionsMm { get; } = new List<double>();
        public List<string> Warnings { get; } = new List<string>();
    }

    public static class StirrupLayoutCalculator
    {
        /// <summary>Автозоны: сгущение у обоих торцов и основной шаг посередине.</summary>
        public static List<StirrupZone> BuildAutoZones(double lengthMm, double endOffsetMm, double mainStepMm, double denseStepMm, double denseZoneLengthMm)
        {
            if (lengthMm <= 0.0) throw new ArgumentException("Длина балки должна быть положительной.");
            if (endOffsetMm < 0.0) throw new ArgumentException("Отступ от торца не может быть отрицательным.");
            if (mainStepMm <= 0.0 || denseStepMm <= 0.0) throw new ArgumentException("Шаг хомутов должен быть положительным.");
            if (denseZoneLengthMm < 0.0) throw new ArgumentException("Длина зоны сгущения не может быть отрицательной.");

            double start = endOffsetMm;
            double end = lengthMm - endOffsetMm;
            if (end <= start) throw new InvalidOperationException("Отступы от торцов больше длины балки.");

            double dense = Math.Min(denseZoneLengthMm, (end - start) / 2.0);
            if (dense <= 0.0)
                return new List<StirrupZone> { new StirrupZone { StartMm = start, EndMm = end, StepMm = mainStepMm } };

            var zones = new List<StirrupZone>
            {
                new StirrupZone { StartMm = start, EndMm = start + dense, StepMm = denseStepMm }
            };
            if (end - dense > start + dense + 1e-6)
                zones.Add(new StirrupZone { StartMm = start + dense, EndMm = end - dense, StepMm = mainStepMm });
            zones.Add(new StirrupZone { StartMm = end - dense, EndMm = end, StepMm = denseStepMm });
            return zones;
        }

        /// <summary>
        /// Зоны хомутов с учётом опор: сгущение с обеих сторон каждой колонны (и у торцов), основной шаг между ними.
        /// Внутри колонны хомутов нет (если не задано иное); у грани колонны первый хомут — на расстоянии endOffsetMm.
        /// Свободный торец или колонна на торце задаются опорой с From = To (0 или длина балки); без опор сгущение только у торцов.
        /// </summary>
        public static List<StirrupZone> BuildSupportZones(double lengthMm, double endOffsetMm, double mainStepMm, double denseStepMm, double denseLengthMm,
            IReadOnlyList<SupportZone>? supports, bool stirrupsInColumns)
        {
            if (lengthMm <= 0.0) throw new ArgumentException("Длина балки должна быть положительной.");
            if (endOffsetMm < 0.0) throw new ArgumentException("Отступ от торца не может быть отрицательным.");
            if (mainStepMm <= 0.0 || denseStepMm <= 0.0) throw new ArgumentException("Шаг хомутов должен быть положительным.");
            if (denseLengthMm < 0.0) throw new ArgumentException("Длина зоны сгущения не может быть отрицательной.");

            double lo = endOffsetMm, hi = lengthMm - endOffsetMm;
            if (hi <= lo) throw new InvalidOperationException("Отступы от торцов больше длины балки.");

            var sup = new List<SupportZone>(supports ?? new List<SupportZone>());
            if (!sup.Any(s => s.FromMm <= 1.0)) sup.Add(new SupportZone(0.0, 0.0));
            if (!sup.Any(s => s.ToMm >= lengthMm - 1.0)) sup.Add(new SupportZone(lengthMm, lengthMm));

            var dense = new List<(double A, double B)>();
            var excluded = new List<(double A, double B)>();
            foreach (SupportZone s in sup)
            {
                bool column = s.ToMm - s.FromMm > 1.0;
                double a = s.FromMm - (column && !stirrupsInColumns ? endOffsetMm : 0.0);
                double b = s.ToMm + (column && !stirrupsInColumns ? endOffsetMm : 0.0);
                if (column && !stirrupsInColumns) excluded.Add((a, b));
                if (column && stirrupsInColumns) { dense.Add((s.FromMm - denseLengthMm, s.ToMm + denseLengthMm)); continue; }
                dense.Add((b, b + denseLengthMm));
                dense.Add((a - denseLengthMm, a));
            }

            var denseMerged = MergeIntervals(dense.Select(d => (Math.Max(d.A, lo), Math.Min(d.B, hi))).Where(d => d.Item2 - d.Item1 > 1e-6));
            var excludedMerged = MergeIntervals(excluded.Select(d => (Math.Max(d.A, lo), Math.Min(d.B, hi))).Where(d => d.Item2 - d.Item1 > 1e-6));

            // свободные участки между исключёнными (колоннами)
            var free = new List<(double A, double B)>();
            double cursor = lo;
            foreach (var ex in excludedMerged)
            {
                if (ex.A - cursor > 1e-6) free.Add((cursor, ex.A));
                cursor = Math.Max(cursor, ex.B);
            }
            if (hi - cursor > 1e-6) free.Add((cursor, hi));

            var zones = new List<StirrupZone>();
            foreach (var seg in free)
            {
                var pieces = new List<StirrupZone>();
                double pos = seg.A;
                foreach (var d in denseMerged)
                {
                    double a = Math.Max(d.Item1, seg.A), b = Math.Min(d.Item2, seg.B);
                    if (b - a <= 1e-6) continue;
                    if (a - pos > 1e-6) pieces.Add(new StirrupZone { StartMm = pos, EndMm = a, StepMm = mainStepMm });
                    pieces.Add(new StirrupZone { StartMm = a, EndMm = b, StepMm = denseStepMm });
                    pos = b;
                }
                if (seg.B - pos > 1e-6) pieces.Add(new StirrupZone { StartMm = pos, EndMm = seg.B, StepMm = mainStepMm });
                if (pieces.Count == 0) pieces.Add(new StirrupZone { StartMm = seg.A, EndMm = seg.B, StepMm = mainStepMm });
                pieces[pieces.Count - 1].IncludeEnd = true;
                zones.AddRange(pieces);
            }
            return zones;
        }

        private static List<(double A, double B)> MergeIntervals(IEnumerable<(double, double)> intervals)
        {
            var result = new List<(double A, double B)>();
            foreach (var iv in intervals.OrderBy(x => x.Item1))
            {
                if (result.Count > 0 && iv.Item1 <= result[result.Count - 1].B + 1e-6)
                    result[result.Count - 1] = (result[result.Count - 1].A, Math.Max(result[result.Count - 1].B, iv.Item2));
                else
                    result.Add((iv.Item1, iv.Item2));
            }
            return result;
        }

        /// <summary>
        /// Расставляет хомуты по зонам (ручным или автоматическим). Каждая зона начинается с хомута на её начале;
        /// в последней зоне хомут ставится и на её конце.
        /// </summary>
        public static StirrupLayoutResult Place(double lengthMm, IReadOnlyList<StirrupZone> zones)
        {
            if (lengthMm <= 0.0) throw new ArgumentException("Длина балки должна быть положительной.");
            if (zones == null || zones.Count == 0) throw new ArgumentException("Не задано ни одной зоны хомутов.");

            var result = new StirrupLayoutResult();
            List<StirrupZone> ordered = zones.OrderBy(z => z.StartMm).ToList();

            for (int i = 0; i < ordered.Count; i++)
            {
                StirrupZone z = ordered[i];
                if (z.StepMm <= 0.0) throw new ArgumentException($"Зона {i + 1}: шаг должен быть положительным.");
                if (z.EndMm <= z.StartMm) throw new ArgumentException($"Зона {i + 1}: конец должен быть больше начала.");
                if (z.StartMm < 0.0 || z.EndMm > lengthMm + 1e-6) throw new ArgumentException($"Зона {i + 1}: выходит за длину балки ({lengthMm:0} мм).");
                if (i > 0 && z.StartMm < ordered[i - 1].EndMm - 1e-6)
                    result.Warnings.Add($"Зоны {i} и {i + 1} перекрываются, лишние хомуты в стыке пропущены.");
            }

            for (int i = 0; i < ordered.Count; i++)
            {
                StirrupZone z = ordered[i];
                for (double p = z.StartMm; p <= z.EndMm + 1e-6; p += z.StepMm)
                    AddIfNew(result.PositionsMm, p);
                if (z.IncludeEnd) AddIfNew(result.PositionsMm, z.EndMm);
            }

            StirrupZone last = ordered[ordered.Count - 1];
            AddIfNew(result.PositionsMm, last.EndMm);

            result.PositionsMm.Sort();
            return result;
        }

        private static void AddIfNew(List<double> positions, double value)
        {
            foreach (double existing in positions)
                if (Math.Abs(existing - value) < 1.0) return;
            positions.Add(value);
        }

        /// <summary>Периметр хомута по осевой линии для сечения с учётом защитного слоя по каждой грани, без крюков, мм.</summary>
        public static double StirrupPerimeterMm(BeamSection s)
        {
            double d = s.StirrupDiameterMm;
            double w = s.WidthMm - 2.0 * s.StirrupOuterInsetSide - d;
            double h = s.HeightMm - s.StirrupOuterInsetTop - s.StirrupOuterInsetBottom - d;
            if (d <= 0.0) throw new InvalidOperationException("Диаметр хомута должен быть больше 0.");
            if (w <= 0.0 || h <= 0.0) throw new InvalidOperationException("Сечение слишком мало для хомута с таким защитным слоем.");
            return 2.0 * (w + h);
        }

        /// <summary>Периметр прямоугольного хомута по осевой линии, без крюков, мм.</summary>
        public static double StirrupPerimeterMm(double widthMm, double heightMm, double coverMm, double diameterMm)
        {
            double w = widthMm - 2.0 * coverMm - diameterMm;
            double h = heightMm - 2.0 * coverMm - diameterMm;
            if (w <= 0.0 || h <= 0.0) throw new InvalidOperationException("Сечение слишком мало для хомута с таким защитным слоем.");
            return 2.0 * (w + h);
        }
    }

    /// <summary>В какие углы ставятся замки (крюки) хомутов, чтобы они не оказывались все в одном углу.</summary>
    public enum HookPattern
    {
        /// <summary>Все хомуты замыкаются в одном углу.</summary>
        SameCorner,
        /// <summary>Чередование: верхний левый / верхний правый.</summary>
        Alternate,
        /// <summary>По кругу: верхний левый, верхний правый, нижний правый, нижний левый.</summary>
        Rotate
    }

    /// <summary>Тип замка хомута: угол отгиба концов.</summary>
    public enum HookKind
    {
        Hook135,
        Hook90,
        Hook180
    }

    /// <summary>Замок хомута: в какие углы он ставится (по кругу у последовательных хомутов), тип и длина прямого участка.</summary>
    public class HookSpec
    {
        /// <summary>Углы: 0 — верх-лево, 1 — верх-право, 2 — низ-право, 3 — низ-лево. У хомута с номером n берётся Corners[n % Count].</summary>
        public List<int> Corners { get; } = new List<int> { 0 };
        public HookKind Kind { get; set; } = HookKind.Hook135;
        /// <summary>Длина прямого участка конца хомута, мм.</summary>
        public double LegMm { get; set; }

        public int CornerFor(int stirrupIndex) => Corners[stirrupIndex % Corners.Count];

        /// <summary>Прибавка к длине хомута на два замка (прямые участки, без припуска на изгиб), мм.</summary>
        public double AllowanceMm => 2.0 * LegMm;

        public string Describe()
        {
            string[] names = { "верх-лево", "верх-право", "низ-право", "низ-лево" };
            string kind = Kind == HookKind.Hook135 ? "135°" : Kind == HookKind.Hook90 ? "90°" : "180°";
            return $"углы: {string.Join(", ", Corners.Select(c => names[c]))}; {kind}, полка {LegMm:0} мм";
        }
    }

    public static class StirrupHooks
    {
        /// <summary>Длина прямого участка по умолчанию: 6⌀, но не менее 75 мм (ориентировочно, по норме не проверено).</summary>
        public static double AutoLegMm(double stirrupDiameterMm) => Math.Max(6.0 * stirrupDiameterMm, 75.0);

        /// <summary>Замки по схеме чередования для всех петель.</summary>
        public static List<HookSpec> BuildAuto(int loopCount, HookPattern pattern, HookKind kind, double? legMm, double stirrupDiameterMm)
        {
            var specs = new List<HookSpec>();
            for (int i = 0; i < loopCount; i++)
            {
                var spec = new HookSpec { Kind = kind, LegMm = legMm ?? AutoLegMm(stirrupDiameterMm) };
                spec.Corners.Clear();
                int count = pattern == HookPattern.Rotate ? 4 : pattern == HookPattern.Alternate ? 2 : 1;
                for (int c = 0; c < count; c++) spec.Corners.Add(c);
                specs.Add(spec);
            }
            return specs;
        }

        /// <summary>
        /// Замки вручную. Строка на петлю: «петля;углы;тип;полка», например «1;1,2;135;80».
        /// Углы (с 1): 1 верх-лево, 2 верх-право, 3 низ-право, 4 низ-лево; несколько — чередуются от хомута к хомуту.
        /// Петли, которых нет в списке, получают замок в верхнем левом углу, 135°, полка по умолчанию.
        /// </summary>
        public static List<HookSpec> ParseManual(string text, int loopCount, double stirrupDiameterMm)
        {
            var specs = BuildAuto(loopCount, HookPattern.SameCorner, HookKind.Hook135, null, stirrupDiameterMm);
            int lineNo = 0;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                lineNo++;

                string[] p = line.Split(';');
                string error = $"Замки, строка {lineNo}: нужно «петля;углы;тип;полка», например 1;1,2;135;80.";
                if (p.Length < 2 || p.Length > 4 || !int.TryParse(p[0].Trim(), out int loop) || loop < 1 || loop > loopCount)
                    throw new FormatException(loopCount > 0 && p.Length >= 1 && int.TryParse(p[0].Trim(), out int n) && (n < 1 || n > loopCount)
                        ? $"Замки, строка {lineNo}: петли с номером {p[0].Trim()} нет (петель: {loopCount})."
                        : error);

                var corners = new List<int>();
                foreach (string c in p[1].Split(','))
                {
                    if (!int.TryParse(c.Trim(), out int corner) || corner < 1 || corner > 4) throw new FormatException(error);
                    corners.Add(corner - 1);
                }

                HookSpec spec = specs[loop - 1];
                spec.Corners.Clear();
                spec.Corners.AddRange(corners);

                if (p.Length > 2 && p[2].Trim().Length > 0)
                {
                    string kind = p[2].Trim();
                    if (kind == "135") spec.Kind = HookKind.Hook135;
                    else if (kind == "90") spec.Kind = HookKind.Hook90;
                    else if (kind == "180") spec.Kind = HookKind.Hook180;
                    else throw new FormatException($"Замки, строка {lineNo}: тип замка 90, 135 или 180.");
                }
                if (p.Length > 3 && p[3].Trim().Length > 0)
                {
                    if (!double.TryParse(p[3].Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double leg) || leg < 0.0)
                        throw new FormatException($"Замки, строка {lineNo}: длина полки — неотрицательное число.");
                    spec.LegMm = leg;
                }
            }
            return specs;
        }

        /// <summary>Угол замка для хомута с номером index (с нуля) при схеме чередования.</summary>
        public static int Corner(int index, HookPattern pattern)
        {
            if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
            switch (pattern)
            {
                case HookPattern.Alternate: return index % 2;
                case HookPattern.Rotate: return index % 4;
                default: return 0;
            }
        }
    }
}
