using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using RevitPlugin.FrogChairs.Core;

namespace RevitPlugin.UI.Geometry
{
    /// <summary>Читает контур плиты и проёмы из верхней грани перекрытия (в мм, координаты проекта).</summary>
    public static class FloorBoundaryReader
    {
        public const double FeetToMm = 304.8;

        public class FloorGeometry
        {
            public Polygon2D Outer { get; set; } = new Polygon2D();
            public List<Polygon2D> Openings { get; } = new List<Polygon2D>();
            public double ThicknessMm { get; set; }
            public double BottomZMm { get; set; }
        }

        public static FloorGeometry Read(Floor floor)
        {
            IList<Reference> topFaces = HostObjectUtils.GetTopFaces(floor);
            if (topFaces.Count == 0)
                throw new InvalidOperationException("У выбранной плиты не найдена верхняя грань.");

            var face = floor.GetGeometryObjectFromReference(topFaces[0]) as PlanarFace;
            if (face == null)
                throw new InvalidOperationException("Верхняя грань плиты не плоская — такие плиты пока не поддерживаются.");

            var loops = new List<Polygon2D>();
            foreach (CurveLoop loop in face.GetEdgesAsCurveLoops())
            {
                var polygon = new Polygon2D();
                foreach (Curve curve in loop)
                {
                    IList<XYZ> points = curve.Tessellate();
                    // последняя точка кривой совпадает с первой точкой следующей
                    for (int i = 0; i < points.Count - 1; i++)
                        polygon.Vertices.Add(new Point2D(points[i].X * FeetToMm, points[i].Y * FeetToMm));
                }
                if (polygon.Vertices.Count >= 3) loops.Add(polygon);
            }

            if (loops.Count == 0)
                throw new InvalidOperationException("Не удалось прочитать контур плиты.");

            // Внешний контур — петля с наибольшей площадью, остальные — проёмы
            int outerIndex = 0;
            for (int i = 1; i < loops.Count; i++)
                if (Math.Abs(Area(loops[i])) > Math.Abs(Area(loops[outerIndex]))) outerIndex = i;

            var result = new FloorGeometry { Outer = loops[outerIndex] };
            for (int i = 0; i < loops.Count; i++)
                if (i != outerIndex) result.Openings.Add(loops[i]);

            CompoundStructure? structure = floor.FloorType?.GetCompoundStructure();
            if (structure != null) result.ThicknessMm = structure.GetWidth() * FeetToMm;

            BoundingBoxXYZ? box = floor.get_BoundingBox(null);
            if (box != null) result.BottomZMm = box.Min.Z * FeetToMm;

            return result;
        }

        private static double Area(Polygon2D polygon)
        {
            double sum = 0.0;
            int n = polygon.Vertices.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
                sum += (polygon.Vertices[j].X * polygon.Vertices[i].Y) - (polygon.Vertices[i].X * polygon.Vertices[j].Y);
            return sum / 2.0;
        }
    }
}
