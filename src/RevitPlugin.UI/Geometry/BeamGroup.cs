using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitPlugin.BeamReinforcement.Core;

namespace RevitPlugin.UI.Geometry
{
    /// <summary>Группа одинаковых балок (тип, этаж и размеры сечения совпадают): настройки армирования общие для группы.</summary>
    public class BeamGroup
    {
        public string TypeName { get; set; } = "";
        public string LevelName { get; set; } = "";
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public string SizeSource { get; set; } = "";
        public List<double> LengthsMm { get; } = new List<double>();
        /// <summary>Балки группы в модели (только если группа построена из элементов Revit).</summary>
        public List<FamilyInstance> Beams { get; } = new List<FamilyInstance>();
        /// <summary>Опоры (колонны) каждой балки группы, параллельно Beams и LengthsMm; пусто для условной балки.</summary>
        public List<IReadOnlyList<SupportZone>> Supports { get; } = new List<IReadOnlyList<SupportZone>>();
        public int Count => LengthsMm.Count;
        public double RepresentativeLengthMm => LengthsMm.Count > 0 ? LengthsMm[0] : 0.0;
        public double TotalLengthMm => LengthsMm.Sum();

        public string Title => $"{TypeName}{(LevelName.Length > 0 ? " — " + LevelName : "")}: {Count} шт., {TotalLengthMm / 1000.0:0.#} м";

        public static List<BeamGroup> Build(IEnumerable<BeamReader.BeamInfo> infos)
        {
            var groups = new Dictionary<string, BeamGroup>();
            foreach (BeamReader.BeamInfo info in infos) Add(groups, info, null, null);
            return Finish(groups);
        }

        /// <summary>Группы из балок модели: балки сохраняются в группе, чтобы можно было создать в них арматуру.</summary>
        public static List<BeamGroup> BuildFromBeams(IEnumerable<FamilyInstance> beams)
        {
            var groups = new Dictionary<string, BeamGroup>();
            List<FamilyInstance> list = beams.ToList();
            Dictionary<string, List<SupportZone>> supports = new Dictionary<string, List<SupportZone>>();
            try
            {
                if (list.Count > 0) supports = BeamRebarCreator.SupportsOf(list[0].Document, list);
            }
            catch (Exception) { /* опоры не определились — расчёт хомутов без колонн (только торцы) */ }
            foreach (FamilyInstance beam in list)
            {
                supports.TryGetValue(beam.Id.ToString() ?? "", out List<SupportZone>? found);
                Add(groups, BeamReader.Read(beam), beam, found);
            }
            return Finish(groups);
        }

        private static void Add(Dictionary<string, BeamGroup> groups, BeamReader.BeamInfo info, FamilyInstance? beam, List<SupportZone>? supports)
        {
            string key = $"{info.Name}|{info.LevelName}|{Math.Round(info.WidthMm)}|{Math.Round(info.HeightMm)}";
            if (!groups.TryGetValue(key, out BeamGroup? group))
            {
                group = new BeamGroup
                {
                    TypeName = info.Name,
                    LevelName = info.LevelName,
                    WidthMm = info.WidthMm,
                    HeightMm = info.HeightMm,
                    SizeSource = info.SizeSource
                };
                groups[key] = group;
            }
            if (info.LengthMm > 0.0)
            {
                group.LengthsMm.Add(info.LengthMm);
                if (beam != null)
                {
                    group.Beams.Add(beam);
                    group.Supports.Add(supports ?? new List<SupportZone>());
                }
            }
        }

        private static List<BeamGroup> Finish(Dictionary<string, BeamGroup> groups)
            => groups.Values.Where(g => g.Count > 0).OrderBy(g => g.LevelName).ThenBy(g => g.TypeName).ToList();
    }
}
