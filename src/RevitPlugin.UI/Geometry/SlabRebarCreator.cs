using RevitPlugin.UI.Infrastructure;
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using RevitPlugin.FrogChairs.Core;

namespace RevitPlugin.UI.Geometry
{
    public static class SlabRebarCreator
    {
        private const double FeetPerMm = 1.0 / 304.8;
        private const double MmPerFoot = 304.8;

        public sealed class Result
        {
            public int CreatedBars { get; set; }
            public int FailedBars { get; set; }
            public List<string> Messages { get; } = new List<string>();
        }

        public static Result Create(Document doc, Floor floor, Polygon2D outer, IReadOnlyList<Polygon2D> openings,
            IReadOnlyList<SlabBarLayer> layers, bool replaceExisting, double stockLengthMm = 0.0, double lapFactor = 0.0,
            double angleRad = 0.0, int lapPhases = 2)
        {
            var result = new Result();
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            if (floor == null || !floor.IsValidObject || doc.GetElement(floor.Id) == null)
                throw new ArgumentException("Выбранная плита уже недоступна в документе.");

            PlanarFace topFace = GetTopFace(floor);
            if (topFace.FaceNormal.DotProduct(XYZ.BasisZ) < 0.999)
                throw new InvalidOperationException("Поддерживаются только горизонтальные плиты; наклонная плита пропущена.");

            List<SlabBarSegment> segments = SlabRebarLayout.Generate(outer, openings, layers, angleRad);
            if (stockLengthMm > 0.0) segments = SlabBarSplitter.Split(segments, stockLengthMm, lapFactor, lapPhases);
            if (segments.Count == 0)
                throw new InvalidOperationException("По заданным слоям и отступам не получено ни одного стержня.");

            List<RebarBarType> types = new FilteredElementCollector(doc).OfClass(typeof(RebarBarType)).Cast<RebarBarType>().ToList();
            if (types.Count == 0)
                throw new InvalidOperationException("В проекте нет типов арматуры. Загрузите хотя бы один тип в Revit.");

            using (var transaction = new Transaction(doc, "Kushon BIM Suite: армирование плиты"))
            {
                transaction.Start();
                try
                {
                    if (replaceExisting)
                    {
                        List<ElementId> oldRebar = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()
                            .Where(rebar => rebar.GetHostId() == floor.Id)
                            .Select(rebar => rebar.Id)
                            .ToList();
                        if (oldRebar.Count > 0) doc.Delete(oldRebar);
                    }

                    var barTypes = new Dictionary<double, RebarBarType>();
                    foreach (double diameter in segments.Select(segment => Math.Round(segment.DiameterMm, 1)).Distinct())
                        barTypes[diameter] = EnsureBarType(types, diameter, result.Messages);

                    foreach (SlabBarSegment segment in segments)
                    {
                        try
                        {
                            XYZ start = new XYZ(segment.StartXmm * FeetPerMm, segment.StartYmm * FeetPerMm, segment.CenterZmm * FeetPerMm);
                            XYZ end = new XYZ(segment.EndXmm * FeetPerMm, segment.EndYmm * FeetPerMm, segment.CenterZmm * FeetPerMm);
                            Curve curve = Line.CreateBound(start, end);
                            Rebar? rebar;
#if REVIT2026_OR_GREATER
                            using (var terminations = new BarTerminationsData(doc))
                                rebar = Rebar.CreateFromCurves(doc, RebarStyle.Standard, barTypes[Math.Round(segment.DiameterMm, 1)],
                                    floor, XYZ.BasisZ, new List<Curve> { curve }, terminations, true, true);
#else
                            rebar = Rebar.CreateFromCurves(doc, RebarStyle.Standard, barTypes[Math.Round(segment.DiameterMm, 1)],
                                null, null, floor, XYZ.BasisZ, new List<Curve> { curve },
                                RebarHookOrientation.Left, RebarHookOrientation.Left, true, true);
#endif

                            if (rebar == null)
                                throw new InvalidOperationException("Revit не создал стержень.");

                            Parameter? comments = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                            if (comments != null && !comments.IsReadOnly)
                                comments.Set("Kushon BIM Suite: плита " + floor.Id.GetIdValue() + ", " + segment.LayerName);
                            result.CreatedBars++;
                        }
                        catch (Exception ex)
                        {
                            result.FailedBars++;
                            if (result.Messages.Count < 8)
                                result.Messages.Add($"{segment.LayerName}, ({segment.StartXmm:0}; {segment.StartYmm:0})–({segment.EndXmm:0}; {segment.EndYmm:0}) мм: {ex.Message}");
                        }
                    }

                    if (result.CreatedBars == 0)
                        throw new InvalidOperationException("Revit не создал ни одного стержня. Первая ошибка: "
                            + (result.Messages.FirstOrDefault() ?? "неизвестная ошибка."));
                    transaction.Commit();
                }
                catch
                {
                    if (transaction.GetStatus() == TransactionStatus.Started)
                        transaction.RollBack();
                    throw;
                }
            }

            if (result.FailedBars > 0)
                result.Messages.Insert(0, $"Создано {result.CreatedBars} стержней, не создано {result.FailedBars}.");
            return result;
        }

        private static PlanarFace GetTopFace(Floor floor)
        {
            IList<Reference> references = HostObjectUtils.GetTopFaces(floor);
            if (references.Count == 0 || floor.GetGeometryObjectFromReference(references[0]) is not PlanarFace face)
                throw new InvalidOperationException("Не удалось определить плоскую верхнюю грань плиты.");
            return face;
        }

        internal static RebarBarType EnsureBarType(List<RebarBarType> types, double diameterMm, List<string> messages)
        {
            RebarBarType nearest = types.OrderBy(type => Math.Abs(type.GetModelDiameter() * MmPerFoot - diameterMm)).First();
            if (Math.Abs(nearest.GetModelDiameter() * MmPerFoot - diameterMm) <= 0.6) return nearest;

            string baseName = $"Kushon ⌀{diameterMm:0.#}";
            string name = baseName;
            for (int suffix = 2; types.Any(type => type.Name == name); suffix++)
                name = baseName + " (" + suffix + ")";

            var created = (RebarBarType)nearest.Duplicate(name);
            Parameter? diameter = created.get_Parameter(BuiltInParameter.REBAR_BAR_DIAMETER);
            if (diameter == null || diameter.IsReadOnly)
                throw new InvalidOperationException("Не удалось создать тип арматуры требуемого диаметра.");
            diameter.Set(diameterMm * FeetPerMm);
            types.Add(created);
            messages.Add($"Создан тип «{name}» копированием «{nearest.Name}». Проверьте радиусы гибки и класс стали в свойствах типа.");
            return created;
        }
    }
}





