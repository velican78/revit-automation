using System;
using System.Collections.Generic;
using RevitPlugin.Contracts;

namespace RevitPlugin.RebarLapSplice.Core
{
    public enum AciEpoxyCondition
    {
        Uncoated,
        CoatedAdequateCoverAndSpacing,
        CoatedLimitedCoverOrSpacing
    }

    public class AciSpliceParameters
    {
        public double CoverDimensionMm { get; set; }
        public double ConfinementIndexMm { get; set; }
        public double AsProvidedToRequiredRatio { get; set; } = 1.0;
        public bool IsTopBar { get; set; }
        public bool IsLightweightConcrete { get; set; }
        public AciEpoxyCondition EpoxyCondition { get; set; } = AciEpoxyCondition.Uncoated;
    }

    public class LapSpliceCalculator
    {
        /// <summary>Расчёт нахлёста для d14 (оставлено для совместимости). См. <see cref="Calculate"/>.</summary>
        public SpliceResult CalculateD14Splice(CalculationStandard standard, double concreteStrengthMpa, double rebarYieldStrengthMpa, double splicedPercentage = 50.0, bool isTension = true, bool isGoodBondZone = true, double bondSurfaceFactorEta1 = 2.5)
            => Calculate(standard, 14.0, concreteStrengthMpa, rebarYieldStrengthMpa, splicedPercentage, isTension, isGoodBondZone, bondSurfaceFactorEta1, false);

        /// <summary>
        /// Расчёт анкеровки и длины нахлёста растянутой/сжатой арматуры любого диаметра.
        /// </summary>
        /// <param name="concreteStrengthMpa">
        /// СП 63 — Rbt (растяжение). ШНК/КМК — Rb. Eurocode/ACI — fck.
        /// </param>
        /// <param name="rebarYieldStrengthMpa">Расчётное сопротивление Rs/fyd; для ACI — fy, МПа.</param>
        /// <param name="splicedPercentage">Доля стыкуемой арматуры в одном сечении/зоне нахлёста, % (0–100); для ACI проверяется зона нахлёста.</param>
        /// <param name="isTension">true — растянутая арматура в растянутом бетоне; false — арматура в сжатом бетоне.</param>
        /// <param name="isGoodBondZone">Используется только международным упрощённым правилом.</param>
        /// <param name="bondSurfaceFactorEta1">СП 63: η1 — вид поверхности арматуры.</param>
        /// <param name="isPlainBar">Гладкая арматура (для ШНК/КМК другие коэффициенты).</param>
        /// <param name="aciParameters">ACI: cb, Ktr, класс нахлёста и модифицирующие факторы; для растянутого стержня cb обязателен.</param>
        /// <remarks>Для прямой арматуры используются положения главы 25; расчёт не охватывает hooked/headed bars и breakout групп.</remarks>
        public SpliceResult Calculate(CalculationStandard standard, double barDiameterMm, double concreteStrengthMpa, double rebarYieldStrengthMpa,
            double splicedPercentage = 50.0, bool isTension = true, bool isGoodBondZone = true, double bondSurfaceFactorEta1 = 2.5,
            bool isPlainBar = false, AciCodeEdition aciEdition = AciCodeEdition.ACI318_19,
            AciSpliceParameters? aciParameters = null)
        {
            if (!IsFinite(barDiameterMm) || barDiameterMm <= 0.0) throw new ArgumentOutOfRangeException(nameof(barDiameterMm), "Диаметр должен быть конечным числом больше 0.");
            if (!IsFinite(concreteStrengthMpa) || concreteStrengthMpa <= 0.0) throw new ArgumentOutOfRangeException(nameof(concreteStrengthMpa), "Прочность бетона должна быть конечным числом больше 0.");
            if (!IsFinite(rebarYieldStrengthMpa) || rebarYieldStrengthMpa <= 0.0) throw new ArgumentOutOfRangeException(nameof(rebarYieldStrengthMpa), "Прочность арматуры должна быть конечным числом больше 0.");
            if (!IsFinite(splicedPercentage) || splicedPercentage < 0.0 || splicedPercentage > 100.0) throw new ArgumentOutOfRangeException(nameof(splicedPercentage), "Доля стыкуемой арматуры должна быть конечным числом от 0 до 100 %.");
            if (!IsFinite(bondSurfaceFactorEta1) || bondSurfaceFactorEta1 <= 0.0) throw new ArgumentOutOfRangeException(nameof(bondSurfaceFactorEta1), "η1 должен быть конечным числом больше 0.");

            double d = barDiameterMm;
            double basicAnchorage;
            double lap;
            bool verified = false;
            string note;
            var warnings = new List<string>();

            switch (standard)
            {
                case CalculationStandard.Russian_SP63:
                {
                    // СП 63.13330.2018, п. 10.3: l0,an = Rs·d / (4·Rbond), Rbond = η1·η2·Rbt.
                    // η2 = 1.0 при d ≤ 32 мм, 0.9 при 36 мм, 0.85 при 40 мм. Зоны сцепления в СП 63 нет.
                    double eta2 = d <= 32.0 ? 1.0 : (d <= 36.0 ? 0.9 : 0.85);
                    double rbond = bondSurfaceFactorEta1 * eta2 * concreteStrengthMpa;
                    basicAnchorage = (rebarYieldStrengthMpa * d) / (4.0 * rbond);
                    // п. 10.3.30: растянутая арматура — α = 1.2 при ≤ 50 % стыков в сечении, 2.0 при 100 %, между ними линейная интерполяция;
                    // сжатая арматура — α = 0.9 (доля стыков не влияет).
                    double alphaL = !isTension ? 0.9 : (splicedPercentage <= 50.0 ? 1.2 : 1.2 + 0.8 * (splicedPercentage - 50.0) / 50.0);
                    lap = Math.Max(basicAnchorage * alphaL, Math.Max(20.0 * d, 250.0));
                    note = "СП 63.13330.2018: формула реализована по открытым источникам, но текст нормы не был проверен. As,cal/As,ef = 1,0." + (isTension ? "" : " Сжатая арматура: α = 0,9.");
                    break;
                }

                case CalculationStandard.Uzbek_SHNK:
                case CalculationStandard.Uzbek_KMK:
                {
                    // ШНҚ 2.03.01-24, ф.(197): l_an = (ω·Rs/Rb + Δλ)·d, но не менее λ·d и l_an,min (табл. 36).
                    // Анкеровка — строка 1, длина нахлёстки (п. 451) — строка 2 той же таблицы.
                    ShnkCoefficients anchor = ShnkCoefficients.Get(false, isTension, isPlainBar);
                    ShnkCoefficients splice = ShnkCoefficients.Get(true, isTension, isPlainBar);
                    basicAnchorage = anchor.Length(rebarYieldStrengthMpa, concreteStrengthMpa, d);
                    lap = splice.Length(rebarYieldStrengthMpa, concreteStrengthMpa, d);

                    double limit = isPlainBar ? 25.0 : 50.0;
                    if (splicedPercentage > limit)
                        warnings.Add($"п. 452: в одном сечении (или на длине нахлёста) допускается стыковать не более {limit:0} % площади арматуры {(isPlainBar ? "гладкой" : "периодического профиля")}.");
                    if (d > 36.0)
                        warnings.Add("п. 450: стыки внахлёстку без сварки допускаются при диаметре рабочей арматуры не более 36 мм.");

                    if (standard == CalculationStandard.Uzbek_SHNK)
                    {
                        verified = true;
                        note = "ШНК 2.03.01-24: ф.(197), табл. 36, п. 450–452 (по тексту нормы). As,cal/As,ef = 1,0.";
                    }
                    else
                    {
                        note = "КМК 2.03.01-96: текст нормы не предоставлен, расчёт по формулам ШНК 2.03.01-24 по аналогии — не проверено.";
                    }
                    break;
                }

                case CalculationStandard.Global_International:
                    // Упрощённое ориентировочное правило международного раздела:
                    // базовое 40⌀ для растяжения и 30⌀ для сжатия,
                    // при плохих условиях сцепления — 50⌀ и 40⌀ соответственно.
                    basicAnchorage = isTension
                        ? (isGoodBondZone ? 40.0 * d : 50.0 * d)
                        : (isGoodBondZone ? 30.0 * d : 40.0 * d);
                    lap = basicAnchorage;
                    note = "Международный: упрощённое правило 40/50⌀ при растяжении и 30/40⌀ при сжатии для хороших/плохих условий сцепления, не расчёт по Eurocode/ACI. Ориентировочно.";
                    break;

                case CalculationStandard.Global_Eurocode:
                    // This conservative placeholder is intentionally not presented as an EN 1992 calculation:
                    // a code-compliant lap requires bond, cover, spacing, confinement and National Annex inputs.
                    basicAnchorage = 50.0 * d;
                    lap = basicAnchorage;
                    note = "Eurocode 2: предварительная оценка 50⌀, НЕ нормативный расчёт. Для расчёта по EN 1992 нужны условия сцепления, защитный слой, расстояния между стержнями, поперечное армирование и параметры Национального приложения.";
                    break;

                case CalculationStandard.Global_ACI:
                {
                    if (!Enum.IsDefined(typeof(AciCodeEdition), aciEdition))
                        throw new ArgumentOutOfRangeException(nameof(aciEdition), "Неизвестная редакция ACI.");
                    AciSpliceParameters p = aciParameters ?? new AciSpliceParameters();
                    if (d >= 43.0)
                        throw new ArgumentOutOfRangeException(nameof(barDiameterMm), "Для ACI No.14/No.18 растянутый нахлёст запрещён; для сжатия поддержка стыка с меньшим стержнем отсутствует.");
                    double fcMpa = Math.Min(concreteStrengthMpa, 68.95);
                    double lambda = p.IsLightweightConcrete ? 0.75 : 1.0;
                    if (isTension)
                    {
                        ValidateAciParameters(p);
                        double psiT = p.IsTopBar ? 1.3 : 1.0;
                        double psiE = p.EpoxyCondition == AciEpoxyCondition.CoatedLimitedCoverOrSpacing ? 1.5
                            : p.EpoxyCondition == AciEpoxyCondition.CoatedAdequateCoverAndSpacing ? 1.2 : 1.0;
                        double psiS = d <= 19.05 ? 0.8 : 1.0;
                        double psiG = AciGradeFactor(rebarYieldStrengthMpa);
                        double cbKtrRatio = Math.Min(2.5, (p.CoverDimensionMm + p.ConfinementIndexMm) / d);
                        double topAndCoating = Math.Min(1.7, psiT * psiE);
                        basicAnchorage = Math.Max(300.0, (rebarYieldStrengthMpa * topAndCoating * psiS * psiG)
                            / (1.1 * lambda * Math.Sqrt(fcMpa)) * d / cbKtrRatio);
                        double lapFactor = p.AsProvidedToRequiredRatio >= 2.0 && splicedPercentage <= 50.0 ? 1.0 : 1.3;
                        lap = Math.Max(300.0, basicAnchorage * lapFactor);
                        if (lapFactor > 1.0)
                            warnings.Add("Требования для нахлёста класса A не подтверждены (As,provided/As,required ≥ 2 и не более 50 % стыков); применён класс B.");
                        else
                            warnings.Add("Применён нахлёст класса A по введённым As и доле стыков; подтвердите оба условия по расчётной документации.");
                    }
                    else
                    {
                        double rootFc = Math.Sqrt(fcMpa);
                        basicAnchorage = Math.Max(Math.Max(0.24 * rebarYieldStrengthMpa / (lambda * rootFc) * d,
                            0.043 * rebarYieldStrengthMpa * d), 200.0);
                        double fyPsi = rebarYieldStrengthMpa / 0.006894757;
                        double dbInches = d / 25.4;
                        if (fyPsi > 80_000.0)
                            throw new ArgumentOutOfRangeException(nameof(rebarYieldStrengthMpa), "Для формулы сжатого нахлёста ACI поддержан предел fy до 80 ksi.");
                        double lapInches = fyPsi <= 60_000.0
                            ? 0.0005 * fyPsi * dbInches
                            : (0.0009 * fyPsi - 24.0) * dbInches;
                        if (concreteStrengthMpa / 0.006894757 < 3_000.0)
                            lapInches *= 4.0 / 3.0;
                        lap = Math.Max(12.0, lapInches) * 25.4;
                    }

                    string edition = aciEdition == AciCodeEdition.ACI318_25 ? "ACI CODE-318-25" : "ACI CODE-318-19";
                    note = $"{edition}: рассчитан прямой стержневой нахлёст/анкеровка; факторы сцепления введены явно. В этой реализации прямая формула одинакова для редакций 318-19/318-25. Формулы 318-25 для крюков/головок и breakout групп не рассчитываются; требуется сверка с полным текстом нормы и инженером.";
                    break;
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(standard), standard, "Неизвестный стандарт расчёта.");
            }

            return new SpliceResult
            {
                StandardUsed = standard,
                AciEditionUsed = aciEdition,
                BarDiameterMm = d,
                BasicAnchorageLengthMm = Math.Round(basicAnchorage, 1),
                LapSpliceLengthMm = Math.Ceiling(lap / 10.0) * 10.0,
                OffsetDistanceMm = d,
                IsVerified = verified,
                Note = note,
                Warnings = warnings
            };
        }

        private static void ValidateAciParameters(AciSpliceParameters parameters)
        {
            if (!IsFinite(parameters.CoverDimensionMm) || parameters.CoverDimensionMm <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(parameters.CoverDimensionMm), "Для ACI укажите положительное значение cb.");
            if (!IsFinite(parameters.ConfinementIndexMm) || parameters.ConfinementIndexMm < 0.0)
                throw new ArgumentOutOfRangeException(nameof(parameters.ConfinementIndexMm), "Ktr не может быть отрицательным.");
            if (!IsFinite(parameters.AsProvidedToRequiredRatio) || parameters.AsProvidedToRequiredRatio <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(parameters.AsProvidedToRequiredRatio), "Отношение As,provided/As,required должно быть больше нуля.");
            if (!Enum.IsDefined(typeof(AciEpoxyCondition), parameters.EpoxyCondition))
                throw new ArgumentOutOfRangeException(nameof(parameters.EpoxyCondition), "Неизвестный вариант покрытия арматуры.");
        }

        private static double AciGradeFactor(double fyMpa)
        {
            const double grade60Mpa = 60_000.0 * 0.006894757;
            const double grade80Mpa = 80_000.0 * 0.006894757;
            const double grade100Mpa = 100_000.0 * 0.006894757;
            if (fyMpa <= grade60Mpa) return 1.0;
            if (fyMpa <= grade80Mpa) return 1.0 + 0.15 * (fyMpa - grade60Mpa) / (grade80Mpa - grade60Mpa);
            if (fyMpa <= grade100Mpa) return 1.15 + 0.15 * (fyMpa - grade80Mpa) / (grade100Mpa - grade80Mpa);
            throw new ArgumentOutOfRangeException(nameof(fyMpa), "Для факторов анкеровки ACI поддержан предел fy до 100 ksi.");
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }

    /// <summary>Коэффициенты таблицы 36 ШНҚ 2.03.01-24 для формулы (197).</summary>
    internal struct ShnkCoefficients
    {
        public double Omega;
        public double DeltaLambda;
        public double Lambda;
        public double MinLengthMm;

        /// <summary>l_an = (ω·Rs/Rb + Δλ)·d, не менее λ·d и l_an,min.</summary>
        public double Length(double rs, double rb, double d)
        {
            double l = (Omega * rs / rb + DeltaLambda) * d;
            return Math.Max(l, Math.Max(Lambda * d, MinLengthMm));
        }

        /// <param name="lap">false — заделка (строка 1), true — нахлёстка (строка 2)</param>
        /// <param name="tensileConcrete">true — «в растянутом бетоне», false — «в сжатом бетоне»</param>
        public static ShnkCoefficients Get(bool lap, bool tensileConcrete, bool plain)
        {
            // строка, зона бетона, [периодическая, гладкая]
            if (!lap && tensileConcrete) return plain ? new ShnkCoefficients { Omega = 1.20, DeltaLambda = 11, Lambda = 20, MinLengthMm = 250 } : new ShnkCoefficients { Omega = 0.70, DeltaLambda = 11, Lambda = 20, MinLengthMm = 250 };
            if (!lap) return plain ? new ShnkCoefficients { Omega = 0.80, DeltaLambda = 8, Lambda = 15, MinLengthMm = 200 } : new ShnkCoefficients { Omega = 0.50, DeltaLambda = 8, Lambda = 12, MinLengthMm = 200 };
            if (tensileConcrete) return plain ? new ShnkCoefficients { Omega = 1.55, DeltaLambda = 11, Lambda = 20, MinLengthMm = 250 } : new ShnkCoefficients { Omega = 0.90, DeltaLambda = 11, Lambda = 20, MinLengthMm = 250 };
            return plain ? new ShnkCoefficients { Omega = 1.00, DeltaLambda = 8, Lambda = 15, MinLengthMm = 200 } : new ShnkCoefficients { Omega = 0.65, DeltaLambda = 8, Lambda = 15, MinLengthMm = 200 };
        }
    }

    public class SpliceResult
    {
        public CalculationStandard StandardUsed { get; set; }
        public AciCodeEdition AciEditionUsed { get; set; }
        public double BarDiameterMm { get; set; }
        public double BasicAnchorageLengthMm { get; set; }
        public double LapSpliceLengthMm { get; set; }
        public double OffsetDistanceMm { get; set; }
        /// <summary>true — формулы сверены с нормой; false — ориентировочный расчёт.</summary>
        public bool IsVerified { get; set; }
        public string Note { get; set; } = "";
        public List<string> Warnings { get; set; } = new List<string>();
    }
}
