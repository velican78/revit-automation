using System;
using System.Collections.Generic;

namespace RevitPlugin.FrogChairs.Core
{
    public enum ReinforcementStandard { SP63_Russia, SHNK_Uzbekistan, Global_EurocodeACI, KMK_Uzbekistan }
    public enum ChairFootSupportLevel { OnBottomRebar, OnFormworkSlabLevel }

    public class Point2D
    {
        public double X { get; }
        public double Y { get; }
        public Point2D(double x, double y) { X = x; Y = y; }
    }

    public class Point3D
    {
        public double X { get; }
        public double Y { get; }
        public double Z { get; }
        public Point3D(double x, double y, double z) { X = x; Y = y; Z = z; }
    }
    
    public class Polygon2D
    {
        public List<Point2D> Vertices { get; set; } = new();

        /// <summary>Точка внутри контура (чётно-нечётное правило); точка на границе считается внутри.</summary>
        public bool Contains(Point2D p)
        {
            int n = Vertices.Count;
            if (n < 3) return false;
            if (MinDistanceToBoundary(p) < 1e-9) return true;

            bool inside = false;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Point2D a = Vertices[i], b = Vertices[j];
                if ((a.Y > p.Y) != (b.Y > p.Y) &&
                    p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>Минимальное расстояние от точки до любой стороны замкнутого контура.</summary>
        public double MinDistanceToBoundary(Point2D p)
        {
            int n = Vertices.Count;
            if (n == 0) return double.PositiveInfinity;
            if (n == 1) return Distance(p, Vertices[0], Vertices[0]);

            double min = double.PositiveInfinity;
            for (int i = 0, j = n - 1; i < n; j = i++)
                min = Math.Min(min, Distance(p, Vertices[j], Vertices[i]));
            return min;
        }

        public void GetBoundingBox(out double minX, out double maxX, out double minY, out double maxY)
        {
            if (Vertices.Count == 0) { minX = maxX = minY = maxY = 0.0; return; }
            minX = maxX = Vertices[0].X;
            minY = maxY = Vertices[0].Y;
            foreach (var v in Vertices)
            {
                if (v.X < minX) minX = v.X;
                if (v.X > maxX) maxX = v.X;
                if (v.Y < minY) minY = v.Y;
                if (v.Y > maxY) maxY = v.Y;
            }
        }

        private static double Distance(Point2D p, Point2D a, Point2D b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double lenSq = dx * dx + dy * dy;
            double t = lenSq < 1e-12 ? 0.0 : ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq;
            t = Math.Max(0.0, Math.Min(1.0, t));
            double cx = a.X + t * dx, cy = a.Y + t * dy;
            return Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
        }
    }

    public class FrogChairParameters
    {
        public double SlabThicknessMm { get; set; }
        public double ConcreteCoverTopMm { get; set; }
        public double ConcreteCoverBottomMm { get; set; }
        public double TopMainRebarDiameterMm { get; set; }
        public double TopSecondaryRebarDiameterMm { get; set; }
        public double BottomMainRebarDiameterMm { get; set; }
        public double BottomSecondaryRebarDiameterMm { get; set; }
        public double FrogBarDiameterMm { get; set; }
        public ChairFootSupportLevel SupportLevel { get; set; }
        public double GridStepXMm { get; set; }
        public double GridStepYMm { get; set; }
        public double EdgeOffsetMm { get; set; }
        public double OpeningOffsetMm { get; set; }
        public bool UseStaggeredPattern { get; set; } = true;
    }

    public class FrogChairDimensions
    {
        public double TotalHeightMm { get; set; }
        public double TopShelfLengthMm { get; set; }
        public double FootLengthMm { get; set; }
        public double FrogBarDiameterMm { get; set; }
        public double TotalCutLengthMm { get; set; }
        public double WeightKg { get; set; }
    }

    public class FrogChairInstanceLocation
    {
        public Point3D Coordinates { get; }
        public double RotationAngle { get; }
        public FrogChairInstanceLocation(Point3D coords, double angle) { Coordinates = coords; RotationAngle = angle; }
    }

    public class FrogChairStandardConfig
    {
        public ReinforcementStandard Standard { get; set; }
        public double MinCoverMm { get; set; }
        public double DefaultGridStepMm { get; set; }
        public double MinFootLengthMm { get; set; }
        public double MinShelfLengthMm { get; set; }
        public double SafetyEdgeOffsetMm { get; set; }

        public static FrogChairStandardConfig GetConfig(ReinforcementStandard standard, double topBarDiameterMm)
        {
            if (standard == ReinforcementStandard.SHNK_Uzbekistan || standard == ReinforcementStandard.KMK_Uzbekistan)
                return new FrogChairStandardConfig { Standard = standard, MinCoverMm = 25.0, DefaultGridStepMm = 500.0, MinFootLengthMm = 200.0, MinShelfLengthMm = 220.0, SafetyEdgeOffsetMm = 250.0 };
            if (standard == ReinforcementStandard.Global_EurocodeACI)
                return new FrogChairStandardConfig { Standard = standard, MinCoverMm = 20.0, DefaultGridStepMm = Math.Min(750.0, Math.Max(500.0, topBarDiameterMm * 50.0)), MinFootLengthMm = 180.0, MinShelfLengthMm = 200.0, SafetyEdgeOffsetMm = 200.0 };
            return new FrogChairStandardConfig { Standard = ReinforcementStandard.SP63_Russia, MinCoverMm = 20.0, DefaultGridStepMm = 600.0, MinFootLengthMm = 180.0, MinShelfLengthMm = 200.0, SafetyEdgeOffsetMm = 250.0 };
        }
    }

    public class FrogChairCalculator
    {
        public FrogChairDimensions CalculateDimensions(FrogChairParameters p, ReinforcementStandard standard = ReinforcementStandard.SP63_Russia)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            if (p.SlabThicknessMm <= 0) throw new ArgumentException("Толщина перекрытия должна быть положительной.");
            if (p.FrogBarDiameterMm <= 0) throw new ArgumentException("Диаметр арматуры лягушки должен быть положительным.");
            var config = FrogChairStandardConfig.GetConfig(standard, p.TopMainRebarDiameterMm);
            if (p.ConcreteCoverTopMm < config.MinCoverMm || p.ConcreteCoverBottomMm < config.MinCoverMm)
                throw new ArgumentException("Защитный слой бетона меньше нормативного.");

            double height = p.SupportLevel == ChairFootSupportLevel.OnBottomRebar
                ? p.SlabThicknessMm - p.ConcreteCoverTopMm - p.TopMainRebarDiameterMm - p.TopSecondaryRebarDiameterMm - p.ConcreteCoverBottomMm - p.BottomMainRebarDiameterMm - p.BottomSecondaryRebarDiameterMm
                : p.SlabThicknessMm - p.ConcreteCoverTopMm - p.TopMainRebarDiameterMm - p.TopSecondaryRebarDiameterMm - p.ConcreteCoverBottomMm;

            if (height < 35.0) throw new InvalidOperationException("Высота стойки лягушки недостаточна.");
            double topShelf = Math.Max(config.MinShelfLengthMm, p.FrogBarDiameterMm * 20.0);
            double footLength = Math.Max(config.MinFootLengthMm, p.FrogBarDiameterMm * 15.0);
            double totalCutLength = topShelf + (2.0 * height) + (2.0 * footLength);
            return new FrogChairDimensions { TotalHeightMm = Math.Round(height, 1), TopShelfLengthMm = Math.Round(topShelf, 1), FootLengthMm = Math.Round(footLength, 1), FrogBarDiameterMm = p.FrogBarDiameterMm, TotalCutLengthMm = Math.Round(totalCutLength, 1), WeightKg = Math.Round((totalCutLength / 1000.0) * ((p.FrogBarDiameterMm * p.FrogBarDiameterMm) / 162.0), 3) };
        }

        public List<FrogChairInstanceLocation> GeneratePlacementPoints(FrogChairParameters p, Polygon2D slabBoundary, List<Polygon2D>? openings, double bottomElevationZ = 0.0, ReinforcementStandard standard = ReinforcementStandard.SP63_Russia)
        {
            var resultPoints = new List<FrogChairInstanceLocation>();
            if (p == null) throw new ArgumentNullException(nameof(p));
            if (slabBoundary == null || slabBoundary.Vertices.Count < 3) return resultPoints;
            var config = FrogChairStandardConfig.GetConfig(standard, p.TopMainRebarDiameterMm);
            double stepX = (p.GridStepXMm > 0.0) ? p.GridStepXMm : config.DefaultGridStepMm;
            double stepY = (p.GridStepYMm > 0.0) ? p.GridStepYMm : config.DefaultGridStepMm;
            double edgeOffset = Math.Max(p.EdgeOffsetMm, config.SafetyEdgeOffsetMm);
            double openingOffset = Math.Max(p.OpeningOffsetMm, config.SafetyEdgeOffsetMm);
            double zPlacement = p.SupportLevel == ChairFootSupportLevel.OnBottomRebar
                ? bottomElevationZ + p.ConcreteCoverBottomMm + p.BottomMainRebarDiameterMm + p.BottomSecondaryRebarDiameterMm
                : bottomElevationZ + p.ConcreteCoverBottomMm;

            slabBoundary.GetBoundingBox(out double minX, out double maxX, out double minY, out double maxY);

            for (int rowIndex = 0; ; rowIndex++)
            {
                double y = minY + edgeOffset + rowIndex * stepY;
                if (y > maxY - edgeOffset) break;

                double xOffset = (p.UseStaggeredPattern && (rowIndex % 2 == 1)) ? (stepX * 0.5) : 0.0;
                for (int colIndex = 0; ; colIndex++)
                {
                    double x = minX + edgeOffset + xOffset + colIndex * stepX;
                    if (x > maxX - edgeOffset) break;
                    var testPoint = new Point2D(x, y);
                    if (!slabBoundary.Contains(testPoint)) continue;
                    if (slabBoundary.MinDistanceToBoundary(testPoint) < edgeOffset) continue;
                    bool isInsideOrNearOpening = false;
                    if (openings != null && openings.Count > 0)
                    {
                        foreach (var opening in openings)
                        {
                            if (opening.Vertices == null || opening.Vertices.Count < 3) continue;
                            if (opening.Contains(testPoint) || opening.MinDistanceToBoundary(testPoint) < openingOffset)
                            { isInsideOrNearOpening = true; break; }
                        }
                    }
                    if (isInsideOrNearOpening) continue;
                    double rotationAngle = (p.UseStaggeredPattern && (rowIndex % 2 == 1)) ? 90.0 : 0.0;
                    resultPoints.Add(new FrogChairInstanceLocation(new Point3D(x, y, zPlacement), rotationAngle));
                }
            }
            return resultPoints;
        }
    }
}