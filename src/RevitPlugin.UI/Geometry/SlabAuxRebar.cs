using RevitPlugin.UI.Infrastructure;
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using RevitPlugin.FrogChairs.Core;

namespace RevitPlugin.UI.Geometry
{
    /// <summary>Параметры П-образных скоб по краю плиты (мм).</summary>
    public sealed class SlabUBarSpec
    {
        public double DiameterMm { get; set; }
        public double SpacingMm { get; set; }
        /// <summary>Длина полок от торца плиты внутрь.</summary>
        public double LegMm { get; set; }
        /// <summary>Защитный слой до торца плиты (до поверхности стержня).</summary>
        public double SideCoverMm { get; set; }
        /// <summary>Отступ первой и последней скобы от угла контура.</summary>
        public double CornerOffsetMm { get; set; }
        /// <summary>Ось верхней полки (под верхней сеткой).</summary>
        public double ZTopMm { get; set; }
        /// <summary>Ось нижней полки (над нижней сеткой).</summary>
        public double ZBottomMm { get; set; }
        public bool AtOpenings { get; set; }
    }

    /// <summary>Положение одной скобы: точка на торце, направление края и нормаль внутрь бетона.</summary>
    public sealed class SlabUBarPlacement
    {
        public double EdgeXmm { get; set; }
        public double EdgeYmm { get; set; }
        public double DirX { get; set; }
        public double DirY { get; set; }
        public double NormalX { get; set; }
        public double NormalY { get; set; }
    }

    /// <summary>Вспомогательная арматура плиты: лягушки (опоры верхней сетки) и П-образные скобы у краёв.</summary>
    public static class SlabAuxRebar
    {
        private const int FrogBatchSize = 100;
        private const double FeetPerMm = 1.0 / 304.8;
        private const double MinEdgeMm = 300.0;

        public sealed class Result
        {
            public int CreatedFrogs { get; set; }
            public int CreatedUBars { get; set; }
            public int CreatedExtra { get; set; }
            public int CreatedStirrups { get; set; }
            public int Deleted { get; set; }
            public int Failed { get; set; }
            public List<string> Messages { get; } = new List<string>();
        }

        /// <summary>
        /// Раскладка скоб по прямым участкам контура (и проёмов, если включено). Участки короче 300 мм пропускаются
        /// (так отсекаются мелкие отрезки дуг). Скобы соседних сторон разнесены, чтобы полки не пересекались в углу.
        /// </summary>
        public static List<SlabUBarPlacement> GenerateUBars(Polygon2D outer, IReadOnlyList<Polygon2D> openings, SlabUBarSpec spec)
        {
            var result = new List<SlabUBarPlacement>();
            AddLoop(result, outer, true, spec);
            if (spec.AtOpenings)
                foreach (Polygon2D opening in openings) AddLoop(result, opening, false, spec);
            return result;
        }

        private static void AddLoop(List<SlabUBarPlacement> result, Polygon2D loop, bool materialInside, SlabUBarSpec spec)
        {
            int n = loop.Vertices.Count;
            if (n < 3) return;
            double area = SignedArea(loop);
            if (Math.Abs(area) < 1e-6) return;

            // контур против часовой стрелки: внутренняя область слева от направления обхода
            bool normalOnLeft = materialInside == (area > 0.0);
            double step = Math.Max(1.0, spec.SpacingMm);

            for (int i = 0; i < n; i++)
            {
                Point2D a = loop.Vertices[i];
                Point2D b = loop.Vertices[(i + 1) % n];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                double length = Math.Sqrt(dx * dx + dy * dy);
                if (length < MinEdgeMm) continue;

                double ux = dx / length, uy = dy / length;
                double nx = normalOnLeft ? -uy : uy;
                double ny = normalOnLeft ? ux : -ux;

                double offset = (i % 2 == 0) ? spec.CornerOffsetMm : spec.CornerOffsetMm + spec.LegMm + spec.DiameterMm;
                double usable = length - 2.0 * offset;
                if (usable < 0.0) continue;

                int count = (int)Math.Floor(usable / step + 1e-9) + 1;
                double first = offset + (usable - (count - 1) * step) / 2.0;
                for (int k = 0; k < count; k++)
                {
                    double t = first + k * step;
                    result.Add(new SlabUBarPlacement
                    {
                        EdgeXmm = a.X + ux * t,
                        EdgeYmm = a.Y + uy * t,
                        DirX = ux,
                        DirY = uy,
                        NormalX = nx,
                        NormalY = ny
                    });
                }
            }
        }

        private static double SignedArea(Polygon2D polygon)
        {
            double sum = 0.0;
            int n = polygon.Vertices.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
                sum += (polygon.Vertices[j].X * polygon.Vertices[i].Y) - (polygon.Vertices[i].X * polygon.Vertices[j].Y);
            return sum / 2.0;
        }

        public static Result Create(Document doc, Floor floor, IReadOnlyList<FrogChairInstanceLocation> frogs, FrogChairDimensions? frogDims,
            IReadOnlyList<SlabUBarPlacement> uBars, SlabUBarSpec? uSpec,
            IReadOnlyList<SlabBarSegment>? extraBars = null, IReadOnlyList<SlabFrogZone>? zones = null,
            IReadOnlyList<SlabUBarPlacement>? stirrups = null, SlabOpeningSpec? stirrupSpec = null, bool deleteOldExtras = false, bool spatialFrogs = false)
        {
            var result = new Result();
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            bool hasFrogs = frogDims != null && frogs.Count > 0;
            bool hasUBars = uSpec != null && uBars.Count > 0;
            bool hasExtra = extraBars != null && extraBars.Count > 0;
            bool hasStirrups = stirrupSpec != null && stirrups != null && stirrups.Count > 0;
            if (!hasFrogs && !hasUBars && !hasExtra && !hasStirrups) return result;
            if (floor == null || !floor.IsValidObject || doc.GetElement(floor.Id) == null)
                throw new ArgumentException("Выбранная плита уже недоступна в документе.");

            List<RebarBarType> types = new FilteredElementCollector(doc).OfClass(typeof(RebarBarType)).Cast<RebarBarType>().ToList();
            if (types.Count == 0)
                throw new InvalidOperationException("В проекте нет типов арматуры. Загрузите хотя бы один тип в Revit.");

            using (var transaction = new Transaction(doc, "Kushon BIM Suite: вспомогательная арматура плиты"))
            {
                transaction.Start();
                try
                {
                    string tag = "Kushon BIM Suite: плита " + floor.Id.GetIdValue() + ", ";
                    string extraTag = ExtraPrefix(floor) + " ";

                    if (deleteOldExtras)
                    {
                        List<ElementId> old = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()
                            .Where(rebar => rebar.GetHostId() == floor.Id)
                            .Where(rebar => (rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "")
                                .StartsWith(ExtraPrefix(floor), StringComparison.Ordinal))
                            .Select(rebar => rebar.Id).ToList();
                        if (old.Count > 0) doc.Delete(old);
                        result.Deleted = old.Count;
                    }

                    if (hasFrogs)
                    {
                        FrogChairDimensions dims = frogDims!;
                        RebarBarType type = SlabRebarCreator.EnsureBarType(types, Math.Round(dims.FrogBarDiameterMm, 1), result.Messages);
                        double d = dims.FrogBarDiameterMm;
                        double halfShelf = dims.TopShelfLengthMm / 2.0;
                        var batch = new List<IList<Curve>>();
                        void FlushFrogs()
                        {
                            if (batch.Count == 0) return;
                            try
                            {
                                MakeFreeForm(doc, type, floor, batch, tag + "Лягушка");
                                result.CreatedFrogs += batch.Count;
                            }
                            catch
                            {
                                // пачка не создалась целиком: создаём по одной, чтобы найти проблемные
                                foreach (IList<Curve> single in batch)
                                {
                                    try
                                    {
                                        MakeFreeForm(doc, type, floor, new List<IList<Curve>> { single }, tag + "Лягушка");
                                        result.CreatedFrogs++;
                                    }
                                    catch (Exception inner)
                                    {
                                        Fail(result, "Лягушка: " + inner.Message);
                                    }
                                }
                            }
                            batch.Clear();
                        }

                        foreach (FrogChairInstanceLocation frog in frogs)
                        {
                            try
                            {
                                double angle = frog.RotationAngle * Math.PI / 180.0;
                                double ux = Math.Cos(angle), uy = Math.Sin(angle);
                                double cx = frog.Coordinates.X, cy = frog.Coordinates.Y;
                                // в зоне усиливающих сеток лягушка опирается на сетку усиления и ниже верхней усиливающей сетки
                                double zoneBottom = 0.0, zoneTop = 0.0;
                                if (zones != null)
                                    foreach (SlabFrogZone zone in zones)
                                        if (zone.Rect.Contains(cx, cy))
                                        {
                                            zoneBottom = Math.Max(zoneBottom, zone.BottomMm);
                                            zoneTop = Math.Max(zoneTop, zone.TopMm);
                                        }
                                double z0 = frog.Coordinates.Z + zoneBottom;
                                double height = dims.TotalHeightMm - zoneBottom - zoneTop;
                                if (height < 2.0 * d + 10.0)
                                    throw new InvalidOperationException("высота лягушки в зоне усиления слишком мала");
                                double zFoot = z0 + d / 2.0;
                                double zShelf = z0 + height - d / 2.0;

                                if (spatialFrogs)
                                {
                                    XYZ Q(double along, double across, double z) => new XYZ((cx + ux * along - uy * across) * FeetPerMm,
                                        (cy + uy * along + ux * across) * FeetPerMm, z * FeetPerMm);

                                    // ножки уходят в противоположные стороны перпендикулярно полке, как у стандартной «лягушки»
                                    batch.Add(Chain(new[]
                                    {
                                        Q(-halfShelf, -dims.FootLengthMm, zFoot), Q(-halfShelf, 0.0, zFoot),
                                        Q(-halfShelf, 0.0, zShelf), Q(halfShelf, 0.0, zShelf),
                                        Q(halfShelf, 0.0, zFoot), Q(halfShelf, dims.FootLengthMm, zFoot)
                                    }));
                                    if (batch.Count >= FrogBatchSize) FlushFrogs();
                                }
                                else
                                {
                                    XYZ P(double u, double z) => new XYZ((cx + ux * u) * FeetPerMm, (cy + uy * u) * FeetPerMm, z * FeetPerMm);

                                    List<Curve> curves = Chain(new[]
                                    {
                                        P(-(halfShelf + dims.FootLengthMm), zFoot), P(-halfShelf, zFoot),
                                        P(-halfShelf, zShelf), P(halfShelf, zShelf),
                                        P(halfShelf, zFoot), P(halfShelf + dims.FootLengthMm, zFoot)
                                    });
                                    Make(doc, type, floor, new XYZ(-uy, ux, 0.0), curves, tag + "Лягушка");
                                    result.CreatedFrogs++;
                                }
                            }
                            catch (Exception ex)
                            {
                                Fail(result, $"Лягушка ({frog.Coordinates.X:0}; {frog.Coordinates.Y:0}): {ex.Message}");
                            }
                        }
                        FlushFrogs();
                    }

                    if (hasUBars)
                    {
                        SlabUBarSpec spec = uSpec!;
                        RebarBarType type = SlabRebarCreator.EnsureBarType(types, Math.Round(spec.DiameterMm, 1), result.Messages);
                        double inner = spec.SideCoverMm + spec.DiameterMm / 2.0;
                        foreach (SlabUBarPlacement bar in uBars)
                        {
                            try
                            {
                                XYZ P(double along, double z) => new XYZ((bar.EdgeXmm + bar.NormalX * along) * FeetPerMm,
                                    (bar.EdgeYmm + bar.NormalY * along) * FeetPerMm, z * FeetPerMm);

                                List<Curve> curves = Chain(new[]
                                {
                                    P(spec.LegMm, spec.ZTopMm), P(inner, spec.ZTopMm),
                                    P(inner, spec.ZBottomMm), P(spec.LegMm, spec.ZBottomMm)
                                });
                                Make(doc, type, floor, new XYZ(bar.DirX, bar.DirY, 0.0), curves, tag + "П-образная скоба");
                                result.CreatedUBars++;
                            }
                            catch (Exception ex)
                            {
                                Fail(result, $"П-скоба ({bar.EdgeXmm:0}; {bar.EdgeYmm:0}): {ex.Message}");
                            }
                        }
                    }

                    if (hasExtra)
                    {
                        var extraTypes = new Dictionary<double, RebarBarType>();
                        foreach (SlabBarSegment segment in extraBars!)
                        {
                            try
                            {
                                double key = Math.Round(segment.DiameterMm, 1);
                                if (!extraTypes.TryGetValue(key, out RebarBarType? found))
                                {
                                    found = SlabRebarCreator.EnsureBarType(types, key, result.Messages);
                                    extraTypes[key] = found;
                                }
                                Curve curve = Line.CreateBound(
                                    new XYZ(segment.StartXmm * FeetPerMm, segment.StartYmm * FeetPerMm, segment.CenterZmm * FeetPerMm),
                                    new XYZ(segment.EndXmm * FeetPerMm, segment.EndYmm * FeetPerMm, segment.CenterZmm * FeetPerMm));
                                Make(doc, found, floor, XYZ.BasisZ, new List<Curve> { curve }, extraTag + segment.LayerName);
                                result.CreatedExtra++;
                            }
                            catch (Exception ex)
                            {
                                Fail(result, $"{segment.LayerName} ({segment.StartXmm:0}; {segment.StartYmm:0}): {ex.Message}");
                            }
                        }
                    }

                    if (hasStirrups)
                    {
                        SlabOpeningSpec spec = stirrupSpec!;
                        RebarBarType type = SlabRebarCreator.EnsureBarType(types, Math.Round(spec.StirDiameterMm, 1), result.Messages);
                        double near = spec.StirStartMm, far = spec.StirStartMm + spec.StirWidthMm;
                        foreach (SlabUBarPlacement stirrup in stirrups!)
                        {
                            try
                            {
                                XYZ P(double along, double z) => new XYZ((stirrup.EdgeXmm + stirrup.NormalX * along) * FeetPerMm,
                                    (stirrup.EdgeYmm + stirrup.NormalY * along) * FeetPerMm, z * FeetPerMm);

                                // замкнутый прямоугольный хомут в плоскости, перпендикулярной стороне проёма
                                List<Curve> curves = Chain(new[]
                                {
                                    P(near, spec.StirZBottomMm), P(far, spec.StirZBottomMm),
                                    P(far, spec.StirZTopMm), P(near, spec.StirZTopMm), P(near, spec.StirZBottomMm)
                                });
                                Make(doc, type, floor, new XYZ(stirrup.DirX, stirrup.DirY, 0.0), curves, extraTag + "Хомут проёма");
                                result.CreatedStirrups++;
                            }
                            catch (Exception ex)
                            {
                                Fail(result, $"Хомут проёма ({stirrup.EdgeXmm:0}; {stirrup.EdgeYmm:0}): {ex.Message}");
                            }
                        }
                    }

                    if (result.CreatedFrogs + result.CreatedUBars + result.CreatedExtra + result.CreatedStirrups == 0)
                        throw new InvalidOperationException("Revit не создал ни одного вспомогательного стержня. Первая ошибка: "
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
            return result;
        }

        /// <summary>Начало комментария арматуры, созданной модулем усиления для этой плиты.</summary>
        private static string ExtraPrefix(Floor floor) => "Kushon BIM Suite: усиление плиты " + floor.Id.GetIdValue() + ",";

        private static void Fail(Result result, string message)
        {
            result.Failed++;
            if (result.Messages.Count < 8) result.Messages.Add(message);
        }

        private static List<Curve> Chain(XYZ[] points)
        {
            var curves = new List<Curve>();
            for (int i = 0; i < points.Length - 1; i++)
                curves.Add(Line.CreateBound(points[i], points[i + 1]));
            return curves;
        }

        /// <summary>Свободная форма (пространственные стержни): каждый список кривых — один стержень набора.</summary>
        private static void MakeFreeForm(Document doc, RebarBarType type, Floor floor, IList<IList<Curve>> bars, string comment)
        {
#if REVIT2026_OR_GREATER
            using (RebarFreeFormCreationResult created = Rebar.CreateFreeForm(doc, type, floor, bars, RebarStyle.Standard))
            {
                if (created.Error != RebarFreeFormValidationResult.Success || created.Rebar == null)
                    throw new InvalidOperationException("свободная форма: " + created.Error);
                Parameter? comments = created.Rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (comments != null && !comments.IsReadOnly) comments.Set(comment);
            }
#else
            foreach (IList<Curve> barCurves in bars)
            {
                Rebar? rebar = Rebar.CreateFromCurves(doc, RebarStyle.Standard, type, null, null, floor, XYZ.BasisZ, barCurves,
                    RebarHookOrientation.Left, RebarHookOrientation.Left, true, true);
                if (rebar == null) throw new InvalidOperationException("Revit не создал стержень лягушки.");
                Parameter? comments = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                if (comments != null && !comments.IsReadOnly) comments.Set(comment);
            }
#endif
        }

        private static void Make(Document doc, RebarBarType type, Floor floor, XYZ normal, List<Curve> curves, string comment)
        {
            Rebar? rebar;
#if REVIT2026_OR_GREATER
            using (var terminations = new BarTerminationsData(doc))
                rebar = Rebar.CreateFromCurves(doc, RebarStyle.Standard, type, floor, normal, curves, terminations, true, true);
#else
            rebar = Rebar.CreateFromCurves(doc, RebarStyle.Standard, type, null, null, floor, normal, curves,
                RebarHookOrientation.Left, RebarHookOrientation.Left, true, true);
#endif
            if (rebar == null) throw new InvalidOperationException("Revit не создал стержень.");

            Parameter? comments = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
            if (comments != null && !comments.IsReadOnly) comments.Set(comment);
        }
    }
}



