#if !REVIT2026_OR_GREATER
using RebarTerminationOrientation = Autodesk.Revit.DB.Structure.RebarHookOrientation;
#endif
using RevitPlugin.UI.Infrastructure;
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using RevitPlugin.BeamReinforcement.Core;

namespace RevitPlugin.UI.Geometry
{
    /// <summary>
    /// Армирование прямоугольных вертикальных колонн: продольные стержни по периметру и хомуты с замками.
    /// Размеры и положение берутся из тела колонны; перед созданием читается уже существующая арматура модели (в первую очередь стержни балок,
    /// заведённые в колонну), и стержни или хомуты, которые её заденут, смещаются на ближайшее свободное место.
    /// </summary>
    public static class ColumnRebarCreator
    {
        private const double FeetPerMm = 1.0 / 304.8;
        private const double MmPerFoot = 304.8;

        public class Result
        {
            public int Columns { get; set; }
            public int Rebars { get; set; }
            public int TieElements { get; set; }
            public List<string> Messages { get; } = new List<string>();
            public HashSet<ElementId> ReinforcedColumnIds { get; } = new HashSet<ElementId>();
        }

        private sealed class Frame
        {
            public XYZ Origin { get; set; } = XYZ.Zero;   // центр сечения на отметке низа
            public XYZ Bx { get; set; } = XYZ.BasisX;
            public XYZ By { get; set; } = XYZ.BasisY;
            public double WidthMm { get; set; }
            public double DepthMm { get; set; }
            public double HeightMm { get; set; }
        }

        /// <summary>Размеры колонны (ширина, глубина, высота, мм) по её телу; null — колонна не вертикальная или геометрию прочитать нельзя.</summary>
        public static (double Width, double Depth, double Height)? ReadSize(FamilyInstance column)
        {
            try
            {
                Frame f = ReadFrame(column);
                return (f.WidthMm, f.DepthMm, f.HeightMm);
            }
            catch (Exception) { return null; }
        }

        public static Result Create(Document doc, IReadOnlyList<FamilyInstance> columns, ColumnSettings settings, bool hooksOutward, bool replaceExisting)
        {
            var result = new Result();
            List<RebarBarType> barTypes = new FilteredElementCollector(doc).OfClass(typeof(RebarBarType)).Cast<RebarBarType>().ToList();
            List<RebarHookType> hookTypes = new FilteredElementCollector(doc).OfClass(typeof(RebarHookType)).Cast<RebarHookType>().ToList();
            if (barTypes.Count == 0)
            {
                result.Messages.Add("В проекте нет ни одного типа арматурных стержней.");
                return result;
            }
            if (!hookTypes.Any(h => Math.Abs(h.HookAngle - HookAngleRadians(settings.HookKind)) < Math.PI / 180.0))
            {
                result.Messages.Add($"В проекте нет типа замка хомута с углом {HookAngleDegrees(settings.HookKind)}°. Арматура не изменена.");
                return result;
            }

            var index = new RebarClashIndex();
            var state = new HookState();
            int unresolved = 0, shiftedBars = 0;
            int jointZonesFound = 0;
            List<FamilyInstance> framing = settings.UseSeismicJointTies
                ? new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming)
                    .WhereElementIsNotElementType().OfType<FamilyInstance>()
                    .Where(beam => beam.StructuralType == StructuralType.Beam).ToList()
                : new List<FamilyInstance>();

            using (var transaction = new Transaction(doc, "TY: армирование колонн"))
            {
                transaction.Start();

                RebarBarType barType, tieType;
                try
                {
                    barType = EnsureBarType(barTypes, settings.BarDiameterMm, result.Messages);
                    tieType = EnsureBarType(barTypes, settings.TieDiameterMm, result.Messages);
                }
                catch (Exception ex)
                {
                    result.Messages.Add(ex.Message);
                    transaction.RollBack();
                    return result;
                }

                if (replaceExisting)
                {
                    var hosts = new HashSet<string>(columns.Select(c => c.Id.ToString() ?? ""));
                    var old = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()
                        .Where(r => hosts.Contains(r.GetHostId().ToString() ?? "") || IsStarterOf(r, hosts)).Select(r => r.Id).ToList();
                    if (old.Count > 0)
                    {
                        doc.Delete(old);
                        result.Messages.Add($"Удалена прежняя арматура в этих колоннах: {old.Count} шт.");
                    }
                }
                index.LoadExisting(doc);

                double tieBendMm = Math.Max(tieType.StirrupTieBendDiameter, tieType.StandardBendDiameter) * MmPerFoot;
                foreach (FamilyInstance column in columns)
                {
                    try
                    {
                        Frame frame = ReadFrame(column);
                        List<ColumnTieZone> jointZones = settings.UseSeismicJointTies || settings.TiesByClearHeight || !settings.TiesInsideJoint
                            ? ReadColumnJointZones(framing, frame, settings)
                            : new List<ColumnTieZone>();
                        if (settings.UseSeismicJointTies) jointZonesFound += jointZones.Count;
                        bool columnBelow = HasNeighbour(doc, column, frame, false);

                        // выпуски из фундамента: толщина фундамента из модели (элемент нужного вида под колонной) или заданная вручную
                        double anchorDepth = 0.0;
                        Element? foundation = null;
                        FoundationExtents? extents = null;
                        // выпуски из фундамента только у колонн, которые стоят на фундаменте (под ними нет другой колонны)
                        if (settings.StartFromFoundation && !columnBelow)
                        {
                            var found = FindFoundation(doc, frame, settings.Foundation);
                            if (found != null)
                            {
                                foundation = found.Value.Element;
                                extents = ExtentsOf(found.Value.Box, frame);
                                anchorDepth = (frame.Origin.Z - found.Value.BottomFt) * MmPerFoot - settings.FoundationBottomCoverMm;
                            }
                            else if (settings.FoundationThicknessMm > 0.0)
                                anchorDepth = settings.FoundationThicknessMm - settings.FoundationBottomCoverMm;
                            else
                                result.Messages.Add($"Колонна {column.Id}: фундамент вида «{KindName(settings.Foundation)}» под колонной не найден — выпуски не созданы; задайте толщину фундамента вручную.");
                        }

                        // выпуск сверху — только если выше есть колонна (или задано «всегда»); нижний нахлёст с отгибом — если есть выпуски или колонна ниже
                        ColumnSettings cs = settings.Copy();
                        bool needTop = settings.TopMode == TopExtensionMode.Always || (settings.TopMode == TopExtensionMode.Auto && HasNeighbour(doc, column, frame, true));
                        cs.TopExtensionMm = needTop ? settings.LapMm : 0.0;
                        cs.BottomLapConnection = (settings.StartFromFoundation && anchorDepth > 0.0) || columnBelow;
                        ColumnPlan plan = ColumnPlanner.Build(frame.WidthMm, frame.DepthMm, frame.HeightMm, cs, tieBendMm,
                            Math.Max(0.0, anchorDepth), jointZones);
                        foreach (string warning in plan.Warnings) result.Messages.Add($"Колонна {column.Id}: {warning}");
                        if (result.Messages.Count(m => m.StartsWith("Диагностика хомутов", StringComparison.Ordinal)) < 2)
                            result.Messages.Add($"Диагностика хомутов, колонна {column.Id}: высота {frame.HeightMm:0} мм, раскладка по высоте {plan.TieHeightMm:0} мм"
                                + (plan.TieHeightMm < frame.HeightMm - 1.0 ? " (до низа ригелей)" : " (вся высота колонны)")
                                + $", зон узлов: {jointZones.Count}, хомутов: {plan.Ties.Count}.");

                        string host = column.Id.ToString() ?? "";
                        int created = 0;
                        created += CreateStarters(doc, column, foundation ?? column, frame, plan, barType, index, host, extents, settings.FoundationBottomCoverMm);
                        created += CreateBars(doc, column, frame, plan, cs, barType, index, host, plan.Starters.Count > 0 || columnBelow, ref shiftedBars, ref unresolved);
                        int createdTies = CreateTies(doc, column, frame, plan, tieType, hookTypes, hooksOutward, state, index, host, ref unresolved);
                        created += createdTies;
                        result.TieElements += createdTies;
                        result.Rebars += created;
                        if (created > 0)
                        {
                            result.Columns++;
                            result.ReinforcedColumnIds.Add(column.Id);
                        }
                    }
                    catch (Exception ex)
                    {
                        result.Messages.Add($"Колонна {column.Id}: {ex.Message}");
                    }
                }
                transaction.Commit();
            }

            if (shiftedBars > 0) result.Messages.Add($"Продольных стержней сдвинуто вдоль грани, чтобы не задеть арматуру балок: {shiftedBars}.");
            if (jointZonesFound > 0)
                result.Messages.Add($"Найдено участков узлов ригель–колонна: {jointZonesFound}; максимальный шаг хомутов в этих участках — {ColumnPlanner.JointTieSpacing(settings):0} мм по выбранному варианту. Это автоматическое предварительное детализирование, не подтверждение соответствия норме; жёсткость узлов по модели не проверяется.");
            else if (settings.UseSeismicJointTies)
                result.Messages.Add("Пересечений осей прямых ригелей с сечениями колонн не обнаружено; базовый шаг хомутов не изменён.");
            if (state.SkippedClashing > 0) result.Messages.Add($"Хомутов не создано на расчётных отметках: {state.SkippedClashing} — конфликт с арматурой. Автоматическое смещение по высоте отключено, чтобы не нарушать шаг; проверьте узел вручную.");
            if (state.SkippedJointClashing > 0)
                result.Messages.Add($"Из них в узлах ригель–колонна не создано хомутов: {state.SkippedJointClashing}. Требуется устранить конфликт арматуры вручную.");
            int otherUnresolved = Math.Max(0, unresolved - state.SkippedClashing);
            if (otherUnresolved > 0) result.Messages.Add($"Не удалось создать без пересечений: {otherUnresolved} элементов — проверьте узел вручную.");
            if (state.Hooked > 0) result.Messages.Add($"Хомутов с замками: {state.Hooked}.");
            if (state.Failed > 0)
                result.Messages.Add($"Не удалось создать {state.Failed} хомутов с замками после повторных попыток; они пропущены. Ошибки вариантов Revit: {state.FirstError}");
            if (!string.IsNullOrWhiteSpace(state.HookTypeName))
            {
                string action = state.HookTypeCreated ? "Создан и используется" : "Используется";
                result.Messages.Add($"{action} тип крюка для хомутов StirrupTie: «{state.HookTypeName}».");
            }
            if (state.ShapeDefinesHooks.HasValue)
                result.Messages.Add($"В настройках проекта крюки задаются формой стержня: {(state.ShapeDefinesHooks.Value ? "да" : "нет")}.");
            return result;
        }

        private static List<ColumnTieZone> ReadColumnJointZones(IReadOnlyList<FamilyInstance> framing, Frame frame, ColumnSettings settings)
        {
            var zones = new List<ColumnTieZone>();
            double maxSpacingMm = ColumnPlanner.JointTieSpacing(settings);
            double left = -frame.WidthMm / 2.0, right = frame.WidthMm / 2.0;
            double bottom = -frame.DepthMm / 2.0, top = frame.DepthMm / 2.0;

            foreach (FamilyInstance beam in framing)
            {
                if (beam.StructuralType != StructuralType.Beam ||
                    !(beam.Location is LocationCurve location) || !(location.Curve is Line)) continue;
                BoundingBoxXYZ? box = beam.get_BoundingBox(null);
                if (box == null) continue;

                BeamAxis? axis = BeamReader.ReadAxis(beam);
                double halfWidth = Math.Max(0.0, axis?.WidthMm ?? 0.0) / 2.0;
                XYZ start = location.Curve.GetEndPoint(0), end = location.Curve.GetEndPoint(1);
                (double X, double Y) a = ToFramePlan(start, frame);
                (double X, double Y) b = ToFramePlan(end, frame);
                if (!SegmentIntersectsRectangle(a.X, a.Y, b.X, b.Y,
                    left - halfWidth, right + halfWidth, bottom - halfWidth, top + halfWidth))
                    continue;

                double minZ = double.MaxValue, maxZ = double.MinValue;
                Transform transform = box.Transform;
                for (int x = 0; x <= 1; x++)
                    for (int y = 0; y <= 1; y++)
                        for (int z = 0; z <= 1; z++)
                        {
                            XYZ corner = transform.OfPoint(new XYZ(
                                x == 0 ? box.Min.X : box.Max.X,
                                y == 0 ? box.Min.Y : box.Max.Y,
                                z == 0 ? box.Min.Z : box.Max.Z));
                            minZ = Math.Min(minZ, corner.Z);
                            maxZ = Math.Max(maxZ, corner.Z);
                        }

                double startMm = Math.Max(0.0, (minZ - frame.Origin.Z) * MmPerFoot);
                double endMm = Math.Min(frame.HeightMm, (maxZ - frame.Origin.Z) * MmPerFoot);
                if (endMm - startMm > 1.0)
                    zones.Add(new ColumnTieZone { StartMm = startMm, EndMm = endMm, MaxSpacingMm = maxSpacingMm });
            }

            var merged = new List<ColumnTieZone>();
            foreach (ColumnTieZone zone in zones.OrderBy(z => z.StartMm))
            {
                if (merged.Count == 0 || zone.StartMm > merged[merged.Count - 1].EndMm)
                    merged.Add(zone);
                else
                {
                    merged[merged.Count - 1].EndMm = Math.Max(merged[merged.Count - 1].EndMm, zone.EndMm);
                    merged[merged.Count - 1].MaxSpacingMm = Math.Min(merged[merged.Count - 1].MaxSpacingMm, zone.MaxSpacingMm);
                }
            }
            return merged;
        }

        private static (double X, double Y) ToFramePlan(XYZ point, Frame frame)
        {
            XYZ offset = point - frame.Origin;
            return (offset.DotProduct(frame.Bx) * MmPerFoot, -offset.DotProduct(frame.By) * MmPerFoot);
        }

        private static bool SegmentIntersectsRectangle(double x0, double y0, double x1, double y1,
            double left, double right, double bottom, double top)
        {
            double dx = x1 - x0, dy = y1 - y0;
            double t0 = 0.0, t1 = 1.0;
            double[] p = { -dx, dx, -dy, dy };
            double[] q = { x0 - left, right - x0, y0 - bottom, top - y0 };
            for (int i = 0; i < p.Length; i++)
            {
                if (Math.Abs(p[i]) < 1e-9)
                {
                    if (q[i] < 0.0) return false;
                    continue;
                }

                double r = q[i] / p[i];
                if (p[i] < 0.0) t0 = Math.Max(t0, r);
                else t1 = Math.Min(t1, r);
                if (t0 > t1) return false;
            }
            return true;
        }

        // ---------- соседние колонны

        /// <summary>Есть ли колонна выше (above = true) или ниже над тем же местом в плане: низ верхней / верх нижней в пределах 300 мм от торца этой колонны.</summary>
        private static bool HasNeighbour(Document doc, FamilyInstance column, Frame frame, bool above)
        {
            const double tolFt = 0.02, zTolFt = 300.0 * FeetPerMm;
            double edge = above ? frame.Origin.Z + frame.HeightMm * FeetPerMm : frame.Origin.Z;
            foreach (Element other in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType())
            {
                if (other.Id == column.Id) continue;
                BoundingBoxXYZ? box = other.get_BoundingBox(null);
                if (box == null) continue;
                XYZ c = frame.Origin;
                if (c.X < box.Min.X - tolFt || c.X > box.Max.X + tolFt || c.Y < box.Min.Y - tolFt || c.Y > box.Max.Y + tolFt) continue;
                double neighbourEdge = above ? box.Min.Z : box.Max.Z;
                if (Math.Abs(neighbourEdge - edge) <= zTolFt) return true;
            }
            return false;
        }

        // ---------- выпуски из фундамента

        private static string KindName(FoundationKind kind)
            => kind == FoundationKind.Strip ? "ленточный" : kind == FoundationKind.Slab ? "плита" : kind == FoundationKind.Pile ? "свайный (ростверк)" : "столбчатый (отдельный)";

        /// <summary>Границы фундамента в системе колонны (x, y от центра сечения, мм).</summary>
        private sealed class FoundationExtents
        {
            public double MinX { get; set; }
            public double MaxX { get; set; }
            public double MinY { get; set; }
            public double MaxY { get; set; }
        }

        private static FoundationExtents ExtentsOf(BoundingBoxXYZ box, Frame frame)
        {
            var e = new FoundationExtents { MinX = double.MaxValue, MaxX = double.MinValue, MinY = double.MaxValue, MaxY = double.MinValue };
            foreach (double cx in new[] { box.Min.X, box.Max.X })
                foreach (double cy in new[] { box.Min.Y, box.Max.Y })
                {
                    XYZ v = new XYZ(cx, cy, 0.0) - new XYZ(frame.Origin.X, frame.Origin.Y, 0.0);
                    double x = v.DotProduct(frame.Bx) * MmPerFoot, y = -v.DotProduct(frame.By) * MmPerFoot;
                    if (x < e.MinX) e.MinX = x;
                    if (x > e.MaxX) e.MaxX = x;
                    if (y < e.MinY) e.MinY = y;
                    if (y > e.MaxY) e.MaxY = y;
                }
            return e;
        }

        private static bool IsStarterOf(Rebar rebar, HashSet<string> columnIds)
        {
            string? comment = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString();
            if (comment == null || !comment.StartsWith("TY: колонна, выпуск", StringComparison.Ordinal)) return false;
            return columnIds.Any(id => comment.Contains("(колонна " + id + ")"));
        }

        /// <summary>
        /// Фундамент под колонной нужного вида: столбчатый и свайный — экземпляр семейства, ленточный — ленточный фундамент (WallFoundation),
        /// плита — плита перекрытия категории «Несущие фундаменты». Ищется элемент, в габаритный ящик которого попадает центр низа колонны.
        /// </summary>
        private static (Element Element, double TopFt, double BottomFt, BoundingBoxXYZ Box)? FindFoundation(Document doc, Frame frame, FoundationKind kind)
        {
            const double tolFt = 0.02, zTolFt = 0.5;
            (Element Element, double TopFt, double BottomFt, BoundingBoxXYZ Box)? best = null;
            double bestArea = double.MaxValue;
            foreach (Element element in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFoundation).WhereElementIsNotElementType())
            {
                bool kindOk = kind == FoundationKind.Strip ? element is WallFoundation
                    : kind == FoundationKind.Slab ? element is Floor
                    : element is FamilyInstance;
                if (!kindOk) continue;

                BoundingBoxXYZ? box = element.get_BoundingBox(null);
                if (box == null) continue;
                XYZ c = frame.Origin;
                if (c.X < box.Min.X - tolFt || c.X > box.Max.X + tolFt || c.Y < box.Min.Y - tolFt || c.Y > box.Max.Y + tolFt) continue;
                if (c.Z < box.Min.Z - zTolFt || c.Z > box.Max.Z + zTolFt) continue;

                double area = (box.Max.X - box.Min.X) * (box.Max.Y - box.Min.Y);
                if (area < bestArea) { bestArea = area; best = (element, box.Max.Z, box.Min.Z, box); }
            }
            return best;
        }

        /// <summary>Выпуски: стержни, уходящие в фундамент с отгибом внизу и поднимающиеся над низом колонны на длину нахлёста. Хозяин — фундамент (иначе колонна).</summary>
        private static int CreateStarters(Document doc, FamilyInstance column, Element host, Frame frame, ColumnPlan plan, RebarBarType type, RebarClashIndex index, string columnId, FoundationExtents? extents, double coverMm)
        {
            int count = 0;
            foreach (ColumnStarter starter in plan.Starters)
            {
                try
                {
                    var points = new List<XYZ>();
                    XYZ legWorld = XYZ.BasisZ;

                    // отгиб идёт наружу и не должен выходить за фундамент (за вычетом защитного слоя)
                    double leg = starter.LegMm;
                    if (extents != null)
                    {
                        double edge = starter.LegDirX > 0 ? extents.MaxX : starter.LegDirX < 0 ? extents.MinX : starter.LegDirY > 0 ? extents.MaxY : extents.MinY;
                        double coord = starter.LegDirX != 0.0 ? starter.X : starter.Y;
                        leg = Math.Min(leg, Math.Abs(edge - coord) - coverMm);
                    }
                    if (leg >= 20.0)
                    {
                        points.Add(Point(frame, starter.X + starter.LegDirX * leg, starter.Y + starter.LegDirY * leg, starter.ZBottomMm));
                        legWorld = frame.Bx * starter.LegDirX - frame.By * starter.LegDirY;
                    }
                    else leg = 0.0;
                    points.Add(Point(frame, starter.X, starter.Y, starter.ZBottomMm));
                    points.Add(Point(frame, starter.X, starter.Y, starter.ZTopMm));

                    var curves = new List<Curve>();
                    for (int i = 0; i + 1 < points.Count; i++) curves.Add(Line.CreateBound(points[i], points[i + 1]));
                    XYZ normal = leg > 0.0 ? XYZ.BasisZ.CrossProduct(legWorld).Normalize() : frame.Bx;

                    Rebar? rebar = CreateRebar(doc, RebarStyle.Standard, type, host, normal, curves, null, RebarTerminationOrientation.Left, true);
                    if (rebar == null) throw new InvalidOperationException("Revit вернул пустой результат.");
                    Tag(rebar, $"TY: колонна, выпуск (колонна {columnId})");
                    double radiusFt = starter.DiameterMm / 2.0 * FeetPerMm;
                    foreach (Curve c in curves) index.Add(c.GetEndPoint(0), c.GetEndPoint(1), radiusFt, columnId);
                    count++;
                }
                catch (Exception) { /* выпуск не создался — в отчёте это видно по числу созданных стержней */ }
            }
            return count;
        }

        // ---------- продольные стержни

        private static int CreateBars(Document doc, FamilyInstance column, Frame frame, ColumnPlan plan, ColumnSettings s, RebarBarType type,
            RebarClashIndex index, string host, bool jogBottom, ref int shifted, ref int unresolved)
        {
            double maxX = plan.Bars.Max(b => Math.Abs(b.X)), maxY = plan.Bars.Max(b => Math.Abs(b.Y));
            double radiusFt = s.BarDiameterMm / 2.0 * FeetPerMm, gapFt = 2.0 * FeetPerMm;
            var placed = new List<(double X, double Y)>();
            int count = 0;

            foreach (ColumnBar bar in plan.Bars)
            {
                double x = bar.X, y = bar.Y;
                double z0 = plan.BottomMm + (jogBottom ? bar.BottomLapOffsetMm : 0.0);
                double z1 = plan.TopMm + bar.TopLapOffsetMm;
                List<Curve> CreateBarCurves(double px, double py, out XYZ normal)
                {
                    var spans = new List<OffsetSpan>();
                    double inX = 0.0, inY = 0.0, offsetMm = s.BarDiameterMm + 5.0;
                    bool onX = Math.Abs(Math.Abs(bar.X) - maxX) < 6.0;
                    bool onY = Math.Abs(Math.Abs(bar.Y) - maxY) < 6.0;
                    if (onX) inX = -Math.Sign(px);
                    if (onY) inY = -Math.Sign(py);
                    double inLen = Math.Sqrt(inX * inX + inY * inY);
                    if (jogBottom && inLen > 0.0 && plan.LapMm > 0.0 && z0 + plan.LapMm + 6.0 * offsetMm < z1)
                    {
                        inX /= inLen;
                        inY /= inLen;
                        spans.Add(new OffsetSpan(z0, z0 + plan.LapMm, offsetMm, false, true));
                    }

                    List<(double S, double Offset)> profile = BarOffsetProfile.Points(z0, z1, spans);
                    var curves = new List<Curve>();
                    for (int i = 0; i + 1 < profile.Count; i++)
                        curves.Add(Line.CreateBound(
                            Point(frame, px + inX * profile[i].Offset, py + inY * profile[i].Offset, profile[i].S),
                            Point(frame, px + inX * profile[i + 1].Offset, py + inY * profile[i + 1].Offset, profile[i + 1].S)));

                    bool bent = profile.Any(p => Math.Abs(p.Offset) > 0.01);
                    normal = bent ? XYZ.BasisZ.CrossProduct(frame.Bx * inX - frame.By * inY).Normalize() : frame.Bx;
                    return curves;
                }

                bool Free(double px, double py)
                {
                    foreach (var p in placed)
                        if (Math.Sqrt((px - p.X) * (px - p.X) + (py - p.Y) * (py - p.Y)) < s.BarDiameterMm + 10.0) return false;
                    List<Curve> candidate = CreateBarCurves(px, py, out _);
                    return candidate.All(c => index.Clearance(c.GetEndPoint(0), c.GetEndPoint(1), radiusFt, host) >= gapFt);
                }

                if (!Free(x, y))
                {
                    bool onTop = Math.Abs(Math.Abs(bar.Y) - maxY) < 1.0, onSide = Math.Abs(Math.Abs(bar.X) - maxX) < 1.0;
                    bool corner = onTop && onSide;
                    bool done = false;
                    for (double m = 5.0; m <= 100.0 && !done; m += 5.0)
                    {
                        var options = new List<(double X, double Y)>();
                        if (corner)
                        {
                            options.Add((x - Math.Sign(x) * m, y));
                            options.Add((x, y - Math.Sign(y) * m));
                            options.Add((x - Math.Sign(x) * m, y - Math.Sign(y) * m));
                        }
                        else if (onTop) { options.Add((x + m, y)); options.Add((x - m, y)); }
                        else { options.Add((x, y + m)); options.Add((x, y - m)); }
                        foreach (var o in options)
                        {
                            if (Math.Abs(o.X) > maxX + 0.5 || Math.Abs(o.Y) > maxY + 0.5) continue;
                            if (Free(o.X, o.Y)) { x = o.X; y = o.Y; done = true; shifted++; break; }
                        }
                    }
                    if (!done) unresolved++;
                }

                placed.Add((x, y));
                try
                {
                    List<Curve> curves = CreateBarCurves(x, y, out XYZ normal);
                    Rebar? rebar = CreateRebar(doc, RebarStyle.Standard, type, column, normal, curves, null, RebarTerminationOrientation.Left, true);
                    if (rebar == null) throw new InvalidOperationException("Revit вернул пустой результат.");
                    Tag(rebar, $"TY: колонна, продольная (колонна {column.Id})");
                    foreach (Curve c in curves) index.Add(c.GetEndPoint(0), c.GetEndPoint(1), radiusFt, host);
                    count++;
                }
                catch (Exception) { unresolved++; }
            }
            return count;
        }

        // ---------- хомуты

        private sealed class HookState
        {
            public int Hooked { get; set; }
            public int SkippedClashing { get; set; }
            public int SkippedJointClashing { get; set; }
            public int Failed { get; set; }
            public string? FirstError { get; set; }
            public string? HookTypeName { get; set; }
            public bool HookTypeCreated { get; set; }
            public bool? ShapeDefinesHooks { get; set; }
        }

        private static readonly (string Label, RebarStyle Style, bool Open, bool FlipStart, bool FlipEnd, bool CreateNewShape, bool BarInsets)[] HookAttempts =
        {
            ("[замкнутый контур, основной API]", RebarStyle.StirrupTie, false, false, false, true, false),
            ("[разомкнутый контур, крюки в одну сторону]", RebarStyle.StirrupTie, true, false, false, true, false),
            ("[разомкнутый контур, конец развёрнут]", RebarStyle.StirrupTie, true, false, true, true, false),
            ("[разомкнутый контур, начало развёрнуто]", RebarStyle.StirrupTie, true, true, false, true, false),
            ("[разомкнутый контур, оба крюка развёрнуты]", RebarStyle.StirrupTie, true, true, true, true, false),
            ("[разомкнутый контур, существующая форма]", RebarStyle.StirrupTie, true, false, true, false, true)
        };

        private static int CreateTies(Document doc, FamilyInstance column, Frame frame, ColumnPlan plan, RebarBarType type, List<RebarHookType> hookTypes,
            bool hooksOutward, HookState state, RebarClashIndex index, string host, ref int unresolved)
        {
            if (plan.Ties.Count == 0) return 0;
            double radiusFt = plan.Ties[0].DiameterMm / 2.0 * FeetPerMm, gapFt = 2.0 * FeetPerMm;
            state.ShapeDefinesHooks ??= ReinforcementSettings.GetReinforcementSettings(doc).RebarShapeDefinesHooks;
            RebarHookType hook = EnsureStirrupHookType(hookTypes, plan.Ties[0].Kind, state);
            RebarTerminationOrientation orientation = hooksOutward ? RebarTerminationOrientation.Right : RebarTerminationOrientation.Left;

            int count = 0;
            double previous = double.NegativeInfinity;
            foreach (ColumnTie tie in plan.Ties)
            {
                double minZ = previous + tie.DiameterMm + 15.0;
                double z = tie.ZMm;
                previous = tie.ZMm;
                if (z < Math.Max(0.0, minZ) || z > plan.HeightMm - 5.0 ||
                    TieClearance(frame, tie, z, index, radiusFt, gapFt, host) < gapFt)
                {
                    unresolved++;
                    state.SkippedClashing++;
                    if (tie.IsJointTie) state.SkippedJointClashing++;
                    continue;
                }

                // углы по порядку: верх-лево, верх-право, низ-право, низ-лево
                XYZ[] corners =
                {
                    Point(frame, tie.Left, tie.Top, z), Point(frame, tie.Right, tie.Top, z),
                    Point(frame, tie.Right, tie.Bottom, z), Point(frame, tie.Left, tie.Bottom, z)
                };

                try
                {
                    Rebar? rebar = null;
                    List<Curve>? createdCurves = null;
                    var attemptErrors = new List<string>();
                    int attemptIndex = 0;
                    while (rebar == null && attemptIndex < HookAttempts.Length)
                    {
                        var attempt = HookAttempts[attemptIndex++];
                        var sub = new SubTransaction(doc);
                        sub.Start();
                        try
                        {
                            List<Curve> curves = attempt.Open
                                ? OpenCurves(corners, tie.Corner, attempt.BarInsets ? tie.StartInsetMm : 2.0, attempt.BarInsets ? tie.EndInsetMm : 2.0)
                                : ClosedCurves(corners, tie.Corner);
                            RebarTerminationOrientation startOrientation = attempt.FlipStart ? FlipOrientation(orientation) : orientation;
                            RebarTerminationOrientation endOrientation = attempt.FlipEnd ? FlipOrientation(orientation) : orientation;
                            XYZ firstDirection = curves[0].GetEndPoint(1) - curves[0].GetEndPoint(0);
                            XYZ secondDirection = curves[1].GetEndPoint(1) - curves[1].GetEndPoint(0);
                            XYZ normal = firstDirection.CrossProduct(secondDirection).Normalize();
                            rebar = CreateRebarWithTerminations(doc, attempt.Style, type, column, normal, curves, hook,
                                startOrientation, endOrientation, attempt.CreateNewShape);
                            string hookDetails = "";
                            if (rebar != null && HasHooks(rebar, curves, hook, out hookDetails)) { createdCurves = curves; sub.Commit(); state.Hooked++; }
                            else
                            {
                                sub.RollBack();
                                attemptErrors.Add(attempt.Label + (rebar == null ? " пустой результат." : " Revit создал хомут без замков. " + hookDetails));
                                rebar = null;
                            }
                        }
                        catch (Exception ex)
                        {
                            sub.RollBack();
                            rebar = null;
                            attemptErrors.Add(attempt.Label + " " + ex.Message);
                        }
                    }

                    if (rebar == null || createdCurves == null)
                    {
                        unresolved++;
                        state.Failed++;
                        state.FirstError ??= attemptErrors.Count == 0 ? "Revit не создал хомут." : string.Join(" | ", attemptErrors);
                        continue;
                    }
                    Tag(rebar, $"TY: колонна, хомут (колонна {column.Id})");
                    foreach (Curve curve in createdCurves)
                        index.Add(curve.GetEndPoint(0), curve.GetEndPoint(1), radiusFt, host);
                    count++;
                }
                catch (Exception ex)
                {
                    unresolved++;
                    state.Failed++;
                    state.FirstError ??= ex.Message;
                }
            }
            return count;
        }

        private static bool HasHooks(Rebar rebar, IList<Curve> curves, RebarHookType hook, out string details)
        {
            ElementId startHookId = rebar.GetHookTypeId(0), endHookId = rebar.GetHookTypeId(1);
            Parameter? length = rebar.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH);
            double extraLengthMm = length == null
                ? double.NaN
                : (length.AsDouble() - curves.Sum(c => c.Length)) * MmPerFoot;
            bool hookIdsMatch = startHookId == hook.Id && endHookId == hook.Id;
            bool lengthConfirmsHooks = !double.IsNaN(extraLengthMm) && extraLengthMm > 10.0;
            details = $"ID крюков {startHookId.GetIdValue()}/{endHookId.GetIdValue()}, ожидается {hook.Id.GetIdValue()}; длина сверх контура {extraLengthMm:F1} мм.";
            return hookIdsMatch || lengthConfirmsHooks;
        }

        private static RebarTerminationOrientation FlipOrientation(RebarTerminationOrientation orientation)
            => orientation == RebarTerminationOrientation.Left ? RebarTerminationOrientation.Right : RebarTerminationOrientation.Left;

        private static double HookAngleRadians(HookKind kind)
            => HookAngleDegrees(kind) * Math.PI / 180.0;

        private static int HookAngleDegrees(HookKind kind)
            => kind == HookKind.Hook135 ? 135 : kind == HookKind.Hook90 ? 90 : 180;

        private static RebarHookType EnsureStirrupHookType(List<RebarHookType> hookTypes, HookKind kind, HookState state)
        {
            double targetAngle = HookAngleRadians(kind);
            RebarHookType? stirrupHook = hookTypes.FirstOrDefault(h =>
                h.Style == RebarStyle.StirrupTie && Math.Abs(h.HookAngle - targetAngle) < Math.PI / 180.0);
            if (stirrupHook != null)
            {
                state.HookTypeName = stirrupHook.Name;
                return stirrupHook;
            }

            RebarHookType source = hookTypes.FirstOrDefault(h => Math.Abs(h.HookAngle - targetAngle) < Math.PI / 180.0)
                ?? throw new InvalidOperationException($"Не найден тип замка хомута с углом {HookAngleDegrees(kind)}°.");
            string baseName = $"TY Колонна хомут {HookAngleDegrees(kind)}°";
            string name = baseName;
            int suffix = 2;
            while (hookTypes.Any(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase)))
                name = baseName + " " + suffix++;

            if (source.Duplicate(name) is not RebarHookType compatibleHook)
                throw new InvalidOperationException($"Не удалось создать тип замка {name}.");
            compatibleHook.Style = RebarStyle.StirrupTie;
            hookTypes.Add(compatibleHook);
            state.HookTypeName = compatibleHook.Name;
            state.HookTypeCreated = true;
            return compatibleHook;
        }

        private static double TieClearance(Frame frame, ColumnTie tie, double z, RebarClashIndex index, double radiusFt, double gapFt, string host)
        {
            XYZ a = Point(frame, tie.Left, tie.Top, z), b = Point(frame, tie.Right, tie.Top, z), c = Point(frame, tie.Right, tie.Bottom, z), d = Point(frame, tie.Left, tie.Bottom, z);
            double EdgeClearance(XYZ start, XYZ end)
            {
                double contactToleranceFt = 0.5 * FeetPerMm;
                double ownHost = index.ClearanceForHost(start, end, radiusFt, host) + gapFt + contactToleranceFt;
                double otherHosts = index.Clearance(start, end, radiusFt, host);
                return Math.Min(ownHost, otherHosts);
            }
            return Math.Min(Math.Min(EdgeClearance(a, b), EdgeClearance(b, c)),
                Math.Min(EdgeClearance(c, d), EdgeClearance(d, a)));
        }

        private static List<Curve> ClosedCurves(XYZ[] corners, int startCorner)
        {
            var curves = new List<Curve>();
            for (int k = 0; k < 4; k++)
                curves.Add(Line.CreateBound(corners[(startCorner + k) % 4], corners[(startCorner + k + 1) % 4]));
            return curves;
        }

        private static List<Curve> OpenCurves(XYZ[] corners, int startCorner, double startInsetMm, double endInsetMm)
        {
            XYZ c0 = corners[startCorner % 4], c1 = corners[(startCorner + 1) % 4], c2 = corners[(startCorner + 2) % 4], c3 = corners[(startCorner + 3) % 4];
            XYZ start = c0 + (c1 - c0).Normalize() * (startInsetMm * FeetPerMm);
            XYZ end = c0 + (c3 - c0).Normalize() * (endInsetMm * FeetPerMm);
            return new List<Curve> { Line.CreateBound(start, c1), Line.CreateBound(c1, c2), Line.CreateBound(c2, c3), Line.CreateBound(c3, end) };
        }

        // ---------- геометрия и вспомогательное

        /// <summary>Точка в системе колонны: x, y — от центра сечения (ось y направлена против локальной Y, чтобы обход хомута был против часовой стрелки по нормали), z — от низа, мм.</summary>
        private static XYZ Point(Frame f, double xMm, double yMm, double zMm)
            => f.Origin + f.Bx * (xMm * FeetPerMm) - f.By * (yMm * FeetPerMm) + XYZ.BasisZ * (zMm * FeetPerMm);

        private static Frame ReadFrame(FamilyInstance column)
        {
            if (column.IsSlantedColumn) throw new InvalidOperationException("наклонные колонны не поддерживаются.");
            Transform tr = column.GetTransform();
            XYZ bx = new XYZ(tr.BasisX.X, tr.BasisX.Y, 0.0), by = new XYZ(tr.BasisY.X, tr.BasisY.Y, 0.0);
            if (bx.GetLength() < 0.5 || by.GetLength() < 0.5) throw new InvalidOperationException("колонна не вертикальная.");
            bx = bx.Normalize();
            by = by.Normalize();

            double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
            bool any = false;
            XYZ origin = tr.Origin;

            void Take(XYZ p)
            {
                XYZ v = p - origin;
                double x = v.DotProduct(bx), y = v.DotProduct(by);
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
                if (p.Z < minZ) minZ = p.Z;
                if (p.Z > maxZ) maxZ = p.Z;
                any = true;
            }

            void Visit(GeometryElement element)
            {
                foreach (GeometryObject obj in element)
                {
                    if (obj is Solid solid)
                    {
                        if (solid.Volume <= 1e-9) continue;
                        foreach (Edge edge in solid.Edges)
                            foreach (XYZ p in edge.Tessellate()) Take(p);
                    }
                    else if (obj is GeometryInstance instance) Visit(instance.GetInstanceGeometry());
                }
            }

            GeometryElement? geometry = column.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine, ComputeReferences = false });
            if (geometry != null) Visit(geometry);
            if (!any) throw new InvalidOperationException("не удалось прочитать геометрию колонны.");

            double cx = (minX + maxX) / 2.0, cy = (minY + maxY) / 2.0;
            return new Frame
            {
                Bx = bx,
                By = by,
                Origin = new XYZ(origin.X + bx.X * cx + by.X * cy, origin.Y + bx.Y * cx + by.Y * cy, minZ),
                WidthMm = (maxX - minX) * MmPerFoot,
                DepthMm = (maxY - minY) * MmPerFoot,
                HeightMm = (maxZ - minZ) * MmPerFoot
            };
        }

        private static Rebar? CreateRebar(Document doc, RebarStyle style, RebarBarType type, Element host, XYZ normal, IList<Curve> curves,
            RebarHookType? hook, RebarTerminationOrientation orientation, bool createNewShape)
            => CreateRebarWithTerminations(doc, style, type, host, normal, curves, hook, orientation, orientation, createNewShape);

        private static Rebar? CreateRebarWithTerminations(Document doc, RebarStyle style, RebarBarType type, Element host, XYZ normal,
            IList<Curve> curves, RebarHookType? hook, RebarTerminationOrientation startOrientation,
            RebarTerminationOrientation endOrientation, bool createNewShape)
        {
            #if REVIT2026_OR_GREATER
            using (var terminations = new BarTerminationsData(doc))
            {
                if (hook != null)
                {
                    terminations.HookTypeIdAtStart = hook.Id;
                    terminations.HookTypeIdAtEnd = hook.Id;
                    terminations.TerminationOrientationAtStart = startOrientation;
                    terminations.TerminationOrientationAtEnd = endOrientation;
                }
                return Rebar.CreateFromCurves(doc, style, type, host, normal, curves, terminations, true, createNewShape);
            }
#else
            return Rebar.CreateFromCurves(doc, style, type, hook, hook, host, normal, curves, startOrientation, endOrientation, true, createNewShape);
#endif
        }

        private static void Tag(Rebar rebar, string text)
        {
            Parameter? comment = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
            if (comment != null && !comment.IsReadOnly) comment.Set(text);
        }

        private static RebarBarType EnsureBarType(List<RebarBarType> types, double diameterMm, List<string> messages)
        {
            RebarBarType nearest = types.OrderBy(t => Math.Abs(t.GetModelDiameter() * MmPerFoot - diameterMm)).First();
            if (Math.Abs(nearest.GetModelDiameter() * MmPerFoot - diameterMm) <= 0.6) return nearest;

            string baseName = $"TY ⌀{diameterMm:0.#}";
            string name = baseName;
            for (int i = 2; types.Any(t => t.Name == name); i++) name = baseName + " (" + i + ")";

            var created = (RebarBarType)nearest.Duplicate(name);
            Parameter? diameter = created.get_Parameter(BuiltInParameter.REBAR_BAR_DIAMETER);
            if (diameter == null || diameter.IsReadOnly) throw new InvalidOperationException("не удалось задать диаметр у нового типа арматуры.");
            diameter.Set(diameterMm * FeetPerMm);
            types.Add(created);
            messages.Add($"Создан тип арматуры «{name}» (копия «{nearest.Name}»): в проекте не было ⌀{diameterMm:0.#} мм.");
            return created;
        }
    }
}




