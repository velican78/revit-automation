using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace RevitPlugin.UI.Geometry
{
    /// <summary>Выбор несущих колонн: вручную, из выделенных, на виде и в проекте.</summary>
    public static class ColumnPicker
    {
        public static List<FamilyInstance> Pick(UIDocument uiDoc, PickSource source)
        {
            Document doc = uiDoc.Document;
            var result = new List<FamilyInstance>();
            switch (source)
            {
                case PickSource.Manual:
                    foreach (Reference reference in uiDoc.Selection.PickObjects(ObjectType.Element, new ColumnFilter(), "Выберите колонны. Завершить: «Завершить» или Enter. Отмена: Esc."))
                        Add(result, doc.GetElement(reference));
                    break;
                case PickSource.CurrentSelection:
                    foreach (ElementId id in uiDoc.Selection.GetElementIds()) Add(result, doc.GetElement(id));
                    break;
                case PickSource.ActiveView:
                    foreach (Element e in new FilteredElementCollector(doc, doc.ActiveView.Id).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().ToElements()) Add(result, e);
                    break;
                case PickSource.WholeProject:
                    foreach (Element e in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().ToElements()) Add(result, e);
                    break;
            }
            return result;
        }

        private static void Add(List<FamilyInstance> list, Element? element)
        {
            if (element is FamilyInstance fi && fi.StructuralType == StructuralType.Column) list.Add(fi);
        }

        private class ColumnFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem) => elem is FamilyInstance fi && fi.StructuralType == StructuralType.Column;
            public bool AllowReference(Reference reference, XYZ position) => false;
        }
    }
}
