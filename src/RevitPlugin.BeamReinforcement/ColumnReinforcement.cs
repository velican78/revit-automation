using System;
using System.Collections.Generic;
using System.Linq;
using RevitPlugin.Contracts;

namespace RevitPlugin.BeamReinforcement.Core
{
    /// <summary>Продольный стержень колонны. Координаты — от центра сечения: X вдоль ширины, Y вдоль глубины (оси колонны), мм.</summary>
    public class ColumnBar
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double DiameterMm { get; set; }
        public double BottomLapOffsetMm { get; set; }
        public double TopLapOffsetMm { get; set; }
    }

    /// <summary>Хомут колонны на высоте ZMm от низа; прямоугольник по оси стержня хомута.</summary>
    public class ColumnTie
    {
        public double ZMm { get; set; }
        public bool IsJointTie { get; set; }
        public double Left { get; set; }
        public double Right { get; set; }
        public double Bottom { get; set; }
        public double Top { get; set; }
        public double DiameterMm { get; set; }
        public int Corner { get; set; }
        public HookKind Kind { get; set; }
        public double StartInsetMm { get; set; }
        public double EndInsetMm { get; set; }
    }

    public class ColumnTieZone
    {
        public double StartMm { get; set; }
        public double EndMm { get; set; }
        public double MaxSpacingMm { get; set; } = 100.0;
    }

    public enum ColumnSeismicityBand { Six, SevenToNine, AboveNine }
    public enum ColumnFrameSystem { MomentFrame, FrameWithShearWalls }
    public enum EurocodeDuctilityClass { DCL, DCM, DCH }
    public enum AciSeismicDesignCategory { A, B, C, D, E, F }

    /// <summary>Выпуск сверху для связи со следующим этажом: по наличию колонны выше, всегда или не делать (верхний этаж).</summary>
    public enum TopExtensionMode { Auto, Always, Never }

    /// <summary>На чём стоит колонна: от этого зависит, какой элемент модели считается фундаментом.</summary>
    public enum FoundationKind { Isolated, Strip, Slab, Pile }

    /// <summary>Выпуск из фундамента: вертикальный стержень с отгибом внизу. Z от низа колонны (отрицательный — в фундаменте), мм.</summary>
    public class ColumnStarter
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double DiameterMm { get; set; }
        public double ZBottomMm { get; set; }
        public double ZTopMm { get; set; }
        /// <summary>Направление и длина нижнего отгиба (к центру сечения); 0 — прямой стержень.</summary>
        public double LegDirX { get; set; }
        public double LegDirY { get; set; }
        public double LegMm { get; set; }
    }

    public class ColumnPlan
    {
        public double WidthMm { get; set; }
        public double DepthMm { get; set; }
        public double HeightMm { get; set; }
        public double BottomMm { get; set; }
        public double TopMm { get; set; }
        public List<ColumnBar> Bars { get; } = new List<ColumnBar>();
        public List<ColumnTie> Ties { get; } = new List<ColumnTie>();
        public List<ColumnStarter> Starters { get; } = new List<ColumnStarter>();
        /// <summary>Нахлёст стержней колонны с выпусками (и с колонной ниже), мм.</summary>
        public double LapMm { get; set; }
        /// <summary>Высота, по которой раскладывались хомуты (до низа ригелей или вся высота колонны), мм.</summary>
        public double TieHeightMm { get; set; }
        public List<string> Warnings { get; } = new List<string>();
    }

    public class ColumnSettings
    {
        public double CoverMm { get; set; } = 30.0;
        public double BarDiameterMm { get; set; } = 20.0;
        public int CountAlongWidth { get; set; } = 3;
        public int CountAlongDepth { get; set; } = 3;
        public double TieDiameterMm { get; set; } = 8.0;
        public bool UseNorm { get; set; } = true;
        public bool UseSeismicJointTies { get; set; } = true;
        /// <summary>Раскладка хомутов от низа колонны до низа ригелей (свободная высота); в зоне ригелей — отдельно.</summary>
        public bool TiesByClearHeight { get; set; } = true;
        /// <summary>Ставить ли хомуты внутри узла (по высоте ригелей, в пересечении с балками).</summary>
        public bool TiesInsideJoint { get; set; } = false;
        public CalculationStandard Standard { get; set; } = CalculationStandard.Uzbek_SHNK;
        public EurocodeGeneration EurocodeGeneration { get; set; } = EurocodeGeneration.FirstGeneration;
        public ColumnSeismicityBand SeismicityBand { get; set; } = ColumnSeismicityBand.SevenToNine;
        public ColumnFrameSystem FrameSystem { get; set; } = ColumnFrameSystem.MomentFrame;
        public EurocodeDuctilityClass EurocodeDuctility { get; set; } = EurocodeDuctilityClass.DCM;
        public AciSeismicDesignCategory AciCategory { get; set; } = AciSeismicDesignCategory.D;
        public AciCodeEdition AciEdition { get; set; } = AciCodeEdition.ACI318_19;
        public double DenseLengthMm { get; set; } = 600.0;
        public double DenseStepMm { get; set; } = 100.0;
        public double MidStepMm { get; set; } = 200.0;
        public double FirstTieOffsetMm { get; set; } = 50.0;
        public double BottomOffsetMm { get; set; } = 30.0;
        public double TopExtensionMm { get; set; }
        public HookKind HookKind { get; set; } = HookKind.Hook135;
        /// <summary>Начинать армирование с выпусков из фундамента: стержни с анкеровкой в фундамент и выпуском над ним на длину нахлёста.</summary>
        public bool StartFromFoundation { get; set; } = true;
        public bool BottomLapConnection { get; set; }
        public FoundationKind Foundation { get; set; } = FoundationKind.Isolated;
        /// <summary>Толщина фундамента, мм (0 — взять из модели).</summary>
        public double FoundationThicknessMm { get; set; }
        public double FoundationBottomCoverMm { get; set; } = 50.0;
        /// <summary>Длина нижнего отгиба выпуска и нахлёст выпуска с колонной, в диаметрах стержня.</summary>
        public double StarterLegFactor { get; set; } = 10.0;
        public double StarterLapFactor { get; set; } = 40.0;
        /// <summary>Нахлёст выпуска с колонной, мм (0 — StarterLapFactor·d). В окне по умолчанию считается по норме, пользователь может задать свой.</summary>
        public double StarterLapMm { get; set; }
        public TopExtensionMode TopMode { get; set; } = TopExtensionMode.Auto;

        public double LapMm => StarterLapMm > 0.0 ? StarterLapMm : StarterLapFactor * BarDiameterMm;
        public ColumnSettings Copy() => (ColumnSettings)MemberwiseClone();
    }

    public static class ColumnPlanner
    {
        /// <summary>
        /// Зоны хомутов у торцов колонны по сейсмике (ориентировочно, по тексту нормы не проверено): длина ≥ max(hmax, H/6, 500),
        /// шаг ≤ min(6d, bmin/2, 100); в средней части ≤ min(15d, bmin, 500). d — диаметр продольных стержней.
        /// </summary>
        public static (double DenseLengthMm, double DenseStepMm, double MidStepMm) NormZones(double widthMm, double depthMm, double heightMm, double barDiameterMm)
        {
            double hmax = Math.Max(widthMm, depthMm), bmin = Math.Min(widthMm, depthMm);
            double dense = Math.Ceiling(Math.Max(Math.Max(hmax, heightMm / 6.0), 500.0) / 50.0) * 50.0;
            double denseStep = Math.Floor(Math.Min(Math.Min(6.0 * barDiameterMm, bmin / 2.0), 100.0) / 5.0) * 5.0;
            double mid = Math.Floor(Math.Min(Math.Min(15.0 * barDiameterMm, bmin), 500.0) / 5.0) * 5.0;
            return (dense, denseStep, mid);
        }

        public static (double DenseLengthMm, double DenseStepMm, double MidStepMm) NormZones(
            double widthMm, double depthMm, double heightMm, ColumnSettings settings)
        {
            double bmin = Math.Min(widthMm, depthMm);
            double hmax = Math.Max(widthMm, depthMm);
            double longitudinalDiameter = settings.BarDiameterMm;
            double generalStep;

            switch (settings.Standard)
            {
                case CalculationStandard.Global_Eurocode:
                case CalculationStandard.Global_International:
                    generalStep = Math.Min(Math.Min(20.0 * longitudinalDiameter, bmin), 400.0);
                    if (settings.EurocodeDuctility == EurocodeDuctilityClass.DCL)
                        return (0.0, generalStep, generalStep);
                    double ecDense = Math.Max(Math.Max(hmax, heightMm / 6.0), 450.0);
                    double ecStep = settings.EurocodeDuctility == EurocodeDuctilityClass.DCH ? 75.0 : 100.0;
                    return (ecDense, Math.Min(generalStep, ecStep), generalStep);

                case CalculationStandard.Global_ACI:
                    generalStep = Math.Min(Math.Min(16.0 * longitudinalDiameter, 48.0 * settings.TieDiameterMm), bmin);
                    if (settings.AciCategory == AciSeismicDesignCategory.A
                        || settings.AciCategory == AciSeismicDesignCategory.B
                        || settings.AciCategory == AciSeismicDesignCategory.C)
                        return (0.0, generalStep, generalStep);
                    double aciDense = Math.Max(Math.Max(hmax, heightMm / 6.0), 450.0);
                    double aciStep = Math.Min(Math.Min(bmin / 4.0, 6.0 * longitudinalDiameter), 150.0);
                    return (aciDense, Math.Min(generalStep, aciStep), generalStep);

                case CalculationStandard.Russian_SP63:
                    generalStep = Math.Min(15.0 * longitudinalDiameter, 500.0);
                    if (settings.SeismicityBand == ColumnSeismicityBand.Six)
                        return (0.0, generalStep, generalStep);
                    double ruDense = Math.Max(Math.Max(hmax, heightMm / 6.0), 500.0);
                    double ruStep = settings.SeismicityBand == ColumnSeismicityBand.AboveNine ? 70.0 : 100.0;
                    return (ruDense, Math.Min(generalStep, ruStep), generalStep);

                case CalculationStandard.Uzbek_SHNK:
                case CalculationStandard.Uzbek_KMK:
                    if (settings.SeismicityBand == ColumnSeismicityBand.Six)
                    {
                        generalStep = Math.Min(600.0, 2.0 * bmin);
                        return (0.0, generalStep, generalStep);
                    }
                    double uzDense = Math.Ceiling(Math.Max(Math.Max(hmax, heightMm / 6.0), 500.0) / 50.0) * 50.0;
                    double uzDenseStep = Math.Floor(Math.Min(Math.Min(6.0 * longitudinalDiameter, bmin / 2.0),
                        settings.SeismicityBand == ColumnSeismicityBand.AboveNine ? 70.0 : 100.0) / 5.0) * 5.0;
                    double uzMidStep = Math.Floor(Math.Min(Math.Min(15.0 * longitudinalDiameter, bmin), 500.0) / 5.0) * 5.0;
                    return (uzDense, uzDenseStep, uzMidStep);

                default:
                    throw new ArgumentOutOfRangeException(nameof(settings.Standard), settings.Standard, "Неизвестный стандарт армирования колонн.");
            }
        }

        public static double JointTieSpacing(ColumnSettings settings)
        {
            switch (settings.Standard)
            {
                case CalculationStandard.Uzbek_SHNK:
                    return settings.SeismicityBand == ColumnSeismicityBand.AboveNine ? 70.0 : 100.0;
                case CalculationStandard.Russian_SP63:
                    return settings.SeismicityBand == ColumnSeismicityBand.AboveNine ? 70.0 : 100.0;
                case CalculationStandard.Global_Eurocode:
                    return settings.EurocodeDuctility == EurocodeDuctilityClass.DCH ? 75.0 : 100.0;
                case CalculationStandard.Global_ACI:
                    return 100.0;
                case CalculationStandard.Uzbek_KMK:
                    return 100.0;
                case CalculationStandard.Global_International:
                    return 100.0;
                default:
                    throw new ArgumentOutOfRangeException(nameof(settings.Standard), settings.Standard, "Неизвестный стандарт армирования колонн.");
            }
        }

        /// <summary>Стержни по периметру: по ширине и по глубине заданное число стержней (углы входят в оба числа).</summary>
        public static List<ColumnBar> PerimeterBars(double widthMm, double depthMm, double coverMm, double tieDiameterMm, double barDiameterMm, int countAlongWidth, int countAlongDepth)
        {
            if (countAlongWidth < 2 || countAlongDepth < 2) throw new ArgumentException("По каждой стороне нужно не меньше двух стержней.");
            double inset = coverMm + tieDiameterMm + barDiameterMm / 2.0;
            double halfX = widthMm / 2.0 - inset, halfY = depthMm / 2.0 - inset;
            if (halfX <= 0.0 || halfY <= 0.0) throw new InvalidOperationException("Защитный слой и хомут не оставляют места для стержней в сечении.");

            var bars = new List<ColumnBar>();
            for (int i = 0; i < countAlongWidth; i++)
            {
                double x = -halfX + 2.0 * halfX * i / (countAlongWidth - 1);
                bars.Add(new ColumnBar { X = x, Y = -halfY, DiameterMm = barDiameterMm });
                bars.Add(new ColumnBar { X = x, Y = halfY, DiameterMm = barDiameterMm });
            }
            for (int j = 1; j < countAlongDepth - 1; j++)
            {
                double y = -halfY + 2.0 * halfY * j / (countAlongDepth - 1);
                bars.Add(new ColumnBar { X = -halfX, Y = y, DiameterMm = barDiameterMm });
                bars.Add(new ColumnBar { X = halfX, Y = y, DiameterMm = barDiameterMm });
            }
            return bars;
        }

        /// <summary>Отметки хомутов по высоте (от низа колонны): сгущение у обоих торцов, в середине основной шаг.</summary>
        public static List<double> TiePositions(double heightMm, double firstOffsetMm, double denseLengthMm, double denseStepMm, double midStepMm)
        {
            if (heightMm <= 0.0) throw new ArgumentException("Высота колонны должна быть положительной.");
            if (denseStepMm <= 0.0 || midStepMm <= 0.0) throw new ArgumentException("Шаг хомутов должен быть положительным.");
            double lo = Math.Max(0.0, firstOffsetMm), hi = heightMm - Math.Max(0.0, firstOffsetMm);
            if (hi <= lo) throw new InvalidOperationException("Отступ первого хомута больше высоты колонны.");

            var positions = new List<double>();
            void Add(double z) { if (positions.Count == 0 || z - positions[positions.Count - 1] > 1.0) positions.Add(z); }

            double denseEndLow = Math.Min(lo + denseLengthMm, hi);
            double denseStartHigh = Math.Max(hi - denseLengthMm, denseEndLow);

            for (double z = lo; z <= denseEndLow + 1e-6; z += denseStepMm) Add(z);
            if (denseStartHigh > denseEndLow + 1e-6)
            {
                for (double z = positions[positions.Count - 1] + midStepMm; z < denseStartHigh - denseStepMm * 0.5; z += midStepMm) Add(z);
                for (double z = denseStartHigh; z <= hi + 1e-6; z += denseStepMm) Add(z);
            }
            Add(hi);
            return positions;
        }

        public static List<double> AddJointTiePositions(IReadOnlyList<double> positions, IReadOnlyList<ColumnTieZone> jointZones)
        {
            var ordered = positions.OrderBy(z => z).ToList();
            if (ordered.Count < 2 || jointZones.Count == 0) return ordered;

            var additions = new List<double>();
            for (int i = 0; i + 1 < ordered.Count; i++)
            {
                double start = ordered[i], end = ordered[i + 1];
                double maxSpacing = jointZones
                    .Where(zone => zone.StartMm < end && zone.EndMm > start)
                    .Select(zone => zone.MaxSpacingMm)
                    .DefaultIfEmpty(double.PositiveInfinity)
                    .Min();
                if (double.IsInfinity(maxSpacing)) continue;
                if (maxSpacing <= 0.0) throw new ArgumentException("Предельный шаг хомутов в узле должен быть положительным.");

                int divisions = (int)Math.Ceiling((end - start) / maxSpacing);
                for (int part = 1; part < divisions; part++)
                    additions.Add(start + (end - start) * part / divisions);
            }

            return ordered.Concat(additions).OrderBy(z => z)
                .Aggregate(new List<double>(), (result, z) =>
                {
                    if (result.Count == 0 || z - result[result.Count - 1] > 1.0) result.Add(z);
                    return result;
                });
        }

        public static ColumnPlan Build(double widthMm, double depthMm, double heightMm, ColumnSettings s, double tieBendDiameterMm = 0.0, double anchorDepthMm = 0.0, IReadOnlyList<ColumnTieZone>? jointZones = null)
        {
            var plan = new ColumnPlan { WidthMm = widthMm, DepthMm = depthMm, HeightMm = heightMm };
            IReadOnlyList<ColumnTieZone> effectiveJointZones = s.UseSeismicJointTies && jointZones != null
                ? jointZones
                : Array.Empty<ColumnTieZone>();
            if (effectiveJointZones.Count > 0 && s.Standard == CalculationStandard.Uzbek_SHNK && s.TieDiameterMm < 8.0)
                throw new ArgumentException("По ШНҚ 2.01.03-26, п. 298, диаметр хомута в жёстком узле должен быть не менее 8 мм.");

            List<ColumnBar> bars = PerimeterBars(widthMm, depthMm, s.CoverMm, s.TieDiameterMm, s.BarDiameterMm, s.CountAlongWidth, s.CountAlongDepth);

            // хомут по оси стержня: на половину диаметра хомута внутрь от наружной грани (защитный слой — до поверхности хомута)
            double tieHalf = s.TieDiameterMm / 2.0;
            var loop = new StirrupLoop
            {
                Left = -widthMm / 2.0 + s.CoverMm + tieHalf,
                Right = widthMm / 2.0 - s.CoverMm - tieHalf,
                Bottom = -depthMm / 2.0 + s.CoverMm + tieHalf,
                Top = depthMm / 2.0 - s.CoverMm - tieHalf
            };

            // угловые стержни ложатся в гиб хомута
            var asSection = bars.Select(b => new SectionBar { X = b.X, Y = b.Y, DiameterMm = b.DiameterMm }).ToList();
            List<SectionBar> adjusted = BendClearance.Apply(asSection, new[] { loop }, s.TieDiameterMm, tieBendDiameterMm);
            for (int i = 0; i < bars.Count; i++) { bars[i].X = adjusted[i].X; bars[i].Y = adjusted[i].Y; }
            plan.Bars.AddRange(bars);

            // Продольные стержни начинаются от нижней отметки колонны.
            // Отступ s.BottomOffsetMm относится к первой позиции хомута, не к торцу стержня.
            plan.BottomMm = 0.0;
            plan.LapMm = s.LapMm;
            plan.TopMm = heightMm + Math.Max(0.0, s.TopExtensionMm) - (s.TopExtensionMm > 0.0 ? 0.0 : s.CoverMm);

            double lapStaggerMm = Math.Ceiling(1.5 * plan.LapMm / 10.0) * 10.0;
            double bottomOffsetMm = 0.0;
            if (s.BottomLapConnection && plan.LapMm > 0.0)
            {
                double returnLengthMm = 6.0 * (s.BarDiameterMm + 5.0);
                if (heightMm > lapStaggerMm + plan.LapMm + returnLengthMm)
                    bottomOffsetMm = lapStaggerMm;
                else
                    plan.Warnings.Add($"Высоты колонны недостаточно для разбежки нахлёстов 50 % (требуется более {lapStaggerMm + plan.LapMm + returnLengthMm:0} мм); нижние стыки оставлены на одной отметке.");
            }

            for (int i = 0; i < bars.Count; i++)
            {
                double stagger = i % 2 == 1 ? lapStaggerMm : 0.0;
                bars[i].BottomLapOffsetMm = bottomOffsetMm > 0.0 ? stagger : 0.0;
                bars[i].TopLapOffsetMm = s.TopExtensionMm > 0.0 ? stagger : 0.0;
            }

            // высота раскладки хомутов: от низа колонны до низа ригелей; внутри узла (высота ригелей) хомуты ставятся отдельно или не ставятся
            IReadOnlyList<ColumnTieZone> allZones = jointZones ?? (IReadOnlyList<ColumnTieZone>)Array.Empty<ColumnTieZone>();
            double tieHeight = heightMm;
            if (s.TiesByClearHeight && allZones.Count > 0)
            {
                double clear = heightMm;
                foreach (ColumnTieZone zone in allZones)
                    if (zone.EndMm >= heightMm - 50.0 && zone.StartMm > 0.0 && zone.StartMm < clear) clear = zone.StartMm;
                if (clear < heightMm && clear > 2.0 * s.FirstTieOffsetMm + 2.0 * s.DenseStepMm) tieHeight = clear;
            }

            double dense = s.DenseLengthMm, denseStep = s.DenseStepMm, mid = s.MidStepMm;
            if (s.UseNorm)
            {
                var norm = NormZones(widthMm, depthMm, tieHeight, s);
                dense = norm.DenseLengthMm; denseStep = norm.DenseStepMm; mid = norm.MidStepMm;
            }

            var insets = BeamRebarPlanner.HookInsets(loop, asSection, s.TieDiameterMm);
            List<double> positions = TiePositions(tieHeight, s.FirstTieOffsetMm, dense, denseStep, mid);
            if (tieHeight < heightMm)
            {
                if (s.TiesInsideJoint)
                {
                    double jointStep = s.UseSeismicJointTies ? JointTieSpacing(s) : mid;
                    double top = heightMm - Math.Max(0.0, s.FirstTieOffsetMm);
                    for (double z = positions[positions.Count - 1] + jointStep; z < top - 1.0; z += jointStep) positions.Add(z);
                    if (top - positions[positions.Count - 1] > 1.0) positions.Add(top);
                }
            }
            else if (!s.TiesInsideJoint && allZones.Count > 0)
            {
                positions = positions.Where(z => !allZones.Any(zone => z > zone.StartMm - 1.0 && z < zone.EndMm + 1.0)).ToList();
            }
            if (effectiveJointZones.Count > 0 && s.TiesInsideJoint)
                positions = AddJointTiePositions(positions, effectiveJointZones);
            if (s.UseNorm)
            {
                string limitations = s.Standard == CalculationStandard.Global_Eurocode
                    ? $"Для Eurocode выбрано поколение {s.EurocodeGeneration}; коэффициенты поколения не реализованы."
                    : "";
                if (s.Standard == CalculationStandard.Global_Eurocode)
                    limitations += $" Выбранная система {s.FrameSystem} пока не влияет на оценочные значения.";
                plan.Warnings.Add($"{s.Standard}: автоматические зоны хомутов — предварительное детализирование, не проектная проверка соответствия норме. {limitations}".Trim());
            }
            if (s.Standard == CalculationStandard.Global_ACI)
                plan.Warnings.Add($"ACI {s.AciEdition}: хомуты, анкеровка выпусков (крюки/головки) и breakout групп не проверены по норме; длину нахлёста пользователь вводит вручную.");

            for (int n = 0; n < positions.Count; n++)
            {
                int corner = n % 4;
                plan.Ties.Add(new ColumnTie
                {
                    ZMm = positions[n],
                    IsJointTie = effectiveJointZones.Any(zone => positions[n] >= zone.StartMm - 1.0 && positions[n] <= zone.EndMm + 1.0),
                    Left = loop.Left, Right = loop.Right, Bottom = loop.Bottom, Top = loop.Top,
                    DiameterMm = s.TieDiameterMm, Corner = corner, Kind = s.HookKind,
                    StartInsetMm = insets[corner].Start, EndInsetMm = insets[corner].End
                });
            }

            if (s.StartFromFoundation && anchorDepthMm > 0.0) plan.Starters.AddRange(BuildStarters(bars, s, anchorDepthMm));
            plan.Warnings.AddRange(Check(widthMm, depthMm, s, bars));
            if (s.StartFromFoundation && anchorDepthMm > 0.0 && anchorDepthMm < 20.0 * s.BarDiameterMm)
                plan.Warnings.Add($"Вертикальная глубина выпусков {anchorDepthMm:0} мм меньше ориентировочного порога 20d = {20.0 * s.BarDiameterMm:0} мм. Это не нормативный расчёт и не учитывает нижний отгиб; проверьте анкеровку по выбранной норме.");
            plan.TieHeightMm = tieHeight;
            return plan;
        }

        /// <summary>
        /// Выпуски из фундамента: стоят на местах стержней колонны, внизу отгиб НАРУЖУ от оси колонны длиной legFactor·d
        /// (на нижнюю сетку фундамента; в модели длина ограничивается размером фундамента), сверху выпуск на длину нахлёста над низом колонны.
        /// </summary>
        public static List<ColumnStarter> BuildStarters(IReadOnlyList<ColumnBar> bars, ColumnSettings s, double anchorDepthMm)
        {
            var list = new List<ColumnStarter>();
            double maxX = bars.Max(b => Math.Abs(b.X)), maxY = bars.Max(b => Math.Abs(b.Y));
            foreach (ColumnBar bar in bars)
            {
                double d = bar.DiameterMm;
                double x = bar.X, y = bar.Y;   // выпуск стоит на месте стержня колонны; стержень колонны у низа отгибается внутрь и ложится с ним внахлёст

                // отгиб наружу, перпендикулярно грани, на которой стоит стержень; угловые — вдоль ширины
                bool onX = Math.Abs(Math.Abs(bar.X) - maxX) < 6.0, onY = Math.Abs(Math.Abs(bar.Y) - maxY) < 6.0;   // допуск на сдвиг угловых стержней в гиб хомута
                bool alongX = onX;   // стоит на боковой грани или в углу — наружу по X; иначе (грань сверху/снизу) — по Y
                if (!onX && onY) alongX = false;
                double legDirX = alongX ? Math.Sign(bar.X) : 0.0, legDirY = alongX ? 0.0 : Math.Sign(bar.Y);

                list.Add(new ColumnStarter
                {
                    X = x, Y = y, DiameterMm = d, ZBottomMm = -anchorDepthMm, ZTopMm = s.LapMm + bar.BottomLapOffsetMm,
                    LegDirX = legDirX, LegDirY = legDirY, LegMm = s.StarterLegFactor * d
                });
            }
            return list;
        }

        /// <summary>Замечания по размещению: просвет между стержнями и шаг по граням (ориентировочно по СП 63 п. 10.3: просвет не меньше max(d, 25), для вертикальных стержней желательно ≥ 50; шаг по грани ≤ 400).</summary>
        public static List<string> Check(double widthMm, double depthMm, ColumnSettings s, IReadOnlyList<ColumnBar> bars)
        {
            var list = new List<string>();
            double d = s.BarDiameterMm;
            double stepX = s.CountAlongWidth > 1 ? (widthMm - 2.0 * (s.CoverMm + s.TieDiameterMm + d / 2.0)) / (s.CountAlongWidth - 1) : 0.0;
            double stepY = s.CountAlongDepth > 1 ? (depthMm - 2.0 * (s.CoverMm + s.TieDiameterMm + d / 2.0)) / (s.CountAlongDepth - 1) : 0.0;
            double clear = Math.Min(stepX, stepY) - d;
            if (clear < Math.Max(d, 25.0)) list.Add($"Просвет между стержнями {clear:0} мм меньше допустимого max(d, 25) = {Math.Max(d, 25.0):0} мм — уменьшите число стержней или диаметр.");
            else if (clear < 50.0) list.Add($"Просвет между стержнями {clear:0} мм: для вертикальных стержней желательно не менее 50 мм (бетонирование).");
            double maxStep = Math.Max(stepX, stepY);
            if (maxStep > 400.0) list.Add($"Шаг стержней по грани {maxStep:0} мм больше 400 мм — добавьте стержни.");
            if (s.CountAlongWidth > 3 || s.CountAlongDepth > 3)
                list.Add("Больше 3 стержней по грани: промежуточные стержни нужно фиксировать внутренними хомутами или шпильками (не добавлены).");
            double area = bars.Count * Math.PI * d * d / 4.0;
            double mu = area / (widthMm * depthMm) * 100.0;
            if (mu < 0.2) list.Add($"Армирование {mu:0.00} % меньше 0,2 % (минимум по СП 63 табл. 10.1 — 0,1…0,25 % в зависимости от гибкости).");
            if (mu > 5.0) list.Add($"Армирование {mu:0.00} % больше 5 %.");
            return list;
        }
    }
}
