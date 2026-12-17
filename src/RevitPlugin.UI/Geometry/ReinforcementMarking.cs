using RevitPlugin.UI.Infrastructure;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitPlugin.UI.Geometry
{
    internal sealed class ReinforcementMarkPlan
    {
        public List<Element> Hosts { get; } = new List<Element>();
        public Dictionary<ElementId, string> Marks { get; } = new Dictionary<ElementId, string>();
        public int Assigned { get; set; }
        public int Skipped { get; set; }
        public bool Cancelled { get; set; }
    }

    internal static class ReinforcementMarking
    {
        private static readonly Regex MarkPattern = new Regex(@"^[BCS]-\d{3,}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static ReinforcementMarkPlan Prepare(Document doc, IReadOnlyList<Element> hosts)
        {
            var plan = new ReinforcementMarkPlan();
            var prefixes = new Dictionary<string, List<Element>>(StringComparer.Ordinal)
            {
                ["B"] = new List<Element>(),
                ["C"] = new List<Element>(),
                ["S"] = new List<Element>()
            };
            foreach (Element host in hosts)
                if (TryGetPrefix(host, out string prefix))
                    prefixes[prefix].Add(host);

            foreach (KeyValuePair<string, List<Element>> category in prefixes)
            {
                if (category.Value.Count == 0) continue;

                var existingByElement = category.Value.ToDictionary(host => host.Id, GetMark);
                var duplicates = FindDuplicateMarks(doc, category.Key);
                List<Element> invalid = category.Value.Where(host =>
                {
                    string mark = existingByElement[host.Id];
                    return mark.Length > 0 && (!MarkPattern.IsMatch(mark) || duplicates.Contains(mark));
                }).ToList();
                List<Element> unmarked = category.Value.Where(host => existingByElement[host.Id].Length == 0).ToList();
                bool reassignInvalid = false;
                bool assignUnmarked = false;

                if (invalid.Count > 0)
                {
                    TaskDialogResult choice = AskMarkChoice(
                        $"{invalid.Count} элементов имеют марку в другом формате или повторяющуюся марку.",
                        "Переназначить марки этим элементам на формат " + category.Key + "-001, " + category.Key + "-002, ...",
                        "Оставить их марки и использовать эти элементы как есть",
                        "Остановить выпуск документации");
                    if (choice == TaskDialogResult.CommandLink1) reassignInvalid = true;
                    else if (choice == TaskDialogResult.CommandLink3)
                    {
                        plan.Cancelled = true;
                        return plan;
                    }
                }

                if (unmarked.Count > 0)
                {
                    TaskDialogResult choice = AskMarkChoice(
                        $"Найдено элементов без марки: {unmarked.Count}.",
                        "Назначить пустым маркам значения " + category.Key + "-001, " + category.Key + "-002, ...",
                        "Не менять: исключить элементы без марки из ведомостей",
                        "Остановить выпуск документации");
                    if (choice == TaskDialogResult.CommandLink1) assignUnmarked = true;
                    else if (choice == TaskDialogResult.CommandLink3)
                    {
                        plan.Cancelled = true;
                        return plan;
                    }
                }

                var toAssign = new HashSet<ElementId>();
                if (reassignInvalid)
                    foreach (Element host in invalid) toAssign.Add(host.Id);
                if (assignUnmarked)
                    foreach (Element host in unmarked) toAssign.Add(host.Id);

                int next = NextMarkNumber(doc, category.Key);
                foreach (Element host in category.Value.OrderBy(element => element.Id.GetIdValue()))
                {
                    string mark = existingByElement[host.Id];
                    if (toAssign.Contains(host.Id))
                    {
                        mark = category.Key + "-" + next.ToString("D3", CultureInfo.InvariantCulture);
                        next++;
                        plan.Assigned++;
                    }
                    if (mark.Length == 0)
                    {
                        plan.Skipped++;
                        continue;
                    }
                    plan.Hosts.Add(host);
                    plan.Marks[host.Id] = mark;
                }
            }

            if (plan.Skipped > 0)
                TaskDialog.Show("Kushon BIM Suite — Марки элементов",
                    $"Без марки осталось {plan.Skipped} элементов. Они будут пропущены; в документацию попадут только элементы с маркой.");
            return plan;
        }

        public static void ApplyMark(Element host, string mark)
        {
            Parameter? parameter = host.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
            if (parameter == null || parameter.IsReadOnly)
                throw new InvalidOperationException($"Для элемента {host.Id} недоступен параметр «Марка».");
            if (!string.Equals(parameter.AsString()?.Trim(), mark, StringComparison.Ordinal))
                parameter.Set(mark);
        }

        private static TaskDialogResult AskMarkChoice(string instruction, string first, string second, string cancel)
        {
            var dialog = new TaskDialog("Kushon BIM Suite — Проверка марок")
            {
                MainInstruction = instruction,
                MainContent = "Для ведомостей используются уникальные марки по категориям: балки B-001, колонны C-001, плиты S-001.",
                CommonButtons = TaskDialogCommonButtons.None
            };
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, first);
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, second);
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, cancel);
            return dialog.Show();
        }

        private static string GetMark(Element element)
            => element.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString()?.Trim() ?? "";

        private static bool TryGetPrefix(Element host, out string prefix)
        {
            if (host is Floor)
            {
                prefix = "S";
                return true;
            }
            if (host is FamilyInstance instance && instance.StructuralType == Autodesk.Revit.DB.Structure.StructuralType.Beam)
            {
                prefix = "B";
                return true;
            }
            if (host is FamilyInstance column
                && (column.StructuralType == Autodesk.Revit.DB.Structure.StructuralType.Column
                    || column.Category?.Id.GetIdValue() == (long)BuiltInCategory.OST_StructuralColumns))
            {
                prefix = "C";
                return true;
            }
            prefix = "";
            return false;
        }

        private static HashSet<string> FindDuplicateMarks(Document doc, string prefix)
        {
            IEnumerable<Element> candidates = prefix == "S"
                ? new FilteredElementCollector(doc).OfClass(typeof(Floor)).WhereElementIsNotElementType()
                : new FilteredElementCollector(doc).OfCategory(prefix == "B"
                    ? BuiltInCategory.OST_StructuralFraming : BuiltInCategory.OST_StructuralColumns)
                    .WhereElementIsNotElementType();
            return candidates.Select(GetMark).Where(mark => mark.Length > 0)
                .GroupBy(mark => mark, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        private static int NextMarkNumber(Document doc, string prefix)
        {
            IEnumerable<Element> candidates = prefix == "S"
                ? new FilteredElementCollector(doc).OfClass(typeof(Floor)).WhereElementIsNotElementType()
                : new FilteredElementCollector(doc).OfCategory(prefix == "B"
                    ? BuiltInCategory.OST_StructuralFraming : BuiltInCategory.OST_StructuralColumns)
                    .WhereElementIsNotElementType();
            int maximum = 0;
            foreach (Element element in candidates)
            {
                string mark = GetMark(element);
                if (MarkPattern.IsMatch(mark) && mark.StartsWith(prefix + "-", StringComparison.Ordinal)
                    && int.TryParse(mark.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                    maximum = Math.Max(maximum, number);
            }
            return maximum + 1;
        }
    }
}

