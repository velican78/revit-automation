using System.Collections.Generic;
using RevitPlugin.Contracts;

namespace RevitPlugin.RebarLapSplice.Core
{
    public class ConcreteClass
    {
        public string Name { get; set; } = "";
        /// <summary>Расчётное сопротивление осевому сжатию Rb, МПа (используется в формуле ШНК).</summary>
        public double RbMpa { get; set; }
        /// <summary>Расчётное сопротивление осевому растяжению Rbt, МПа (используется в формуле СП 63).</summary>
        public double RbtMpa { get; set; }
        public double FckMpa { get; set; }
    }

    public class RebarClass
    {
        public string Name { get; set; } = "";
        /// <summary>Расчётное сопротивление Rs или заданный предел текучести fy для ACI, МПа.</summary>
        public double RsMpa { get; set; }
        /// <summary>СП 63: η1 — вид поверхности (2.5 горячекатаная периодического профиля, 2.0 холоднодеформированная).</summary>
        public double Eta1 { get; set; } = 2.5;
        /// <summary>Гладкая арматура: в ШНК для неё свои коэффициенты и предел доли стыков 25 %.</summary>
        public bool IsPlain { get; set; }
    }

    /// <summary>
    /// Справочные данные.
    /// СП 63: Rbt по таблице бетона; Rs — A400 350, A500 435 МПа.
    /// ШНК 2.03.01-24: Rb — таблица расчётных сопротивлений тяжёлого бетона (1-я группа предельных состояний);
    /// Rs — таблица 21 (A240 225, A300 280, A400 365 для диаметров 10–40 мм). A500 в этом ШНК отсутствует.
    /// </summary>
    public static class NormData
    {
        // B: Rb (ШНК/СНиП), Rbt (СП 63)
        private static readonly (string Name, double Rb, double Rbt)[] Concretes =
        {
            ("B15", 8.5, 0.75), ("B20", 11.5, 0.90), ("B25", 14.5, 1.05), ("B30", 17.0, 1.15), ("B35", 19.5, 1.30),
            ("B40", 22.0, 1.40), ("B45", 25.0, 1.45), ("B50", 27.5, 1.55), ("B55", 30.0, 1.60), ("B60", 33.0, 1.65)
        };

        public static List<ConcreteClass> ConcreteClasses()
        {
            var list = new List<ConcreteClass>();
            foreach (var c in Concretes) list.Add(new ConcreteClass { Name = c.Name, RbMpa = c.Rb, RbtMpa = c.Rbt });
            return list;
        }

        public static List<ConcreteClass> ConcreteClasses(CalculationStandard standard)
        {
            if (standard == CalculationStandard.Global_International)
            {
                return new List<ConcreteClass>
                {
                    new ConcreteClass { Name = "C20/25", FckMpa = 20.0 },
                    new ConcreteClass { Name = "C25/30", FckMpa = 25.0 },
                    new ConcreteClass { Name = "C30/37", FckMpa = 30.0 },
                    new ConcreteClass { Name = "C35/45", FckMpa = 35.0 },
                    new ConcreteClass { Name = "C40/50", FckMpa = 40.0 },
                    new ConcreteClass { Name = "C45/55", FckMpa = 45.0 },
                    new ConcreteClass { Name = "C50/60", FckMpa = 50.0 }
                };
            }

            if (standard == CalculationStandard.Global_ACI)
            {
                return new List<ConcreteClass>
                {
                    new ConcreteClass { Name = "f'c 2500 psi", FckMpa = 17.2 },
                    new ConcreteClass { Name = "f'c 3000 psi", FckMpa = 20.7 },
                    new ConcreteClass { Name = "f'c 4000 psi", FckMpa = 27.6 },
                    new ConcreteClass { Name = "f'c 5000 psi", FckMpa = 34.5 },
                    new ConcreteClass { Name = "f'c 6000 psi", FckMpa = 41.4 },
                    new ConcreteClass { Name = "f'c 8000 psi", FckMpa = 55.2 },
                    new ConcreteClass { Name = "f'c 10000 psi", FckMpa = 68.9 }
                };
            }

            return ConcreteClasses();
        }

        public static List<RebarClass> RebarClasses(CalculationStandard standard)
        {
            switch (standard)
            {
                case CalculationStandard.Russian_SP63:
                    return new List<RebarClass>
                    {
                        new RebarClass { Name = "A400", RsMpa = 350, Eta1 = 2.5 },
                        new RebarClass { Name = "A500", RsMpa = 435, Eta1 = 2.5 },
                        new RebarClass { Name = "A500C холоднодеформ.", RsMpa = 435, Eta1 = 2.0 }
                    };
                case CalculationStandard.Global_ACI:
                    return new List<RebarClass>
                    {
                        new RebarClass { Name = "Grade 60", RsMpa = 413.68542 },
                        new RebarClass { Name = "Grade 80", RsMpa = 551.58056 }
                    };
                case CalculationStandard.Uzbek_SHNK:
                case CalculationStandard.Uzbek_KMK:
                    return new List<RebarClass>
                    {
                        new RebarClass { Name = "A400", RsMpa = 365 },
                        new RebarClass { Name = "A300", RsMpa = 280 },
                        new RebarClass { Name = "A240 (гладкая)", RsMpa = 225, IsPlain = true }
                    };
                default:
                    return new List<RebarClass>
                    {
                        new RebarClass { Name = "B500 (fyd 435)", RsMpa = 435 },
                        new RebarClass { Name = "B400 (fyd 348)", RsMpa = 348 }
                    };
            }
        }
    }
}
