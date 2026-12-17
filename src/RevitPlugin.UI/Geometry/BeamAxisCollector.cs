using System.Collections.Generic;
using Autodesk.Revit.DB;
using RevitPlugin.BeamReinforcement.Core;

namespace RevitPlugin.UI.Geometry
{
    public static class BeamAxisCollector
    {
        private const double DefaultWidthMm = 300.0;
        private const double DefaultHeightMm = 500.0;

        /// <summary>Оси балок в плане с размерами сечения и отметками. notes — что нужно знать пользователю о выборке.</summary>
        public static List<BeamAxis> Collect(IEnumerable<FamilyInstance> beams, out string notes)
        {
            var axes = new List<BeamAxis>();
            int skippedCurved = 0, defaultedSize = 0, fromName = 0, fromBox = 0;
            string diagnostics = "";

            foreach (FamilyInstance beam in beams)
            {
                BeamAxis? axis = BeamReader.ReadAxis(beam);
                if (axis == null) { skippedCurved++; continue; }

                if (axis.SizeSource == "имя типа") fromName++;
                else if (axis.SizeSource == "габариты") fromBox++;

                if (axis.WidthMm <= 0.0 || axis.HeightMm <= 0.0)
                {
                    if (diagnostics.Length == 0) diagnostics = BeamReader.DescribeSizeParameters(beam);
                    axis.WidthMm = DefaultWidthMm;
                    axis.HeightMm = DefaultHeightMm;
                    defaultedSize++;
                }
                axes.Add(axis);
            }

            notes = $"Балок взято: {axes.Count}. ";
            if (skippedCurved > 0) notes += $"Криволинейных пропущено: {skippedCurved}. ";
            if (fromName > 0) notes += $"Размеры {fromName} балок взяты из имени типа. ";
            if (fromBox > 0) notes += $"Размеры {fromBox} балок оценены по габаритам. ";
            if (defaultedSize > 0) notes += $"Размеры сечения не прочитаны у {defaultedSize} балок, принято {DefaultWidthMm:0}×{DefaultHeightMm:0} мм. ";
            if (diagnostics.Length > 0) notes += "Параметры балки (мм): " + diagnostics + ". ";
            notes += "Узлы ищутся по осям в плане отдельно для каждого этажа.";
            return axes;
        }
    }
}
