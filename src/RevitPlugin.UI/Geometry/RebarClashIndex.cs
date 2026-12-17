using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace RevitPlugin.UI.Geometry
{
    /// <summary>Оси уже существующей арматуры модели (отрезки с радиусом): проверка, не заденет ли новый стержень чужую арматуру.</summary>
    public sealed class RebarClashIndex
    {
        private const double FeetPerMm = 1.0 / 304.8;

        private sealed class Seg
        {
            public XYZ A { get; set; } = XYZ.Zero;
            public XYZ B { get; set; } = XYZ.Zero;
            public double RadiusFt { get; set; }
            public string Host { get; set; } = "";
        }

        private readonly List<Seg> _segments = new List<Seg>();

        /// <summary>Загружает оси арматуры проекта, кроме хомутов «TY: …хомут» (их много, а с продольными стержнями они не конфликтуют).</summary>
        public void LoadExisting(Document doc)
        {
            foreach (Rebar rebar in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                try
                {
                    if (!rebar.IsValidObject) continue;
                    string? comment = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString();
                    if (comment != null && comment.StartsWith("TY:", StringComparison.Ordinal) && comment.Contains("хомут")) continue;

                    double radius = 12.5 * FeetPerMm;
                    Parameter? diameter = rebar.get_Parameter(BuiltInParameter.REBAR_BAR_DIAMETER);
                    if (diameter != null && diameter.AsDouble() > 0.0) radius = diameter.AsDouble() / 2.0;
                    string host = rebar.GetHostId().ToString() ?? "";

                    foreach (Curve curve in rebar.GetCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, 0))
                    {
                        IList<XYZ> points = curve.Tessellate();
                        for (int i = 0; i + 1 < points.Count; i++)
                            _segments.Add(new Seg { A = points[i], B = points[i + 1], RadiusFt = radius, Host = host });
                    }
                }
                catch (Exception) { /* стержень, оси которого прочитать нельзя, пропускается */ }
            }
        }

        public void Add(XYZ a, XYZ b, double radiusFt, string host)
            => _segments.Add(new Seg { A = a, B = b, RadiusFt = radiusFt, Host = host });

        /// <summary>Наименьший просвет (футы) между отрезком a–b радиусом r и арматурой другого хозяина; double.MaxValue — рядом ничего нет.</summary>
        public double Clearance(XYZ a, XYZ b, double radiusFt, string host)
            => Clearance(a, b, radiusFt, host, includeSameHost: false);

        public double ClearanceIncludingHost(XYZ a, XYZ b, double radiusFt, string host)
            => Clearance(a, b, radiusFt, host, includeSameHost: true);

        public double ClearanceForHost(XYZ a, XYZ b, double radiusFt, string host)
            => Clearance(a, b, radiusFt, host, includeSameHost: true, onlySameHost: true);

        private double Clearance(XYZ a, XYZ b, double radiusFt, string host, bool includeSameHost, bool onlySameHost = false)
        {
            double minX = Math.Min(a.X, b.X) - 1.0, maxX = Math.Max(a.X, b.X) + 1.0;
            double minY = Math.Min(a.Y, b.Y) - 1.0, maxY = Math.Max(a.Y, b.Y) + 1.0;
            double minZ = Math.Min(a.Z, b.Z) - 1.0, maxZ = Math.Max(a.Z, b.Z) + 1.0;
            double best = double.MaxValue;
            foreach (Seg seg in _segments)
            {
                if (onlySameHost && seg.Host != host) continue;
                if (!includeSameHost && seg.Host == host) continue;
                if (Math.Max(seg.A.X, seg.B.X) < minX || Math.Min(seg.A.X, seg.B.X) > maxX) continue;
                if (Math.Max(seg.A.Y, seg.B.Y) < minY || Math.Min(seg.A.Y, seg.B.Y) > maxY) continue;
                if (Math.Max(seg.A.Z, seg.B.Z) < minZ || Math.Min(seg.A.Z, seg.B.Z) > maxZ) continue;
                double clear = SegmentDistance(a, b, seg.A, seg.B) - radiusFt - seg.RadiusFt;
                if (clear < best) best = clear;
            }
            return best;
        }

        public static double SegmentDistance(XYZ p1, XYZ q1, XYZ p2, XYZ q2)
        {
            XYZ d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
            double a = d1.DotProduct(d1), e = d2.DotProduct(d2), f = d2.DotProduct(r);
            double s, t;
            const double eps = 1e-12;
            if (a <= eps && e <= eps) return (p1 - p2).GetLength();
            if (a <= eps) { s = 0.0; t = Math.Min(1.0, Math.Max(0.0, f / e)); }
            else
            {
                double c = d1.DotProduct(r);
                if (e <= eps) { t = 0.0; s = Math.Min(1.0, Math.Max(0.0, -c / a)); }
                else
                {
                    double b = d1.DotProduct(d2), denom = a * e - b * b;
                    s = denom > eps ? Math.Min(1.0, Math.Max(0.0, (b * f - c * e) / denom)) : 0.0;
                    t = (b * s + f) / e;
                    if (t < 0.0) { t = 0.0; s = Math.Min(1.0, Math.Max(0.0, -c / a)); }
                    else if (t > 1.0) { t = 1.0; s = Math.Min(1.0, Math.Max(0.0, (b - c) / a)); }
                }
            }
            return ((p1 + d1 * s) - (p2 + d2 * t)).GetLength();
        }
    }
}
