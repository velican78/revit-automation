using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using RevitPlugin.BeamReinforcement.Core;

namespace RevitPlugin.UI.Geometry
{
    /// <summary>
    /// Читает длину и размеры сечения балки (мм). Порядок поиска размеров:
    /// 1) параметры экземпляра и типа, 2) числа в имени типа («400 x 700»), 3) габариты балки (только горизонтальные вдоль X или Y).
    /// Если размеры не найдены — 0, пользователь вводит вручную.
    /// </summary>
    public static class BeamReader
    {
        private const double FeetToMm = 304.8;
        private const double MinSectionMm = 50.0;
        private const double MaxSectionMm = 3000.0;

        private static readonly string[] WidthNames =
        {
            "b", "B", "bw", "b_", "Ширина", "Ширина балки", "Ширина сечения", "Ширина профиля", "Размер b", "Width", "Beam Width", "Section Width"
        };

        private static readonly string[] HeightNames =
        {
            "h", "H", "hw", "h_", "Высота", "Высота балки", "Высота сечения", "Высота профиля", "Размер h", "Height", "Beam Height", "Section Height"
        };

        // «400 x 700», «400х700» (кириллическая х), «400×700», «400*700»
        private static readonly Regex SizePattern = new Regex(@"(\d+(?:[.,]\d+)?)\s*[xXхХ×*]\s*(\d+(?:[.,]\d+)?)");

        public class BeamInfo
        {
            public double LengthMm { get; set; }
            public double WidthMm { get; set; }
            public double HeightMm { get; set; }
            public string Name { get; set; } = "";
            public string SizeSource { get; set; } = "";
            public string LevelName { get; set; } = "";
        }

        public static BeamInfo Read(FamilyInstance beam)
        {
            var info = new BeamInfo();

            var location = beam.Location as LocationCurve;
            if (location != null) info.LengthMm = location.Curve.Length * FeetToMm;
            info.Name = beam.Symbol != null ? beam.Symbol.Name : "Балка";
            info.LevelName = beam.Document.GetElement(beam.LevelId)?.Name ?? "";

            info.WidthMm = FindMm(beam, WidthNames);
            info.HeightMm = FindMm(beam, HeightNames);
            if (info.WidthMm > 0.0 && info.HeightMm > 0.0) { info.SizeSource = "параметры"; return info; }

            if (TryParseName(beam, out double nameWidth, out double nameHeight))
            {
                if (info.WidthMm <= 0.0) info.WidthMm = nameWidth;
                if (info.HeightMm <= 0.0) info.HeightMm = nameHeight;
                info.SizeSource = "имя типа";
                return info;
            }

            if (TryFromBoundingBox(beam, out double boxWidth, out double boxHeight))
            {
                if (info.WidthMm <= 0.0) info.WidthMm = boxWidth;
                if (info.HeightMm <= 0.0) info.HeightMm = boxHeight;
                info.SizeSource = "габариты";
            }
            return info;
        }

        /// <summary>Ось балки в плане (мм). null — если ось не прямая (дуга и т.п.).</summary>
        public static BeamAxis? ReadAxis(FamilyInstance beam)
        {
            var location = beam.Location as LocationCurve;
            if (location == null) return null;

            Curve curve = location.Curve;
            if (!(curve is Line)) return null;

            XYZ start = curve.GetEndPoint(0);
            XYZ end = curve.GetEndPoint(1);
            BeamInfo info = Read(beam);

            return new BeamAxis
            {
                Id = beam.Id.ToString(),
                Name = info.Name,
                X1 = start.X * FeetToMm,
                Y1 = start.Y * FeetToMm,
                X2 = end.X * FeetToMm,
                Y2 = end.Y * FeetToMm,
                WidthMm = info.WidthMm,
                HeightMm = info.HeightMm,
                SizeSource = info.SizeSource,
                ElevationMm = (start.Z + end.Z) / 2.0 * FeetToMm,
                LevelName = info.LevelName
            };
        }

        /// <summary>Числовые параметры балки, похожие на размеры (20–3000 мм): помогает понять, как называются b и h в семействе.</summary>
        public static string DescribeSizeParameters(FamilyInstance beam)
        {
            var found = new List<string>();
            void Collect(Element element, string prefix)
            {
                foreach (Parameter p in element.Parameters)
                {
                    if (found.Count >= 14) return;
                    if (p.StorageType != StorageType.Double || !p.HasValue) continue;
                    double mm = p.AsDouble() * FeetToMm;
                    if (mm >= 20.0 && mm <= MaxSectionMm)
                        found.Add($"{prefix}{p.Definition.Name} = {mm:0}");
                }
            }

            Collect(beam, "");
            if (beam.Symbol != null) Collect(beam.Symbol, "тип: ");
            return found.Count == 0 ? "размерных параметров не найдено" : string.Join("; ", found);
        }

        private static double FindMm(FamilyInstance beam, string[] names)
        {
            foreach (string name in names)
            {
                double value = ReadParameter(beam, name);
                if (value <= 0.0 && beam.Symbol != null) value = ReadParameter(beam.Symbol, name);
                if (value >= MinSectionMm && value <= MaxSectionMm) return value;
            }
            return 0.0;
        }

        private static double ReadParameter(Element element, string name)
        {
            Parameter? parameter = element.LookupParameter(name);
            if (parameter == null || !parameter.HasValue || parameter.StorageType != StorageType.Double) return 0.0;
            return parameter.AsDouble() * FeetToMm;
        }

        private static bool TryParseName(FamilyInstance beam, out double width, out double height)
        {
            width = height = 0.0;
            var names = new List<string>();
            if (beam.Symbol != null)
            {
                names.Add(beam.Symbol.Name);
                names.Add(beam.Symbol.FamilyName);
            }

            foreach (string name in names)
            {
                Match m = SizePattern.Match(name ?? "");
                if (!m.Success) continue;

                if (double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double first)
                    && double.TryParse(m.Groups[2].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double second)
                    && first >= MinSectionMm && first <= MaxSectionMm && second >= MinSectionMm && second <= MaxSectionMm)
                {
                    width = first;   // в «b × h» первое число — ширина
                    height = second;
                    return true;
                }
            }
            return false;
        }

        private static bool TryFromBoundingBox(FamilyInstance beam, out double width, out double height)
        {
            width = height = 0.0;

            var location = beam.Location as LocationCurve;
            BoundingBoxXYZ? box = beam.get_BoundingBox(null);
            if (location == null || box == null) return false;

            XYZ a = location.Curve.GetEndPoint(0);
            XYZ b = location.Curve.GetEndPoint(1);
            const double flatFeet = 0.01;   // ≈ 3 мм
            if (Math.Abs(b.Z - a.Z) > flatFeet) return false;

            double extentX = (box.Max.X - box.Min.X) * FeetToMm;
            double extentY = (box.Max.Y - box.Min.Y) * FeetToMm;
            double extentZ = (box.Max.Z - box.Min.Z) * FeetToMm;

            if (Math.Abs(b.Y - a.Y) <= flatFeet) width = extentY;        // вдоль X: ширина — по Y
            else if (Math.Abs(b.X - a.X) <= flatFeet) width = extentX;   // вдоль Y: ширина — по X
            else return false;

            height = extentZ;
            return width >= MinSectionMm && width <= MaxSectionMm && height >= MinSectionMm && height <= MaxSectionMm;
        }
    }
}
