using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RevitPlugin.BeamReinforcement.Core
{
    /// <summary>Спецификация арматуры в CSV для Excel: разделитель «;», десятичная запятая.</summary>
    public static class QuantityExport
    {
        public static string ToCsv(string title, IReadOnlyList<QuantityLine> lines, IReadOnlyList<string>? notes = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Text(title));
            sb.AppendLine("№;Наименование;Диаметр, мм;Количество, шт.;Длина 1 шт., мм;Длина всего, м;Масса, кг");

            double meters = 0.0, mass = 0.0;
            for (int i = 0; i < lines.Count; i++)
            {
                QuantityLine l = lines[i];
                if (l.CountOnly)
                {
                    sb.AppendLine(string.Join(";", (i + 1).ToString(CultureInfo.InvariantCulture), Text(l.Name), Num(l.DiameterMm, "0.#"), l.Count.ToString(CultureInfo.InvariantCulture), "", "", ""));
                    continue;
                }
                meters += l.TotalLengthM;
                mass += l.MassKg;
                sb.AppendLine(string.Join(";", (i + 1).ToString(CultureInfo.InvariantCulture), Text(l.Name), Num(l.DiameterMm, "0.#"), l.Count.ToString(CultureInfo.InvariantCulture),
                    Num(l.LengthEachMm, "0"), Num(l.TotalLengthM, "0.00"), Num(l.MassKg, "0.0")));
            }
            sb.AppendLine(string.Join(";", "", "Итого", "", "", "", Num(meters, "0.00"), Num(mass, "0.0")));

            if (notes != null && notes.Count > 0)
            {
                sb.AppendLine();
                foreach (string note in notes) sb.AppendLine(Text(note));
            }
            return sb.ToString();
        }

        private static string Num(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture).Replace('.', ',');

        private static string Text(string value)
        {
            if (value.IndexOfAny(new[] { ';', '"', '\n', '\r' }) < 0) return value;
            return "\"" + value.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\"";
        }
    }
}
