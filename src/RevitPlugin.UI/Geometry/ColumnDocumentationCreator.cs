using RevitPlugin.UI.Infrastructure;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace RevitPlugin.UI.Geometry
{
    public enum ColumnSheetLayout
    {
        PerColumn,
        Grouped
    }

    public static class ColumnDocumentationCreator
    {
        private const double MmPerFoot = 304.8;
        private const double FeetPerMm = 1.0 / MmPerFoot;
        private const string ViewPrefix = "TY DOC ";

        public sealed class Result
        {
            public int Sheets { get; set; }
            public int Sections { get; set; }
            public int Schedules { get; set; }
            public List<string> Messages { get; } = new List<string>();
        }

        public static Result Create(Document doc, IReadOnlyList<FamilyInstance> columns, ColumnSheetLayout layout)
        {
            var result = new Result();
            List<FamilyInstance> validColumns = columns
                .Where(c => c != null && c.IsValidObject)
                .Select(c => new { Selected = c, Active = doc.GetElement(c.Id) as FamilyInstance })
                .Where(x => x.Active != null
                    && string.Equals(x.Active.UniqueId, x.Selected.UniqueId, StringComparison.Ordinal))
                .Select(x => x.Active!)
                .GroupBy(c => c.Id)
                .Select(g => g.First())
                .ToList();
            if (validColumns.Count == 0)
            {
                result.Messages.Add("Документация не создана: выбранные колонны не найдены в текущем проекте или уже неактуальны.");
                return result;
            }

            List<List<FamilyInstance>> groups = layout == ColumnSheetLayout.PerColumn
                ? validColumns.Select(c => new List<FamilyInstance> { c }).ToList()
                : validColumns.Select((c, i) => new { Column = c, Index = i })
                    .GroupBy(x => x.Index / 2)
                    .Select(g => g.Select(x => x.Column).ToList())
                    .ToList();

            using (var transaction = new Transaction(doc, "TY: документация колонн"))
            {
                transaction.Start();
                try
                {
                    ViewFamilyType sectionType = new FilteredElementCollector(doc)
                        .OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                        .FirstOrDefault(t => t.ViewFamily == ViewFamily.Section)
                        ?? throw new InvalidOperationException("В проекте не найден тип вида «Разрез».");

                    View? sectionTemplate = FindTemplate(doc, "ADSK_КЖ_О_Р_Колонны_Армирование_Сечение");
                    List<FamilySymbol> titleBlocks = new FilteredElementCollector(doc)
                        .OfCategory(BuiltInCategory.OST_TitleBlocks)
                        .OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().ToList();
                    FamilySymbol? titleBlock = titleBlocks.FirstOrDefault(t =>
                            string.Equals(t.FamilyName + " : " + t.Name, "ADSK_ОсновнаяНадпись : Форма 3", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(t.Name, "ADSK_ОсновнаяНадпись : Форма 3", StringComparison.OrdinalIgnoreCase))
                        ?? titleBlocks.FirstOrDefault();

                    if (titleBlock == null)
                        result.Messages.Add("В проекте нет семейства основной надписи: листы будут созданы без штампа.");
                    else if (!titleBlock.IsActive)
                        titleBlock.Activate();

                    int nextMark = NextColumnMarkNumber(doc);
                    foreach (List<FamilyInstance> group in groups)
                    {
                        using (var sub = new SubTransaction(doc))
                        {
                            sub.Start();
                            try
                            {
                                string groupKey = GroupKey(group);
                                var marks = new Dictionary<ElementId, string>();
                                foreach (FamilyInstance column in group)
                                    marks[column.Id] = EnsureColumnMark(column, ref nextMark);

                                int taggedRebars = AddColumnMarkersToRebars(doc, group);
                                if (taggedRebars == 0)
                                    throw new InvalidOperationException("Не найдена арматура TY для фильтрации спецификации.");

                                List<ViewSection> sections = new List<ViewSection>();
                                foreach (FamilyInstance column in group)
                                {
                                    sections.Add(GetOrCreateSection(doc, sectionType, sectionTemplate, column, marks[column.Id], 0));
                                    sections.Add(GetOrCreateSection(doc, sectionType, sectionTemplate, column, marks[column.Id], 1));
                                }
                                ShowRebarInSections(doc, group, sections, result.Messages);

                                List<ViewSchedule> schedules = new List<ViewSchedule>();
                                foreach (FamilyInstance column in group)
                                    schedules.Add(GetOrCreateSchedule(doc,
                                        "TY DOC Арматура " + groupKey + " C" + column.Id.GetIdValue(),
                                        BuiltInCategory.OST_Rebar,
                                        "(колонна " + column.Id + ")",
                                        true));
                                foreach (string mark in group.Select(c => marks[c.Id]).Distinct(StringComparer.OrdinalIgnoreCase))
                                    schedules.Add(GetOrCreateSchedule(doc,
                                        "TY DOC Колонны " + groupKey + " " + SafeName(mark),
                                        BuiltInCategory.OST_StructuralColumns,
                                        mark,
                                        false));

                                ViewSheet sheet = GetOrCreateSheet(doc, titleBlock?.Id ?? ElementId.InvalidElementId,
                                    groupKey, group, marks, layout);
                                RemoveGeneratedPlacements(doc, sheet);
                                doc.Regenerate();
                                PlaceViews(doc, sheet, sections, schedules);

                                sub.Commit();
                                result.Sheets++;
                                result.Sections += sections.Count;
                                result.Schedules += schedules.Count;
                            }
                            catch (Exception ex)
                            {
                                sub.RollBack();
                                result.Messages.Add($"Не удалось создать комплект документации для колонны {string.Join(", ", group.Select(c => c.Id))}: {ex.Message}");
                            }
                        }
                    }
                    transaction.Commit();
                }
                catch (Exception ex)
                {
                    if (transaction.GetStatus() == TransactionStatus.Started)
                        transaction.RollBack();
                    result.Messages.Add("Не удалось создать документацию колонн: " + ex.Message);
                }
            }

            if (result.Sheets > 0)
                result.Messages.Add($"Документация колонн: листов {result.Sheets}, разрезов {result.Sections}, спецификаций {result.Schedules}.");
            return result;
        }

        private static View? FindTemplate(Document doc, string name)
            => new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                .FirstOrDefault(v => v.IsTemplate && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));

        private static string EnsureColumnMark(FamilyInstance column, ref int nextMark)
        {
            Parameter? mark = column.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
            string value = mark?.AsString()?.Trim() ?? "";
            if (value.Length > 0) return value;
            if (mark == null || mark.IsReadOnly)
                throw new InvalidOperationException($"Для колонны {column.Id} не удалось назначить марку.");

            string candidate;
            HashSet<string> existing = new FilteredElementCollector(column.Document)
                .OfCategory(BuiltInCategory.OST_StructuralColumns)
                .WhereElementIsNotElementType()
                .Select(e => e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString()?.Trim())
                .OfType<string>()
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            do { candidate = "Км-" + nextMark++.ToString("00"); }
            while (existing.Contains(candidate));
            mark.Set(candidate);
            return candidate;
        }

        private static int NextColumnMarkNumber(Document doc)
        {
            int max = 0;
            foreach (Element element in new FilteredElementCollector(doc)
                         .OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType())
            {
                string value = element.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "";
                if (value.StartsWith("Км-", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(value.Substring(3), out int number))
                    max = Math.Max(max, number);
            }
            return max + 1;
        }

        private static string GroupKey(IReadOnlyList<FamilyInstance> group)
        {
            string ids = string.Join("-", group.Select(c => c.Id.GetIdValue()).OrderBy(id => id));
#if NET8_0_OR_GREATER
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(ids));
            return Convert.ToHexString(hash).Substring(0, 10);
#else
            byte[] hashBytes = System.Security.Cryptography.SHA256.Create().ComputeHash(Encoding.UTF8.GetBytes(ids));
            return BitConverter.ToString(hashBytes).Replace("-", "").Substring(0, 10);
#endif
        }

        private static int AddColumnMarkersToRebars(Document doc, IReadOnlyList<FamilyInstance> columns)
        {
            int tagged = 0;
            foreach (Rebar rebar in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                string? comments = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString();
                if (comments == null || string.IsNullOrWhiteSpace(comments) || !comments.StartsWith("TY: колонна", StringComparison.Ordinal))
                    continue;

                FamilyInstance? owner = columns.FirstOrDefault(c => c.Id == rebar.GetHostId())
                    ?? columns.FirstOrDefault(c => comments.Contains("(колонна " + c.Id + ")", StringComparison.Ordinal));
                if (owner == null) continue;
                string marker = "(колонна " + owner.Id + ")";
                if (!comments.Contains(marker, StringComparison.Ordinal) && !AddMarker(rebar, marker))
                    throw new InvalidOperationException($"Не удалось указать колонну-владельца в комментарии арматуры {rebar.Id}.");
                tagged++;
            }
            return tagged;
        }

        private static bool AddMarker(Element element, string marker)
        {
            Parameter? comments = element.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
            if (comments == null) return false;
            string current = comments.AsString() ?? "";
            if (current.Contains(marker, StringComparison.Ordinal)) return true;
            if (comments.IsReadOnly) return false;
            comments.Set((current.Length == 0 ? "" : current + " ") + marker);
            return true;
        }

        private static void ShowRebarInSections(Document doc, IReadOnlyList<FamilyInstance> columns,
            IReadOnlyList<ViewSection> sections, List<string> messages)
        {
            int failed = 0;
            string? firstError = null;
            HashSet<ElementId> columnIds = columns.Select(c => c.Id).ToHashSet();
            string[] columnMarkers = columns.Select(c => "(колонна " + c.Id + ")").ToArray();
            foreach (Rebar rebar in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                string? comments = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString();
                if (comments == null || (!columnIds.Contains(rebar.GetHostId())
                    && !columnMarkers.Any(marker => comments.Contains(marker, StringComparison.Ordinal))))
                    continue;
                foreach (ViewSection section in sections)
                {
                    try { rebar.SetUnobscuredInView(section, true); }
                    catch (Exception ex) { failed++; firstError ??= ex.Message; }
                }
            }
            if (failed > 0)
                messages.Add($"Не удалось включить отображение части арматуры в разрезах ({failed} операций): {firstError}");
        }

        private static ViewSection GetOrCreateSection(Document doc, ViewFamilyType sectionType, View? template, FamilyInstance column, string mark, int directionIndex)
        {
            string suffix = directionIndex == 0 ? "А" : "Б";
            string name = ViewPrefix + "Колонна " + SafeName(mark) + " Разрез " + suffix;
            ViewSection? existing = new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>()
                .FirstOrDefault(v => !v.IsTemplate && string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;

            BoundingBoxXYZ bounds = column.get_BoundingBox(null)
                ?? throw new InvalidOperationException($"Для колонны {column.Id} не удалось получить габариты.");
            Transform instanceTransform = column.GetTransform();
            XYZ normal = directionIndex == 0 ? instanceTransform.BasisX : instanceTransform.BasisY;
            normal = new XYZ(normal.X, normal.Y, 0.0).Normalize();
            XYZ up = XYZ.BasisZ;
            XYZ right = normal.CrossProduct(up).Normalize();
            XYZ center = (bounds.Min + bounds.Max) * 0.5;

            double halfRight = 0.0, halfDepth = 0.0;
            foreach (double x in new[] { bounds.Min.X, bounds.Max.X })
                foreach (double y in new[] { bounds.Min.Y, bounds.Max.Y })
                    foreach (double z in new[] { bounds.Min.Z, bounds.Max.Z })
                    {
                        XYZ delta = new XYZ(x, y, z) - center;
                        halfRight = Math.Max(halfRight, Math.Abs(delta.DotProduct(right)));
                        halfDepth = Math.Max(halfDepth, Math.Abs(delta.DotProduct(normal)));
                    }

            var transform = Transform.Identity;
            transform.Origin = center;
            transform.BasisX = right;
            transform.BasisY = up;
            transform.BasisZ = normal;
            double padding = 200.0 * FeetPerMm;
            double minUp = bounds.Min.Z - center.Z - 1000.0 * FeetPerMm;
            double maxUp = bounds.Max.Z - center.Z + 500.0 * FeetPerMm;
            var sectionBox = new BoundingBoxXYZ
            {
                Transform = transform,
                Min = new XYZ(-halfRight - padding, minUp, -halfDepth - padding),
                Max = new XYZ(halfRight + padding, maxUp, halfDepth + padding),
                Enabled = true
            };
            for (int axis = 0; axis < 3; axis++)
            {
                sectionBox.set_MinEnabled(axis, true);
                sectionBox.set_MaxEnabled(axis, true);
            }
            ViewSection section = ViewSection.CreateSection(doc, sectionType.Id, sectionBox);
            section.Name = name;
            section.Scale = 50;
            section.DetailLevel = ViewDetailLevel.Fine;
            if (template != null) section.ViewTemplateId = template.Id;
            return section;
        }

        private static ViewSchedule GetOrCreateSchedule(Document doc, string name, BuiltInCategory category, string filterValue, bool rebarSchedule)
        {
            ViewSchedule? schedule = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                .FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
            if (schedule == null)
            {
                schedule = ViewSchedule.CreateSchedule(doc, RevitIdFactory.FromLong((long)category));
                schedule.Name = name;
            }

            ScheduleDefinition definition = schedule.Definition;
            ScheduleField filterField;

            if (rebarSchedule)
            {
                filterField = EnsureField(definition, BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS, "Служебная отметка", true);
                EnsureOptionalField(definition, BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM, "Тип арматуры");
                EnsureOptionalField(definition, BuiltInParameter.REBAR_SHAPE, "Форма");
                EnsureField(definition, BuiltInParameter.REBAR_BAR_DIAMETER, "Диаметр", false);
                EnsureField(definition, BuiltInParameter.REBAR_ELEM_LENGTH, "Длина стержня", false);
                EnsureField(definition, BuiltInParameter.REBAR_ELEM_QUANTITY_OF_BARS, "Количество", false);
                EnsureField(definition, BuiltInParameter.REBAR_ELEM_TOTAL_LENGTH, "Общая длина", false);
            }
            else
            {
                filterField = EnsureField(definition, BuiltInParameter.ALL_MODEL_MARK, "Марка", false);
                EnsureField(definition, BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM, "Тип колонны", false);
                EnsureOptionalField(definition, BuiltInParameter.FAMILY_LEVEL_PARAM, "Уровень");
                EnsureOptionalField(definition, BuiltInParameter.INSTANCE_LENGTH_PARAM, "Высота");
                EnsureField(definition, BuiltInParameter.HOST_VOLUME_COMPUTED, "Объём бетона", false);
            }

            definition.IsItemized = false;
            definition.ShowTitle = true;
            definition.ShowHeaders = true;
            for (int i = definition.GetFilterCount() - 1; i >= 0; i--)
                definition.RemoveFilter(i);
            definition.AddFilter(rebarSchedule
                ? new ScheduleFilter(filterField.FieldId, ScheduleFilterType.Contains, filterValue)
                : new ScheduleFilter(filterField.FieldId, ScheduleFilterType.Equal, filterValue));
            return schedule;
        }

        private static ScheduleField EnsureField(ScheduleDefinition definition, BuiltInParameter parameter, string heading, bool hidden)
        {
            ElementId parameterId = RevitIdFactory.FromLong((long)parameter);
            ScheduleField? field = Enumerable.Range(0, definition.GetFieldCount())
                .Select(definition.GetField)
                .FirstOrDefault(f => f.ParameterId.GetIdValue() == parameterId.GetIdValue());
            if (field == null)
            {
                SchedulableField? schedulable = definition.GetSchedulableFields()
                    .FirstOrDefault(f => f.ParameterId.GetIdValue() == parameterId.GetIdValue());
                if (schedulable == null)
                    throw new InvalidOperationException($"Параметр спецификации «{heading}» недоступен для этой категории.");
                field = definition.AddField(schedulable);
            }
            field.ColumnHeading = heading;
            field.IsHidden = hidden;
            return field;
        }

        private static void EnsureOptionalField(ScheduleDefinition definition, BuiltInParameter parameter, string heading)
        {
            ElementId parameterId = RevitIdFactory.FromLong((long)parameter);
            if (Enumerable.Range(0, definition.GetFieldCount()).Select(definition.GetField)
                .Any(f => f.ParameterId.GetIdValue() == parameterId.GetIdValue()))
                return;
            SchedulableField? schedulable = definition.GetSchedulableFields()
                .FirstOrDefault(f => f.ParameterId.GetIdValue() == parameterId.GetIdValue());
            if (schedulable == null) return;
            ScheduleField field = definition.AddField(schedulable);
            field.ColumnHeading = heading;
        }

        private static ViewSheet GetOrCreateSheet(Document doc, ElementId titleBlockId, string groupKey,
            IReadOnlyList<FamilyInstance> group, IReadOnlyDictionary<ElementId, string> marks, ColumnSheetLayout layout)
        {
            string sheetNumber = layout == ColumnSheetLayout.PerColumn
                ? "TY-C" + group[0].Id.GetIdValue()
                : "TY-G" + groupKey;
            string name = layout == ColumnSheetLayout.PerColumn
                ? "TY Колонна " + SafeName(marks[group[0].Id]) + " армирование"
                : "TY Колонны " + groupKey + " армирование";

            ViewSheet? existing = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .FirstOrDefault(s => string.Equals(s.SheetNumber, sheetNumber, StringComparison.OrdinalIgnoreCase));
            if (existing != null && existing.Name.StartsWith("TY Колонна", StringComparison.OrdinalIgnoreCase))
            {
                existing.Name = name;
                return existing;
            }

            if (existing != null)
            {
                int suffix = 2;
                string candidate;
                do { candidate = sheetNumber + "-" + suffix++; }
                while (new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                    .Any(s => string.Equals(s.SheetNumber, candidate, StringComparison.OrdinalIgnoreCase)));
                sheetNumber = candidate;
            }

            ViewSheet sheet = ViewSheet.Create(doc, titleBlockId);
            sheet.SheetNumber = sheetNumber;
            sheet.Name = name;
            return sheet;
        }

        private static void RemoveGeneratedPlacements(Document doc, ViewSheet sheet)
        {
            HashSet<ElementId> generatedViews = sheet.GetAllPlacedViews()
                .Select(id => doc.GetElement(id))
                .Where(v => v != null && v.Name.StartsWith(ViewPrefix, StringComparison.Ordinal))
                .Select(v => v!.Id)
                .ToHashSet();

            List<ElementId> placements = new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>()
                .Where(v => v.SheetId == sheet.Id && generatedViews.Contains(v.ViewId))
                .Select(v => v.Id)
                .ToList();

            placements.AddRange(new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>()
                .Where(i => i.OwnerViewId == sheet.Id
                    && doc.GetElement(i.ScheduleId) is ViewSchedule schedule
                    && schedule.Name.StartsWith(ViewPrefix, StringComparison.Ordinal))
                .Select(i => i.Id));
            if (placements.Count > 0) doc.Delete(placements);
        }

        private static void PlaceViews(Document doc, ViewSheet sheet, IReadOnlyList<ViewSection> sections,
            IReadOnlyList<ViewSchedule> schedules)
        {
            BoundingBoxUV outline = GetWorkingOutline(doc, sheet);
            double minX = outline.Min.U, minY = outline.Min.V;
            double width = outline.Max.U - minX, height = outline.Max.V - minY;

            for (int i = 0; i < sections.Count; i++)
            {
                double x = minX + width * (i + 0.5) / sections.Count;
                double y = minY + height * 0.72;
                Viewport.Create(doc, sheet.Id, sections[i].Id, new XYZ(x, y, 0.0));
            }

            for (int i = 0; i < schedules.Count; i++)
                ScheduleSheetInstance.Create(doc, sheet.Id, schedules[i].Id, XYZ.Zero);
            doc.Regenerate();
            for (int i = 0; i < schedules.Count; i++)
            {
                int columnsPerRow = Math.Min(2, schedules.Count);
                int row = i / columnsPerRow, column = i % columnsPerRow;
                int rowCount = (schedules.Count + columnsPerRow - 1) / columnsPerRow;
                double x = minX + width * (column + 0.5) / columnsPerRow;
                double y = minY + height * (0.42 - 0.22 * row);
                if (rowCount == 1) y = minY + height * 0.25;
                CenterScheduleInstance(sheet, schedules[i], new XYZ(x, y, 0.0));
            }
        }

        private static BoundingBoxUV GetWorkingOutline(Document doc, ViewSheet sheet)
        {
            bool HasArea(BoundingBoxUV outline)
                => outline.Max.U > outline.Min.U && outline.Max.V > outline.Min.V;

            BoundingBoxUV outline = sheet.Outline;
            if (HasArea(outline)) return outline;

            BoundingBoxUV? existingOutline = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .Where(candidate => candidate.Id != sheet.Id)
                .Select(candidate => candidate.Outline)
                .FirstOrDefault(HasArea);
            return existingOutline
                ?? throw new InvalidOperationException("Не удалось определить рабочую область нового листа или взять её с существующего листа.");
        }

        private static void CenterScheduleInstance(ViewSheet sheet, ViewSchedule schedule, XYZ target)
        {
            ScheduleSheetInstance instance = new FilteredElementCollector(schedule.Document)
                .OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>()
                .FirstOrDefault(i => i.OwnerViewId == sheet.Id && i.ScheduleId == schedule.Id)
                ?? throw new InvalidOperationException("Не удалось создать спецификацию на листе.");
            BoundingBoxXYZ bounds = instance.get_BoundingBox(sheet)
                ?? throw new InvalidOperationException("Не удалось определить габариты спецификации на листе.");
            XYZ currentCenter = (bounds.Min + bounds.Max) * 0.5;
            instance.Point = instance.Point + (target - currentCenter);
        }

        private static string SafeName(string value)
        {
            var invalid = new[] { '\\', '/', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~' };
            foreach (char c in invalid) value = value.Replace(c, '-');
            return value.Trim();
        }
    }
}










