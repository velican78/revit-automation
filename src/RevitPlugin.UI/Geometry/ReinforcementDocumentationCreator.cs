using RevitPlugin.UI.Infrastructure;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace RevitPlugin.UI.Geometry
{
    public static class ReinforcementDocumentationCreator
    {
        private const double MmPerFoot = 304.8;

        public sealed class Options
        {
            public bool CreateViews { get; set; } = true;
            public bool CreateSchedules { get; set; } = true;
            public bool CreateSheets { get; set; } = true;
            public string? CsvPath { get; set; }
        }

        public sealed class Result
        {
            public int Hosts { get; set; }
            public int Views { get; set; }
            public int Schedules { get; set; }
            public int Sheets { get; set; }
            public int Rebars { get; set; }
            public int AssignedMarks { get; set; }
            public int SkippedHosts { get; set; }
            public List<string> Messages { get; } = new List<string>();
        }

        public static Result Create(Document doc, IReadOnlyList<Element> hosts, Options options)
        {
            var result = new Result();
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            if (hosts == null || hosts.Count == 0) throw new ArgumentException("Не выбраны армированные элементы.");
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (!options.CreateViews && !options.CreateSchedules && !options.CreateSheets && string.IsNullOrWhiteSpace(options.CsvPath))
                throw new ArgumentException("Выберите хотя бы один выходной документ.");
            if (options.CreateSheets && !options.CreateViews && !options.CreateSchedules)
                throw new ArgumentException("Для листов необходимо выбрать планы/разрезы или спецификации.");

            List<Element> validHosts = hosts
                .Where(host => host != null && host.IsValidObject)
                .Select(host => doc.GetElement(host.Id))
                .Where(host => host != null)
                .Cast<Element>()
                .GroupBy(host => host.Id)
                .Select(group => group.First())
                .ToList();
            if (validHosts.Count == 0)
                throw new InvalidOperationException("Выбранные элементы больше не найдены в активном документе.");

            ReinforcementMarkPlan markPlan = ReinforcementMarking.Prepare(doc, validHosts);
            if (markPlan.Cancelled)
            {
                result.Messages.Add("Создание документации отменено при проверке марок.");
                return result;
            }
            result.AssignedMarks = markPlan.Assigned;
            result.SkippedHosts = markPlan.Skipped;
            validHosts = markPlan.Hosts;
            if (validHosts.Count == 0)
                throw new InvalidOperationException("Документация не создана: среди выбранных элементов нет элементов с марками.");

            var csvRows = new List<string>();
            using (var transaction = new Transaction(doc, "Kushon BIM Suite: документация армирования"))
            {
                transaction.Start();
                try
                {
                    FamilySymbol? titleBlock = new FilteredElementCollector(doc)
                        .OfCategory(BuiltInCategory.OST_TitleBlocks)
                        .OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                        .FirstOrDefault(symbol => symbol.IsActive)
                        ?? new FilteredElementCollector(doc)
                            .OfCategory(BuiltInCategory.OST_TitleBlocks)
                            .OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().FirstOrDefault();
                    if (options.CreateSheets && titleBlock == null)
                        result.Messages.Add("В проекте нет основной надписи: листы создать невозможно.");
                    if (options.CreateSheets && titleBlock != null && !titleBlock.IsActive)
                    {
                        titleBlock.Activate();
                        doc.Regenerate();
                    }

                    foreach (Element host in validHosts)
                    {
                        using (var sub = new SubTransaction(doc))
                        {
                            sub.Start();
                            try
                            {
                                string hostMark = markPlan.Marks[host.Id];
                                ReinforcementMarking.ApplyMark(host, hostMark);
                                bool createdView = false;
                                bool createdSchedule = false;
                                bool createdSheet = false;
                                var hostCsvRows = new List<string>();
                                List<Rebar> rebars = new FilteredElementCollector(doc)
                                    .OfClass(typeof(Rebar)).Cast<Rebar>()
                                    .Where(rebar => rebar.GetHostId() == host.Id)
                                    .ToList();
                                if (rebars.Count == 0)
                                    throw new InvalidOperationException("У элемента нет арматурных стержней-хостов.");

                                string marker = "KBS-DOC-HOST-" + host.Id.GetIdValue().ToString(CultureInfo.InvariantCulture);
                                if (options.CreateSchedules)
                                    EnsureRebarMarkers(rebars, hostMark, marker);

                                string safeName = SafeName(host.Name);
                                string key = host.Id.GetIdValue().ToString(CultureInfo.InvariantCulture);
                                View3D? view = options.CreateViews
                                    ? CreateOrGetView(doc, host, safeName, key)
                                    : null;
                                ViewSchedule? schedule = options.CreateSchedules
                                    ? CreateOrGetSchedule(doc, marker, safeName, key)
                                    : null;

                                createdView = view != null;
                                createdSchedule = schedule != null;
                                if (options.CreateSheets && titleBlock != null)
                                {
                                    ViewSheet sheet = CreateOrGetSheet(doc, titleBlock.Id, host, safeName, key);
                                    if (view != null && !sheet.GetAllPlacedViews().Contains(view.Id))
                                        Viewport.Create(doc, sheet.Id, view.Id, new XYZ(
                                            (sheet.Outline.Min.U + sheet.Outline.Max.U) * 0.5,
                                            sheet.Outline.Min.V + (sheet.Outline.Max.V - sheet.Outline.Min.V) * 0.72, 0.0));
                                    if (schedule != null)
                                    {
                                        bool alreadyPlaced = new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance))
                                            .Cast<ScheduleSheetInstance>()
                                            .Any(instance => instance.OwnerViewId == sheet.Id && instance.ScheduleId == schedule.Id);
                                        if (!alreadyPlaced)
                                            ScheduleSheetInstance.Create(doc, sheet.Id, schedule.Id, new XYZ(
                                                sheet.Outline.Min.U + (sheet.Outline.Max.U - sheet.Outline.Min.U) * 0.5,
                                                sheet.Outline.Min.V + (sheet.Outline.Max.V - sheet.Outline.Min.V) * 0.45, 0.0));
                                    }
                                    createdSheet = true;
                                }

                                foreach (Rebar rebar in rebars)
                                    hostCsvRows.Add(CsvRow(host, hostMark, rebar));
                                if (schedule != null)
                                {
                                    doc.Regenerate();
                                    int bodyRows = schedule.GetTableData().GetSectionData(SectionType.Body).NumberOfRows;
                                    if (bodyRows == 0)
                                        throw new InvalidOperationException("Созданная спецификация не содержит строк. Марки арматуры или фильтр не применились.");
                                }
                                sub.Commit();
                                if (createdView) result.Views++;
                                if (createdSchedule) result.Schedules++;
                                if (createdSheet) result.Sheets++;
                                csvRows.AddRange(hostCsvRows);
                                result.Rebars += rebars.Count;
                                result.Hosts++;
                            }
                            catch (Exception ex)
                            {
                                sub.RollBack();
                                result.Messages.Add($"Элемент {host.Id}: {ex.Message}");
                            }
                        }
                    }

                    transaction.Commit();
                }
                catch
                {
                    if (transaction.GetStatus() == TransactionStatus.Started)
                        transaction.RollBack();
                    throw;
                }
            }

            if (!string.IsNullOrWhiteSpace(options.CsvPath))
            {
                try
                {
                    string? directory = Path.GetDirectoryName(options.CsvPath);
                    if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                    File.WriteAllText(options.CsvPath,
                        "Марка элемента;Revit ElementId элемента;Revit UniqueId элемента;Элемент;Позиция арматуры;Revit ElementId арматуры;Revit UniqueId арматуры;Комментарии;Тип арматуры;Форма;Диаметр мм;Длина мм;Количество;Общая длина мм;Масса кг\r\n"
                        + string.Join("\r\n", csvRows), new UTF8Encoding(true));
                    result.Messages.Add("CSV сохранён: " + options.CsvPath);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
                {
                    result.Messages.Add("Документация в Revit создана, но CSV не сохранён: " + ex.Message);
                }
            }
            result.Messages.Insert(0, $"Документация: элементов {result.Hosts}, стержней {result.Rebars}, назначено марок {result.AssignedMarks}, пропущено без марки {result.SkippedHosts}, видов {result.Views}, спецификаций {result.Schedules}, листов {result.Sheets}.");
            return result;
        }

        private static View3D CreateOrGetView(Document doc, Element host, string safeName, string key)
        {
            string name = "KBS Арматура " + safeName + " " + key;
            View3D? existing = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
                .FirstOrDefault(view => !view.IsTemplate && string.Equals(view.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;

            BoundingBoxXYZ bounds = host.get_BoundingBox(null)
                ?? throw new InvalidOperationException("У элемента нет доступного габаритного объёма для вида.");
            ViewFamilyType type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                .FirstOrDefault(viewType => viewType.ViewFamily == ViewFamily.ThreeDimensional)
                ?? throw new InvalidOperationException("В проекте не найден тип трёхмерного вида.");
            View3D view = View3D.CreateIsometric(doc, type.Id);
            view.Name = name;
            view.DetailLevel = ViewDetailLevel.Fine;
            view.IsSectionBoxActive = true;
            double padding = 250.0 / MmPerFoot;
            view.SetSectionBox(new BoundingBoxXYZ
            {
                Transform = bounds.Transform,
                Min = bounds.Min - new XYZ(padding, padding, padding),
                Max = bounds.Max + new XYZ(padding, padding, padding)
            });
            foreach (Rebar rebar in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()
                         .Where(rebar => rebar.GetHostId() == host.Id))
            {
                try { rebar.SetUnobscuredInView(view, true); }
                catch (Autodesk.Revit.Exceptions.ArgumentException) { }
            }
            return view;
        }

        private static ViewSchedule CreateOrGetSchedule(Document doc, string marker, string safeName, string key)
        {
            string name = "KBS Спецификация " + safeName + " " + key;
            ViewSchedule? schedule = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                .FirstOrDefault(view => string.Equals(view.Name, name, StringComparison.OrdinalIgnoreCase));
            if (schedule == null)
            {
                schedule = ViewSchedule.CreateSchedule(doc, new ElementId(BuiltInCategory.OST_Rebar));
                schedule.Name = name;
            }

            ScheduleDefinition definition = schedule.Definition;
            ScheduleField comments = EnsureField(definition, BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS, "Элемент / слой", false);
            EnsureField(definition, BuiltInParameter.ALL_MODEL_MARK, "Поз. арматуры", false);
            EnsureField(definition, BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM, "Тип арматуры", false);
            EnsureOptionalField(definition, BuiltInParameter.REBAR_SHAPE, "Форма стержня");
            EnsureField(definition, BuiltInParameter.REBAR_BAR_DIAMETER, "Диаметр, мм", false);
            EnsureField(definition, BuiltInParameter.REBAR_ELEM_LENGTH, "Длина стержня", false);
            EnsureField(definition, BuiltInParameter.REBAR_ELEM_QUANTITY_OF_BARS, "Количество", false);
            EnsureField(definition, BuiltInParameter.REBAR_ELEM_TOTAL_LENGTH, "Общая длина", false);
            definition.IsItemized = false;
            definition.ShowTitle = true;
            definition.ShowHeaders = true;
            for (int i = definition.GetFilterCount() - 1; i >= 0; i--) definition.RemoveFilter(i);
            definition.AddFilter(new ScheduleFilter(comments.FieldId, ScheduleFilterType.Contains, marker));
            return schedule;
        }

        private static void EnsureOptionalField(ScheduleDefinition definition, BuiltInParameter parameter, string heading)
        {
            ElementId parameterId = RevitIdFactory.FromLong((long)parameter);
            ScheduleField? existing = Enumerable.Range(0, definition.GetFieldCount()).Select(definition.GetField)
                .FirstOrDefault(candidate => candidate.ParameterId.GetIdValue() == parameterId.GetIdValue());
            if (existing != null)
            {
                existing.ColumnHeading = heading;
                existing.IsHidden = false;
                return;
            }
            SchedulableField? schedulable = definition.GetSchedulableFields()
                .FirstOrDefault(candidate => candidate.ParameterId.GetIdValue() == parameterId.GetIdValue());
            if (schedulable == null) return;
            ScheduleField field = definition.AddField(schedulable);
            field.ColumnHeading = heading;
        }

        private static ScheduleField EnsureField(ScheduleDefinition definition, BuiltInParameter parameter, string heading, bool hidden = false)
        {
            ElementId parameterId = RevitIdFactory.FromLong((long)parameter);
            ScheduleField? field = Enumerable.Range(0, definition.GetFieldCount()).Select(definition.GetField)
                .FirstOrDefault(candidate => candidate.ParameterId.GetIdValue() == parameterId.GetIdValue());
            if (field == null)
            {
                SchedulableField schedulable = definition.GetSchedulableFields()
                    .FirstOrDefault(candidate => candidate.ParameterId.GetIdValue() == parameterId.GetIdValue())
                    ?? throw new InvalidOperationException($"Параметр спецификации «{heading}» недоступен.");
                field = definition.AddField(schedulable);
            }
            field.ColumnHeading = heading;
            field.IsHidden = hidden;
            return field;
        }

        private static ViewSheet CreateOrGetSheet(Document doc, ElementId titleBlockId, Element host, string safeName, string key)
        {
            string number = "KBS-" + key;
            ViewSheet? existing = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .FirstOrDefault(sheet => string.Equals(sheet.SheetNumber, number, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;

            var used = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .Select(sheet => sheet.SheetNumber), StringComparer.OrdinalIgnoreCase);
            string candidate = number;
            for (int suffix = 2; used.Contains(candidate); suffix++) candidate = number + "-" + suffix;
            ViewSheet sheet = ViewSheet.Create(doc, titleBlockId);
            sheet.SheetNumber = candidate;
            sheet.Name = "Армирование " + safeName;
            return sheet;
        }

        private static void EnsureRebarMarkers(IReadOnlyList<Rebar> rebars, string hostMark, string marker)
        {
            int position = 1;
            foreach (Rebar rebar in rebars.OrderBy(item => item.Id.GetIdValue()))
            {
                Parameter? mark = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                if (mark == null || mark.IsReadOnly)
                    throw new InvalidOperationException($"Не удалось назначить позиционную марку стержню {rebar.Id}.");
                if (string.IsNullOrWhiteSpace(mark.AsString()))
                    mark.Set(hostMark + "-R" + position.ToString("D3", CultureInfo.InvariantCulture));
                position++;

                Parameter? comments = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (comments == null || comments.IsReadOnly)
                    throw new InvalidOperationException($"Не удалось записать служебную отметку у стержня {rebar.Id}.");
                string current = comments.AsString() ?? "";
                current = System.Text.RegularExpressions.Regex.Replace(current, @"\s*KBS-DOC-HOST-\d+", "");
                string hostPrefix = "Элемент " + hostMark + " / ";
                if (!current.StartsWith(hostPrefix, StringComparison.Ordinal))
                    current = hostPrefix + current;
                if (!current.Contains(marker, StringComparison.Ordinal))
                    current = (current.Length == 0 ? "" : current + " ") + marker;
                comments.Set(current);
            }
        }

        private static string CsvRow(Element host, string hostMark, Rebar rebar)
        {
            RebarBarType? type = rebar.Document.GetElement(rebar.GetTypeId()) as RebarBarType;
            Element? shape = rebar.Document.GetElement(rebar.GetShapeId());
            double length = rebar.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0.0;
            int quantity = rebar.get_Parameter(BuiltInParameter.REBAR_ELEM_QUANTITY_OF_BARS)?.AsInteger() ?? 1;
            string comments = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
            double diameterMm = type?.GetModelDiameter() * MmPerFoot ?? 0.0;
            double lengthMm = length * MmPerFoot;
            double totalLengthMm = lengthMm * quantity;
            double massKg = totalLengthMm / 1000.0 * diameterMm * diameterMm / 162.0;
            string barMark = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "";
            return string.Join(";", Csv(hostMark), Csv(host.Id.GetIdValue().ToString(CultureInfo.InvariantCulture)), Csv(host.UniqueId), Csv(host.Name),
                Csv(barMark), Csv(rebar.Id.GetIdValue().ToString(CultureInfo.InvariantCulture)), Csv(rebar.UniqueId), Csv(comments), Csv(type?.Name ?? ""), Csv(shape?.Name ?? ""),
                diameterMm.ToString("0.##", CultureInfo.InvariantCulture),
                lengthMm.ToString("0.##", CultureInfo.InvariantCulture), quantity.ToString(CultureInfo.InvariantCulture),
                totalLengthMm.ToString("0.##", CultureInfo.InvariantCulture), massKg.ToString("0.###", CultureInfo.InvariantCulture));
        }

        private static string Csv(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

        private static string SafeName(string value)
        {
            foreach (char invalid in new[] { '\\', '/', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~' })
                value = value.Replace(invalid, '-');
            return value.Trim();
        }
    }
}





