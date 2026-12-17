using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitPlugin.BeamReinforcement.Core
{
    /// <summary>Способы усиления узла. Можно сочетать.</summary>
    [Flags]
    public enum JointMethod
    {
        None = 0,
        /// <summary>Дополнительные хомуты в каждой балке у узла.</summary>
        ExtraStirrups = 1,
        /// <summary>Гнутые Г-образные стержни в углах узла.</summary>
        LBars = 2,
        /// <summary>Дополнительные прямые стержни вдоль каждой балки узла.</summary>
        StraightBars = 4
    }

    /// <summary>
    /// Параметры усиления узлов. Способ задаётся отдельно для каждого типа узла.
    /// Значения по умолчанию ориентировочные: их нужно подобрать по проекту и нормам (КМК/ШНК), в плагине они не проверены.
    /// </summary>
    public class JointOptions
    {
        public JointMethod CornerMethods { get; set; } = JointMethod.LBars;
        public JointMethod TeeMethods { get; set; } = JointMethod.LBars;
        public JointMethod CrossMethods { get; set; } = JointMethod.LBars;

        // дополнительные хомуты
        public int StirrupsPerArm { get; set; } = 3;
        public double StirrupDiameterMm { get; set; } = 8.0;
        public double StirrupCoverMm { get; set; } = 25.0;

        // Г-образные стержни: в Г-узле 1 угол, в Т-узле 2, в пересечении 4
        public int LBarCountPerCorner { get; set; } = 2;
        public double LBarDiameterMm { get; set; } = 12.0;
        public double LBarLegAMm { get; set; } = 600.0;
        public double LBarLegBMm { get; set; } = 600.0;

        // прямые стержни: по каждой балке узла
        public int StraightBarCountPerBeam { get; set; } = 2;
        public double StraightBarDiameterMm { get; set; } = 16.0;
        public double StraightBarLengthMm { get; set; } = 1000.0;
    }

    public static class JointCalculator
    {
        public static JointMethod MethodsFor(JointType type, JointOptions o)
        {
            switch (type)
            {
                case JointType.Corner: return o.CornerMethods;
                case JointType.Tee: return o.TeeMethods;
                case JointType.Cross: return o.CrossMethods;
                default: return JointMethod.None;   // узлы из 5+ лучей автоматически не армируются
            }
        }

        /// <summary>Количество «углов» узла, в каждый из которых ставится Г-образный стержень.</summary>
        public static int CornerCount(JointType type)
        {
            switch (type)
            {
                case JointType.Corner: return 1;
                case JointType.Tee: return 2;
                case JointType.Cross: return 4;
                default: return 0;
            }
        }

        /// <summary>Материал усиления одного узла.</summary>
        public static List<QuantityLine> Calculate(JointNode node, IReadOnlyDictionary<string, BeamAxis> beams, JointOptions o)
        {
            var lines = new List<QuantityLine>();
            JointMethod methods = MethodsFor(node.Type, o);

            if ((methods & JointMethod.ExtraStirrups) != 0 && o.StirrupsPerArm > 0)
            {
                foreach (JointArm arm in node.Arms)
                {
                    BeamAxis beam = beams[arm.BeamId];
                    double perimeter = StirrupLayoutCalculator.StirrupPerimeterMm(beam.WidthMm, beam.HeightMm, o.StirrupCoverMm, o.StirrupDiameterMm);
                    lines.Add(new QuantityLine { Name = "Доп. хомуты", DiameterMm = o.StirrupDiameterMm, Count = o.StirrupsPerArm, LengthEachMm = perimeter });
                }
            }

            if ((methods & JointMethod.LBars) != 0 && o.LBarCountPerCorner > 0)
            {
                // длина по осям полок (без припуска на изгиб)
                lines.Add(new QuantityLine
                {
                    Name = "Г-образные стержни",
                    DiameterMm = o.LBarDiameterMm,
                    Count = CornerCount(node.Type) * o.LBarCountPerCorner,
                    LengthEachMm = o.LBarLegAMm + o.LBarLegBMm
                });
            }

            if ((methods & JointMethod.StraightBars) != 0 && o.StraightBarCountPerBeam > 0)
            {
                int beamCount = node.Arms.Select(a => a.BeamId).Distinct().Count();
                lines.Add(new QuantityLine
                {
                    Name = "Доп. прямые стержни",
                    DiameterMm = o.StraightBarDiameterMm,
                    Count = beamCount * o.StraightBarCountPerBeam,
                    LengthEachMm = o.StraightBarLengthMm
                });
            }
            return lines;
        }

        /// <summary>Складывает одинаковые позиции (имя, диаметр, длина) из разных узлов.</summary>
        public static List<QuantityLine> Aggregate(IEnumerable<QuantityLine> lines)
        {
            return lines
                .GroupBy(l => (l.Name, Math.Round(l.DiameterMm, 1), Math.Round(l.LengthEachMm, 0)))
                .Select(g => new QuantityLine { Name = g.Key.Name, DiameterMm = g.Key.Item2, LengthEachMm = g.Key.Item3, Count = g.Sum(l => l.Count) })
                .OrderBy(l => l.Name).ThenByDescending(l => l.DiameterMm)
                .ToList();
        }
    }
}
