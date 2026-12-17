using RevitPlugin.UI.Infrastructure;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using RevitPlugin.UI.Views;

namespace RevitPlugin.UI.Geometry
{
    public enum PickSource
    {
        /// <summary>Кликами на модели; Revit показывает «Готово» и «Отмена».</summary>
        Manual,
        /// <summary>Элементы, выделенные в Revit прямо сейчас.</summary>
        CurrentSelection,
        ActiveView,
        WholeProject
    }

    /// <summary>Единый способ выбора элементов для всех команд плагина.</summary>
    public static class ElementPicker
    {
        /// <summary>Спрашивает, действительно ли отменить команду. true — отменить.</summary>
        public static bool ConfirmCancel(string title)
        {
            var dialog = new TaskDialog(title)
            {
                MainInstruction = "Отменить команду?",
                MainContent = "Выбор будет прерван, изменений в модели не будет.",
                CommonButtons = TaskDialogCommonButtons.None
            };
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Да, отменить", "Выйти из команды.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Нет, продолжить выбор", "Вернуться к выбору.");
            return dialog.Show() == TaskDialogResult.CommandLink1;
        }

        /// <summary>
        /// Выбор балок целиком: способ → выбор. Esc или «Отмена» на любом шаге сначала спрашивают подтверждение.
        /// null — пользователь подтвердил отмену.
        /// </summary>
        public static List<FamilyInstance>? PickBeamsInteractive(UIDocument uiDoc, string title, string whatAccusative, bool allowViewAndProject, bool multiple)
        {
            while (true)
            {
                PickSource? source = AskSource(title, whatAccusative, allowViewAndProject);
                if (source == null)
                {
                    if (ConfirmCancel(title)) return null;
                    continue;
                }

                while (true)
                {
                    try
                    {
                        return PickBeams(uiDoc, source.Value, multiple);
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                    {
                        if (ConfirmCancel(title)) return null;
                        if (source.Value != PickSource.Manual) break;
                    }
                }
            }
        }

        /// <summary>Выбор плиты с подтверждением отмены. isCancelled = true — пользователь отменил команду.</summary>
        public static Floor? PickFloorInteractive(UIDocument uiDoc, string title, out bool isCancelled)
        {
            isCancelled = false;
            while (true)
            {
                PickSource? source = AskSource(title, "плиту перекрытия", false);
                if (source == null)
                {
                    if (ConfirmCancel(title)) { isCancelled = true; return null; }
                    continue;
                }

                while (true)
                {
                    try
                    {
                        return PickFloor(uiDoc, source.Value);
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                    {
                        if (ConfirmCancel(title)) { isCancelled = true; return null; }
                        if (source.Value != PickSource.Manual) break;
                    }
                }
            }
        }

        /// <summary>Спрашивает, как выбирать. null — пользователь отменил.</summary>
        public static PickSource? AskSource(string title, string whatAccusative, bool allowViewAndProject)
        {
            var dialog = new TaskDialog(title)
            {
                MainInstruction = "Как выбрать " + whatAccusative + "?",
                MainContent = "После выбора «На модели» кликайте по элементам: завершить — кнопка «Готово» на ленте или Enter, отменить — «Отмена» или Esc.",
                CommonButtons = TaskDialogCommonButtons.Cancel
            };

            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Выбрать на модели", "Кликнуть по элементам вручную.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Взять уже выбранные", "Использовать элементы, выделенные в Revit сейчас.");
            if (allowViewAndProject)
            {
                dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Все на текущем виде", "Все подходящие элементы, видимые на активном виде.");
                dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink4, "Все в проекте", "Все подходящие элементы всего проекта.");
            }

            switch (dialog.Show())
            {
                case TaskDialogResult.CommandLink1: return PickSource.Manual;
                case TaskDialogResult.CommandLink2: return PickSource.CurrentSelection;
                case TaskDialogResult.CommandLink3: return PickSource.ActiveView;
                case TaskDialogResult.CommandLink4: return PickSource.WholeProject;
                default: return null;
            }
        }

        /// <summary>
        /// Выбор балок. При ручном выборе отмена вызывает Autodesk.Revit.Exceptions.OperationCanceledException,
        /// её обрабатывает вызывающая команда.
        /// </summary>
        public static List<FamilyInstance> PickBeams(UIDocument uiDoc, PickSource source, bool multiple)
        {
            Document doc = uiDoc.Document;
            var result = new List<FamilyInstance>();

            switch (source)
            {
                case PickSource.Manual:
                    if (multiple)
                    {
                        foreach (Reference reference in uiDoc.Selection.PickObjects(ObjectType.Element, new BeamFilter(), "Выберите балки. Завершить: «Завершить» или Enter. Отмена: Esc."))
                            AddIfBeam(result, doc.GetElement(reference));
                    }
                    else
                    {
                        Reference reference = uiDoc.Selection.PickObject(ObjectType.Element, new BeamFilter(), "Выберите балку. Отмена: Esc.");
                        AddIfBeam(result, doc.GetElement(reference));
                    }
                    break;

                case PickSource.CurrentSelection:
                    foreach (ElementId id in uiDoc.Selection.GetElementIds())
                        AddIfBeam(result, doc.GetElement(id));
                    break;

                case PickSource.ActiveView:
                    foreach (Element element in new FilteredElementCollector(doc, doc.ActiveView.Id).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().ToElements())
                        AddIfBeam(result, element);
                    break;

                case PickSource.WholeProject:
                    foreach (Element element in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().ToElements())
                        AddIfBeam(result, element);
                    break;
            }
            return result;
        }

        /// <summary>Выбор одной плиты перекрытия. null — подходящей плиты нет.</summary>
        public static Floor? PickFloor(UIDocument uiDoc, PickSource source)
        {
            Document doc = uiDoc.Document;

            if (source == PickSource.CurrentSelection)
            {
                foreach (ElementId id in uiDoc.Selection.GetElementIds())
                    if (doc.GetElement(id) is Floor selected) return selected;
                return null;
            }

            Reference reference = uiDoc.Selection.PickObject(ObjectType.Element, new FloorFilter(), "Выберите плиту перекрытия. Отмена: Esc.");
            return doc.GetElement(reference) as Floor;
        }

        /// <summary>
        /// Выбор плит перекрытия тем же способом, что и колонн/балок: вручную (несколько, «Завершить»/Enter),
        /// из выделенных, на виде, в проекте. Отмена при ручном выборе — OperationCanceledException.
        /// </summary>
        public static List<Floor> PickFloors(UIDocument uiDoc, PickSource source)
        {
            Document doc = uiDoc.Document;
            var result = new List<Floor>();

            switch (source)
            {
                case PickSource.Manual:
                    foreach (Reference reference in uiDoc.Selection.PickObjects(ObjectType.Element, new FloorFilter(), "Выберите плиты перекрытия. Завершить: «Завершить» или Enter. Отмена: Esc."))
                        AddIfFloor(result, doc.GetElement(reference));
                    break;

                case PickSource.CurrentSelection:
                    foreach (ElementId id in uiDoc.Selection.GetElementIds())
                        AddIfFloor(result, doc.GetElement(id));
                    break;

                case PickSource.ActiveView:
                    foreach (Element element in new FilteredElementCollector(doc, doc.ActiveView.Id).OfClass(typeof(Floor)).WhereElementIsNotElementType().ToElements())
                        AddIfFloor(result, element);
                    break;

                case PickSource.WholeProject:
                    foreach (Element element in new FilteredElementCollector(doc).OfClass(typeof(Floor)).WhereElementIsNotElementType().ToElements())
                        AddIfFloor(result, element);
                    break;
            }
            return result;
        }

        private static void AddIfFloor(List<Floor> list, Element? element)
        {
            if (element is Floor floor && !list.Any(existing => existing.Id == floor.Id)) list.Add(floor);
        }

        public static List<Element> PickReinforcementHosts(UIApplication app, PickSource source, bool beams, bool columns, bool slabs)
        {
            UIDocument uiDoc = app.ActiveUIDocument;
            Document doc = uiDoc.Document;
            var candidates = new List<Element>();
            if (source == PickSource.Manual)
            {
                using (PickPanel.Open(app.GetMainWindowHandle(), "Документация армирования",
                           "Выберите армированные балки, колонны и/или плиты. Завершите выбор кнопкой или Enter.", true))
                {
                    foreach (Reference reference in uiDoc.Selection.PickObjects(ObjectType.Element,
                                 new ReinforcedHostFilter(beams, columns, slabs),
                                 "Выберите армированные элементы и завершите выбор."))
                    {
                        Element? element = doc.GetElement(reference);
                        if (element != null) candidates.Add(element);
                    }
                }
            }
            else if (source == PickSource.CurrentSelection)
            {
                foreach (ElementId id in uiDoc.Selection.GetElementIds())
                {
                    Element? element = doc.GetElement(id);
                    if (element != null) candidates.Add(element);
                }
            }
            else
            {
                FilteredElementCollector collector = source == PickSource.ActiveView
                    ? new FilteredElementCollector(doc, doc.ActiveView.Id)
                    : new FilteredElementCollector(doc);
                candidates.AddRange(collector.WhereElementIsNotElementType().ToElements());
            }

            var hostIds = new HashSet<long>(new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()
                .Select(rebar => rebar.GetHostId().GetIdValue()));
            return candidates
                .Where(element => IsReinforcedHost(element, beams, columns, slabs) && hostIds.Contains(element.Id.GetIdValue()))
                .GroupBy(element => element.Id.GetIdValue())
                .Select(group => group.First())
                .ToList();
        }

        private static bool IsReinforcedHost(Element element, bool beams, bool columns, bool slabs)
        {
            if (slabs && element is Floor) return true;
            if (!(element is FamilyInstance instance)) return false;
            if (beams && instance.StructuralType == StructuralType.Beam) return true;
            return columns && (instance.StructuralType == StructuralType.Column
                || instance.Category?.Id.GetIdValue() == (long)BuiltInCategory.OST_StructuralColumns);
        }

        private static void AddIfBeam(List<FamilyInstance> list, Element? element)
        {
            if (element is FamilyInstance fi && fi.StructuralType == StructuralType.Beam) list.Add(fi);
        }

        private class BeamFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem) => elem is FamilyInstance fi && fi.StructuralType == StructuralType.Beam;
            public bool AllowReference(Reference reference, XYZ position) => false;
        }

        private class FloorFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem) => elem is Floor;
            public bool AllowReference(Reference reference, XYZ position) => false;
        }

        private sealed class ReinforcedHostFilter : ISelectionFilter
        {
            private readonly bool _beams;
            private readonly bool _columns;
            private readonly bool _slabs;

            public ReinforcedHostFilter(bool beams, bool columns, bool slabs)
            {
                _beams = beams;
                _columns = columns;
                _slabs = slabs;
            }

            public bool AllowElement(Element elem) => IsReinforcedHost(elem, _beams, _columns, _slabs);
            public bool AllowReference(Reference reference, XYZ position) => false;
        }
    }
}






