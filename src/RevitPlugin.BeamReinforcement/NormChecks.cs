using System;
using System.Collections.Generic;

namespace RevitPlugin.BeamReinforcement.Core
{
    /// <summary>Проверки по тексту ШНҚ 2.03.01-24 (бетонный защитный слой, п. 376 и 378).</summary>
    public static class ShnkChecks
    {
        /// <summary>
        /// Защитный слой продольных стержней (до поверхности стержня) не меньше диаметра стержня и 15 мм (h &lt; 250) / 20 мм (h ≥ 250);
        /// хомутов (до поверхности хомута) не меньше диаметра хомута и 10 мм (h &lt; 250) / 15 мм (h ≥ 250).
        /// </summary>
        public static List<string> CheckBeamCover(BeamSection s, IReadOnlyList<SectionBar> bars)
        {
            var warnings = new List<string>();
            bool tall = s.HeightMm >= 250.0;
            double minBar = tall ? 20.0 : 15.0;
            double minStirrup = tall ? 15.0 : 10.0;

            double requiredStirrup = Math.Max(s.StirrupDiameterMm, minStirrup);
            double actualStirrup = Math.Min(s.StirrupOuterInsetSide, Math.Min(s.StirrupOuterInsetTop, s.StirrupOuterInsetBottom));
            if (s.StirrupDiameterMm > 0.0 && actualStirrup < requiredStirrup - 0.01)
                warnings.Add($"ШНК п. 378: защитный слой хомута {actualStirrup:0} мм, нужно не меньше {requiredStirrup:0} мм.");

            int count = 0;
            double worstActual = double.MaxValue, worstRequired = 0.0;
            foreach (SectionBar b in bars)
            {
                double r = b.DiameterMm / 2.0;
                double actual = Math.Min(Math.Min(b.X - r, s.WidthMm - b.X - r), Math.Min(b.Y - r, s.HeightMm - b.Y - r));
                double required = Math.Max(b.DiameterMm, minBar);
                if (actual < required - 0.01)
                {
                    count++;
                    if (actual < worstActual) { worstActual = actual; worstRequired = required; }
                }
            }
            if (count > 0)
                warnings.Add($"ШНК п. 376: у {count} стержней защитный слой меньше требуемого (наименьший {worstActual:0} мм при требуемых {worstRequired:0} мм).");
            return warnings;
        }
    }
}
