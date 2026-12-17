#if NET462
namespace System.Linq
{
    using System.Collections.Generic;

    internal static class Net462LinqPolyfills
    {
        public static HashSet<TSource> ToHashSet<TSource>(this IEnumerable<TSource> source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            return new HashSet<TSource>(source);
        }

        public static HashSet<TSource> ToHashSet<TSource>(this IEnumerable<TSource> source, IEqualityComparer<TSource> comparer)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            return new HashSet<TSource>(source, comparer);
        }

        public static IEnumerable<TSource> Append<TSource>(this IEnumerable<TSource> source, TSource element)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            foreach (TSource item in source)
                yield return item;
            yield return element;
        }
    }
}
#endif

#if NETFRAMEWORK
namespace System
{
    internal static class NetFrameworkStringPolyfills
    {
        public static bool Contains(this string? source, string value, StringComparison comparisonType)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (value == null) throw new ArgumentNullException(nameof(value));
            return source.IndexOf(value, comparisonType) >= 0;
        }
    }
}
#endif

namespace RevitPlugin.UI.Infrastructure
{
    using System;
    using System.Diagnostics;
    using Autodesk.Revit.DB;
    using Autodesk.Revit.DB.Structure;
    using Autodesk.Revit.UI;

    internal static class RevitApiCompatExtensions
    {
        public static long GetIdValue(this ElementId id)
        {
            if (id == null) return -1L;
#if REVIT2024_OR_GREATER
            return id.Value;
#else
            return id.IntegerValue;
#endif
        }

        public static IntPtr GetMainWindowHandle(this UIApplication uiapp)
        {
#if REVIT2019_OR_GREATER
            return uiapp.MainWindowHandle;
#else
            return Process.GetCurrentProcess().MainWindowHandle;
#endif
        }

        public static double GetModelDiameter(this RebarBarType barType)
        {
#if REVIT2022_OR_GREATER
            return barType.BarModelDiameter;
#else
            return barType.BarDiameter;
#endif
        }
    }
}
namespace RevitPlugin.UI.Infrastructure
{
    using Autodesk.Revit.DB;
    internal static class RevitIdFactory
    {
        public static ElementId FromLong(long id)
        {
#if REVIT2024_OR_GREATER
            return new ElementId(id);
#else
            return new ElementId(unchecked((int)id));
#endif
        }
    }
}




