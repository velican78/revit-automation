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
    /// Создаёт в балках модели продольные стержни и хомуты по плану (BeamRebarPlan).
    /// Положение берётся из геометрии балки: ось вдоль балки, ширина по горизонтали, высота вверх от нижней грани.
    /// Горизонтальные прямые балки; наклонные и криволинейные пропускаются с сообщением.
    /// Хомут строится как замкнутый контур из четырёх линий (RebarStyle.Standard) — этим способом создаёт хомуты рабочий плагин AutoRebar.
    /// Замки пробуются отдельно (RebarStyle.StirrupTie + тип отгиба); если Revit их не принимает, хомуты создаются без замков.
    /// </summary>
    public static class BeamRebarCreator
    {
        private const double FeetPerMm = 1.0 / 304.8;
        private const double MmPerFoot = 304.8;
        private const double SizeToleranceMm = 10.0;
        private const double DiameterToleranceMm = 0.6;

        public class Result
        {
            public int Beams { get; set; }
            public int Rebars { get; set; }
            public List<string> Messages { get; } = new List<string>();
        }

        private class Frame
        {
            public XYZ Origin { get; set; } = XYZ.Zero;
            public XYZ Dir { get; set; } = XYZ.BasisX;
            public XYZ Left { get; set; } = XYZ.BasisY;
            public double LengthMm { get; set; }
            public double WidthMm { get; set; }
            public double HeightMm { get; set; }
        }

        /// <summary>Состояние одного запуска: типы арматуры, замки и накопленные ошибки.</summary>
        private class Run
        {
            public Dictionary<double, RebarBarType> BarTypes { get; } = new Dictionary<double, RebarBarType>();
            public List<RebarHookType> HookTypes { get; set; } = new List<RebarHookType>();
            /// <summary>Способ создания замков: 0 — замкнутый контур, 1 — разомкнутый контур с замками на концах, 2 — замки отключены (не получилось).</summary>
            public int HookStage { get; set; }
            public string HookName { get; set; } = "";
            public bool SkipJunctions { get; set; }
            public double AnchorCapMm { get; set; }
            public double StirrupDiameterMm { get; set; }
            public int ColumnEnds { get; set; }
            public int Jogs { get; set; }
            public int UnresolvedClashes { get; set; }
            public bool BendChecked { get; set; }
            public bool ExistingLoaded { get; set; }
            public List<Seg> Segments { get; } = new List<Seg>();
            public List<FamilyInstance>? Columns { get; set; }
            public int SkippedStirrups { get; set; }
            public List<FamilyInstance>? Framing { get; set; }
            public Dictionary<string, Frame?> Frames { get; } = new Dictionary<string, Frame?>();
            public List<string> HookErrors { get; } = new List<string>();
            public HashSet<HookKind> MissingHooks { get; } = new HashSet<HookKind>();
            public int LongitudinalFailed { get; set; }
            public int StirrupsFailed { get; set; }
            public string FirstLongitudinalError { get; set; } = "";
            public string FirstStirrupError { get; set; } = "";
            public int HookedStirrups { get; set; }
            public int Deleted { get; set; }
            public List<string> Created { get; } = new List<string>();
        }

        /// <summary>Вызывать из контекста Revit API (ExternalEvent). Одна транзакция на все балки.</summary>
        /// <param name="replaceExisting">Удалить арматуру, уже размещённую в этих балках (иначе новая создаётся поверх старой и получаются дубли и пересечения).</param>
        /// <param name="anchorCapMm">На сколько заводить продольные стержни в колонну, мм: до дальней грани колонны за вычетом защитного слоя, но не больше этого значения; 0 — не заводить.</param>
        /// <param name="skipJunctions">Не ставить хомуты там, где балка пересекает другую (одной из двух; остаются хомуты более высокой балки).</param>
        /// <param name="diametersMm">Все диаметры, которые понадобятся: недостающие типы арматуры создаются копированием ближайшего.</param>
        public static Result Create(Document doc, IReadOnlyList<FamilyInstance> beams, Func<double, double, double, IReadOnlyList<SupportZone>, double, BeamRebarPlan> planFor, bool hooksOutward, IEnumerable<double> diametersMm, bool replaceExisting, bool skipJunctions, double anchorCapMm, double stirrupDiameterMm)
        {
            var result = new Result();
            var run = new Run { SkipJunctions = skipJunctions, AnchorCapMm = anchorCapMm, StirrupDiameterMm = stirrupDiameterMm };
            List<RebarBarType> barTypes = new FilteredElementCollector(doc).OfClass(typeof(RebarBarType)).Cast<RebarBarType>().ToList();
            run.HookTypes = new FilteredElementCollector(doc).OfClass(typeof(RebarHookType)).Cast<RebarHookType>().ToList();
            if (barTypes.Count == 0)
            {
                result.Messages.Add("В проекте нет ни одного типа арматурных стержней: загрузите хотя бы один (Конструкции → Арматура → Типы).");
                return result;
            }

            using (var transaction = new Transaction(doc, "TY: армирование балок"))
            {
                transaction.Start();

                foreach (double d in diametersMm.Where(x => x > 0.0).Select(x => Math.Round(x, 1)).Distinct())
                {
                    try
                    {
                        run.BarTypes[d] = EnsureBarType(barTypes, d, result.Messages);
                    }
                    catch (Exception ex)
                    {
                        result.Messages.Add($"Тип арматуры ⌀{d:0.#}: {ex.Message}");
                    }
                }

                if (replaceExisting)
                {
                    var hosts = new HashSet<string>(beams.Select(b => b.Id.ToString() ?? ""));
                    var old = new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>()
                        .Where(r => hosts.Contains(r.GetHostId().ToString() ?? ""))
                        .Select(r => r.Id)
                        .ToList();
                    if (old.Count > 0)
                    {
                        doc.Delete(old);
                        run.Deleted = old.Count;
                    }
                }

                List<List<FamilyInstance>> chains = BuildChains(beams);
                int chained = chains.Count(chain => chain.Count > 1);
                if (chained > 0)
                    result.Messages.Add($"Неразрывные балки: цепочек {chained} (балки на одной оси с одним сечением армируются как одна): стержни проходят через узлы, стыки — только в пролёте.");
                foreach (List<FamilyInstance> chain in chains)
                {
                    try
                    {
                        int count = CreateForBeam(doc, chain, planFor, run, hooksOutward, result.Messages);
                        result.Beams += chain.Count;
                        result.Rebars += count;
                    }
                    catch (Exception ex)
                    {
                        result.Messages.Add($"Балка {chain[0].Id}: {ex.Message}");
                    }
                }
                transaction.Commit();
            }

            if (run.LongitudinalFailed > 0)
                result.Messages.Add($"Не создано продольных стержней: {run.LongitudinalFailed}. Причина Revit: {run.FirstLongitudinalError}");
            if (run.StirrupsFailed > 0)
                result.Messages.Add($"Не создано хомутов: {run.StirrupsFailed}. Причина Revit: {run.FirstStirrupError}");
            if (run.HookedStirrups > 0)
                result.Messages.Add($"Хомутов с замками: {run.HookedStirrups}.");
            if (run.HookStage >= HookAttempts.Length && run.HookErrors.Count > 0)
                result.Messages.Add($"Замки Revit не принял, хомуты созданы без замков (как в AutoRebar). Тип замка: «{run.HookName}». " + string.Join(" ", run.HookErrors));
            if (run.Jogs > 0)
                result.Messages.Add($"Отгибов стержней в узлах: {run.Jogs} (только там, где стержень иначе пересёкся бы с существующей арматурой).");
            if (run.UnresolvedClashes > 0)
                result.Messages.Add($"Не удалось развести без пересечения (нужен отгиб больше 4 шагов): {run.UnresolvedClashes} участков стержней.");
            if (run.ColumnEnds > 0)
                result.Messages.Add($"Продольные стержни заведены в колонны: концов балок {run.ColumnEnds}.");
            if (run.SkippedStirrups > 0)
                result.Messages.Add($"Хомутов пропущено в узлах пересечения балок: {run.SkippedStirrups} (чтобы они не проходили сквозь продольные стержни пересекающей балки).");
            if (run.Deleted > 0)
                result.Messages.Insert(0, $"Удалена прежняя арматура в этих балках: {run.Deleted} шт.");
            foreach (HookKind kind in run.MissingHooks)
                result.Messages.Add($"Не найден тип отгиба {HookTag(kind)}° в проекте: хомуты созданы без замков.");
            result.Messages.AddRange(run.Created);
            return result;
        }

        /// <summary>
        /// Балки на одной оси с одним сечением и одним уровнем, идущие одна за другой через колонну, образуют цепочку:
        /// армируются как одна неразрывная балка (стержни проходят через узел, стыки — только в пролёте).
        /// </summary>
        private static List<List<FamilyInstance>> BuildChains(IEnumerable<FamilyInstance> beams)
        {
            List<FamilyInstance> list = beams.ToList();
            var frames = new Dictionary<ElementId, Frame>();
            foreach (FamilyInstance beam in list)
            {
                try { frames[beam.Id] = ReadFrame(beam); }
                catch (Exception) { }
            }

            var next = new Dictionary<ElementId, FamilyInstance>();
            var hasPrevious = new HashSet<ElementId>();
            foreach (FamilyInstance a in list)
            {
                if (!frames.TryGetValue(a.Id, out Frame? fa)) continue;
                FamilyInstance? best = null;
                double bestGap = double.MaxValue;
                foreach (FamilyInstance b in list)
                {
                    if (b.Id == a.Id || hasPrevious.Contains(b.Id) || !frames.TryGetValue(b.Id, out Frame? fb)) continue;
                    if (fa.Dir.DotProduct(fb.Dir) < 0.9998) continue;
                    if (Math.Abs(fa.WidthMm - fb.WidthMm) > 1.0 || Math.Abs(fa.HeightMm - fb.HeightMm) > 1.0) continue;
                    if (Math.Abs(fa.Origin.Z - fb.Origin.Z) > 3.0 * FeetPerMm) continue;
                    XYZ delta = fb.Origin - fa.Origin;
                    double along = delta.DotProduct(fa.Dir);
                    if ((delta - fa.Dir * along).GetLength() > 15.0 * FeetPerMm) continue;
                    double gapMm = along / FeetPerMm - fa.LengthMm;
                    if (gapMm < -100.0 || gapMm > 1200.0) continue;
                    if (gapMm < bestGap)
                    {
                        bestGap = gapMm;
                        best = b;
                    }
                }
                if (best != null)
                {
                    next[a.Id] = best;
                    hasPrevious.Add(best.Id);
                }
            }

            var chains = new List<List<FamilyInstance>>();
            var used = new HashSet<ElementId>();
            foreach (FamilyInstance start in list)
            {
                if (hasPrevious.Contains(start.Id)) continue;
                var chain = new List<FamilyInstance> { start };
                used.Add(start.Id);
                FamilyInstance current = start;
                while (next.TryGetValue(current.Id, out FamilyInstance? following) && used.Add(following.Id))
                {
                    chain.Add(following);
                    current = following;
                }
                chains.Add(chain);
            }
            foreach (FamilyInstance rest in list)
                if (!used.Contains(rest.Id)) chains.Add(new List<FamilyInstance> { rest });
            return chains;
        }

        private static int CreateForBeam(Document doc, IReadOnlyList<FamilyInstance> chain, Func<double, double, double, IReadOnlyList<SupportZone>, double, BeamRebarPlan> planFor, Run run, bool hooksOutward, List<string> messages)
        {
            FamilyInstance beam = chain[0];
            Frame frame = ReadFrame(beam);
            // цепочка балок на одной оси с одним сечением обрабатывается как одна неразрывная балка
            var hostSpans = new List<(double To, FamilyInstance Beam)> { (frame.LengthMm, beam) };
            if (chain.Count > 1)
            {
                hostSpans.Clear();
                double chainEnd = frame.LengthMm;
                foreach (FamilyInstance member in chain)
                {
                    Frame memberFrame = ReadFrame(member);
                    double memberFrom = (memberFrame.Origin - frame.Origin).DotProduct(frame.Dir) / FeetPerMm;
                    hostSpans.Add((memberFrom + memberFrame.LengthMm, member));
                    chainEnd = Math.Max(chainEnd, memberFrom + memberFrame.LengthMm);
                }
                frame.LengthMm = chainEnd;
            }
            // арматура привязывается к той балке цепочки, над которой она проходит
            FamilyInstance HostAt(double position)
            {
                foreach (var hostSpan in hostSpans)
                    if (position <= hostSpan.To) return hostSpan.Beam;
                return hostSpans[hostSpans.Count - 1].Beam;
            }
            // Продольные стержни заводятся в колонны на концах балки (если там колонна)
            ColumnEnds ends = ColumnExtensions(doc, beam, frame, run);
            List<SupportZone> supports = FindSupports(doc, frame, run);
            // внутренний диаметр гиба хомута из типа арматуры: по нему угловые стержни ложатся в дугу гиба
            double bendMm = 0.0;
            if (run.BarTypes.TryGetValue(Math.Round(run.StirrupDiameterMm, 1), out RebarBarType? stirrupType))
                bendMm = Math.Max(stirrupType.StirrupTieBendDiameter, stirrupType.StandardBendDiameter) * MmPerFoot;
            if (bendMm > 0.0 && !run.BendChecked)
            {
                run.BendChecked = true;
                double minMm = 2.5 * run.StirrupDiameterMm;   // гладкая арматура ⌀ < 20: 2,5d; для периодической СП 63 п. 10.3.33 — 5d
                run.Created.Add($"Диаметр гиба хомута в типе арматуры: {bendMm:0.#} мм (по СП 63 п. 10.3.33 для периодической арматуры ⌀ < 20 мм не менее 5d = {5.0 * run.StirrupDiameterMm:0.#} мм, для гладкой 2,5d = {minMm:0.#} мм).");
            }
            BeamRebarPlan plan = planFor(frame.LengthMm, ends.Start, ends.End, supports, bendMm);
            List<(double From, double To)> midJogs = MidJogZones(doc, beam, frame, run);
            LoadExisting(doc, run);
            string hostKey = beam.Id.ToString() ?? "";
            var midOffsets = new Dictionary<PlannedBar, List<(double From, double To, double Offset)>>();
            if (ends.Start > 0.0) run.ColumnEnds++;
            if (ends.End > 0.0) run.ColumnEnds++;

            // Обход: у каждого стержня в колонне или в месте пересечения с другой балкой ищется наименьшее смещение, при котором он не задевает
            // реальную арматуру в модели (балки, созданные раньше, и колонны). Нет пересечения — отгиба нет.
            // Стержень изгибается в одной плоскости: сначала пробуется обход в плане (внутрь сечения, на один диаметр), и только если
            // он не снимает пересечения — обход по высоте (верхние вниз, нижние вверх, на один диаметр, затем 1,5).
            var verticalMode = new Dictionary<PlannedBar, bool>();
            foreach (PlannedBar bar in plan.Bars)
            {
                double inward = bar.X < plan.WidthMm / 2.0 ? 1.0 : -1.0;
                bool central = Math.Abs(bar.X - plan.WidthMm / 2.0) < bar.DiameterMm;
                double toward = bar.Y > plan.HeightMm / 2.0 ? -1.0 : 1.0;
                bool centralVertical = Math.Abs(bar.Y - plan.HeightMm / 2.0) < bar.DiameterMm;
                double barEnd = plan.EndCoverMm - plan.StartExtensionMm + bar.Pieces[bar.Pieces.Count - 1].EndMm;

                var zones = new List<(double From, double To, int Kind)>();
                if (plan.StartExtensionMm > 0.0) zones.Add((plan.EndCoverMm - plan.StartExtensionMm, 0.0, 0));
                if (plan.EndExtensionMm > 0.0) zones.Add((plan.LengthMm, barEnd, 1));
                foreach (var zone in midJogs) zones.Add((zone.From, zone.To, 2));

                double[] Evaluate(bool vertical, out int unresolved)
                {
                    var offsets = new double[zones.Count];
                    unresolved = 0;
                    for (int i = 0; i < zones.Count; i++)
                    {
                        offsets[i] = ChooseOffset(frame, plan, run, hostKey, bar.X, bar.Y, bar.DiameterMm, zones[i].From, zones[i].To,
                            vertical, vertical ? toward : inward, vertical ? centralVertical : central, out bool resolved);
                        if (!resolved) unresolved++;
                    }
                    return offsets;
                }

                double[] chosen = Evaluate(false, out int lateralBad);
                bool useVertical = false;
                int bad = lateralBad;
                if (lateralBad > 0)
                {
                    double[] byHeight = Evaluate(true, out int verticalBad);
                    if (verticalBad < lateralBad)
                    {
                        chosen = byHeight;
                        useVertical = true;
                        bad = verticalBad;
                    }
                }
                run.UnresolvedClashes += bad;
                verticalMode[bar] = useVertical;

                var list = new List<(double From, double To, double Offset)>();
                for (int i = 0; i < zones.Count; i++)
                {
                    if (chosen[i] == 0.0) continue;
                    run.Jogs++;
                    if (zones[i].Kind == 0) bar.StartJogMm = chosen[i];
                    else if (zones[i].Kind == 1) bar.EndJogMm = chosen[i];
                    else list.Add((zones[i].From, zones[i].To, chosen[i]));
                }
                midOffsets[bar] = list;
            }

            // Сечение в модели может быть ниже расчётного, если верх балки вырезан плитой: низ балки при этом верный.
            if (Math.Abs(frame.WidthMm - plan.WidthMm) > SizeToleranceMm)
                messages.Add($"Балка {beam.Id}: ширина в модели {frame.WidthMm:0} мм, в расчёте {plan.WidthMm:0} мм — проверьте положение арматуры.");
            if (frame.HeightMm > plan.HeightMm + SizeToleranceMm)
                messages.Add($"Балка {beam.Id}: высота в модели {frame.HeightMm:0} мм больше расчётной {plan.HeightMm:0} мм — проверьте положение арматуры.");
            else if (frame.HeightMm < plan.HeightMm - SizeToleranceMm)
                messages.Add($"Балка {beam.Id}: тело балки в модели {frame.HeightMm:0} мм, расчётная высота {plan.HeightMm:0} мм (верх, вероятно, занят плитой после соединения геометрии). Верхние стержни окажутся вне тела балки — Revit покажет предупреждения «Арматура располагается полностью вне основы», на расчёт они не влияют.");

            foreach (string warning in plan.Warnings) messages.Add($"Балка {beam.Id}: {warning}");

            int count = 0;
            bool lapOffsetDropped = false;

            foreach (PlannedBar bar in plan.Bars)
            {
                if (!run.BarTypes.TryGetValue(Math.Round(bar.DiameterMm, 1), out RebarBarType? type)) { run.LongitudinalFailed += bar.Pieces.Count; continue; }
                for (int p = 0; p < bar.Pieces.Count; p++)
                {
                    PlannedPiece piece = bar.Pieces[p];
                    try
                    {
                        double sA = plan.EndCoverMm - plan.StartExtensionMm + piece.StartMm;
                        double sB = plan.EndCoverMm - plan.StartExtensionMm + piece.EndMm;
                        var spans = new List<OffsetSpan>();
                        var lateral = new List<OffsetSpan>();
                        List<OffsetSpan> jogSpans = verticalMode[bar] ? spans : lateral;
                        if (piece.LapOffsetMm != 0.0)
                        {
                            if (piece.LapStartMm > 0.0) spans.Add(new OffsetSpan(sA, sA + piece.LapStartMm, piece.LapOffsetMm, false, true));
                            if (piece.LapEndMm > 0.0) spans.Add(new OffsetSpan(sB - piece.LapEndMm, sB, piece.LapOffsetMm, true, false));
                        }
                        if (p == 0 && bar.StartJogMm != 0.0) jogSpans.Add(new OffsetSpan(sA, 0.0, bar.StartJogMm, false, true));
                        if (p == bar.Pieces.Count - 1 && bar.EndJogMm != 0.0) jogSpans.Add(new OffsetSpan(plan.LengthMm, sB, bar.EndJogMm, true, false));
                        foreach (var mid in midOffsets[bar]) jogSpans.Add(new OffsetSpan(mid.From, mid.To, mid.Offset, true, true));
                        List<Curve> curves = ProfileCurves(frame, plan, bar.X, bar.Y, sA, sB, spans, lateral, out bool bentVertical, out bool bentLateral);
                        if (bentVertical && bentLateral)
                        {
                            // стержень не может быть изогнут и по высоте, и в плане в одной плоскости: обход важнее, смещение стыка по высоте отбрасывается
                            curves = ProfileCurves(frame, plan, bar.X, bar.Y, sA, sB, new List<OffsetSpan>(), lateral, out bentVertical, out bentLateral);
                            lapOffsetDropped = true;
                        }
                        Rebar? rebar = CreateRebar(doc, RebarStyle.Standard, type, HostAt((sA + sB) / 2.0), bentVertical && !bentLateral ? frame.Left : XYZ.BasisZ, curves, null, RebarTerminationOrientation.Left);
                        if (rebar == null) throw new InvalidOperationException("Revit вернул пустой результат.");
                        Tag(rebar, "TY: продольная");
                        double radiusFt = bar.DiameterMm / 2.0 * FeetPerMm;
                        foreach (Curve c in curves)
                            run.Segments.Add(new Seg { A = c.GetEndPoint(0), B = c.GetEndPoint(1), RadiusFt = radiusFt, Host = hostKey });
                        count++;
                    }
                    catch (Exception ex)
                    {
                        run.LongitudinalFailed++;
                        if (run.FirstLongitudinalError.Length == 0) run.FirstLongitudinalError = ex.Message;
                    }
                }
            }

            if (lapOffsetDropped)
                messages.Add($"Балка {beam.Id}: у части стержней обход колонны (в плане) и смещение стыка по высоте не помещаются в одной плоскости — смещение стыка по высоте не выполнено.");

            List<(double From, double To)> skipZones = run.SkipJunctions ? JunctionZones(doc, beam, frame, run) : new List<(double, double)>();
            var hookCache = new Dictionary<HookKind, RebarHookType?>();
            RebarTerminationOrientation orientation = hooksOutward ? RebarTerminationOrientation.Right : RebarTerminationOrientation.Left;
            foreach (PlannedStirrup stirrup in plan.Stirrups)
            {
                if (!run.BarTypes.TryGetValue(Math.Round(stirrup.DiameterMm, 1), out RebarBarType? type)) { run.StirrupsFailed++; continue; }
                if (skipZones.Any(z => stirrup.PositionMm >= z.From && stirrup.PositionMm <= z.To)) { run.SkippedStirrups++; continue; }
                if (!hookCache.TryGetValue(stirrup.Kind, out RebarHookType? hook))
                {
                    hook = EnsureStirrupHookType(run, stirrup.Kind);
                    hookCache[stirrup.Kind] = hook;
                    if (hook == null) run.MissingHooks.Add(stirrup.Kind);
                }

                // углы по порядку: верх-лево, верх-право, низ-право, низ-лево; обход начинается с угла замка
                XYZ[] corners =
                {
                    Point(frame, stirrup.PositionMm, stirrup.Left, stirrup.Top, plan.WidthMm),
                    Point(frame, stirrup.PositionMm, stirrup.Right, stirrup.Top, plan.WidthMm),
                    Point(frame, stirrup.PositionMm, stirrup.Right, stirrup.Bottom, plan.WidthMm),
                    Point(frame, stirrup.PositionMm, stirrup.Left, stirrup.Bottom, plan.WidthMm)
                };

                try
                {
                    Rebar? rebar = null;

                    // 1) с замками: сначала замкнутый контур, затем разомкнутый (каждая попытка в своей подтранзакции)
                    if (hook != null && run.HookStage < HookAttempts.Length)
                        rebar = CreateHookedStirrup(doc, run, type, HostAt(stirrup.PositionMm), frame, corners, stirrup.Corner, stirrup.StartInsetMm, stirrup.EndInsetMm, hook, orientation);
                    if (rebar != null) Tag(rebar, $"TY: хомут, петля {stirrup.LoopNumber}");

                    // 2) проверенный способ (как в AutoRebar): замкнутый контур, Standard, без замков
                    if (rebar == null)
                    {
                        rebar = CreateRebar(doc, RebarStyle.Standard, type, HostAt(stirrup.PositionMm), frame.Dir, ClosedCurves(corners, stirrup.Corner), null, RebarTerminationOrientation.Left);
                        if (rebar != null) Tag(rebar, $"TY: хомут, петля {stirrup.LoopNumber}");
                    }
                    if (rebar == null) throw new InvalidOperationException("Revit вернул пустой результат.");
                    count++;
                }
                catch (Exception ex)
                {
                    run.StirrupsFailed++;
                    if (run.FirstStirrupError.Length == 0) run.FirstStirrupError = ex.Message;
                }
            }
            return count;
        }

        private static List<Curve> ClosedCurves(XYZ[] corners, int startCorner)
        {
            var curves = new List<Curve>();
            for (int k = 0; k < 4; k++)
                curves.Add(Line.CreateBound(corners[(startCorner + k) % 4], corners[(startCorner + k + 1) % 4]));
            return curves;
        }

        /// <summary>Разомкнутый контур: последняя сторона не доходит до начала, на концах — замки (как у настоящего хомута).</summary>
        private static List<Curve> OpenCurves(XYZ[] corners, int startCorner, double startInsetMm, double endInsetMm)
        {
            XYZ c0 = corners[startCorner % 4], c1 = corners[(startCorner + 1) % 4], c2 = corners[(startCorner + 2) % 4], c3 = corners[(startCorner + 3) % 4];
            // концы контура — на уровне центра углового стержня: гибы замков охватывают его, а ножки доходят до угла
            XYZ start = c0 + (c1 - c0).Normalize() * (startInsetMm * FeetPerMm);
            XYZ end = c0 + (c3 - c0).Normalize() * (endInsetMm * FeetPerMm);
            return new List<Curve> { Line.CreateBound(start, c1), Line.CreateBound(c1, c2), Line.CreateBound(c2, c3), Line.CreateBound(c3, end) };
        }

        private sealed class ColumnEnds
        {
            public double Start { get; set; }
            public double End { get; set; }
        }

        private static List<FamilyInstance> FramingOf(Document doc, Run run)
        {
            if (run.Framing == null)
                run.Framing = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().OfType<FamilyInstance>().ToList();
            return run.Framing;
        }

        private static Frame? FrameOf(FamilyInstance other, Run run)
        {
            string key = other.Id.ToString() ?? "";
            if (!run.Frames.TryGetValue(key, out Frame? frame))
            {
                try { frame = ReadFrame(other); } catch (Exception) { frame = null; }
                run.Frames[key] = frame;
            }
            return frame;
        }

        /// <summary>Пересекает ли отрезок p0–p1 прямоугольный ящик min–max (метод пластин, координаты в системе ящика).</summary>
        private static bool SegmentHitsBox(XYZ p0, XYZ p1, XYZ min, XYZ max)
        {
            double[] o = { p0.X, p0.Y, p0.Z }, e = { p1.X, p1.Y, p1.Z }, lo = { min.X, min.Y, min.Z }, hi = { max.X, max.Y, max.Z };
            double t0 = 0.0, t1 = 1.0;
            for (int i = 0; i < 3; i++)
            {
                double d = e[i] - o[i];
                if (Math.Abs(d) < 1e-9)
                {
                    if (o[i] < lo[i] || o[i] > hi[i]) return false;
                    continue;
                }
                double ta = (lo[i] - o[i]) / d, tb = (hi[i] - o[i]) / d;
                if (ta > tb) { double swap = ta; ta = tb; tb = swap; }
                t0 = Math.Max(t0, ta);
                t1 = Math.Min(t1, tb);
                if (t0 > t1) return false;
            }
            return true;
        }

        /// <summary>
        /// Заделка в колонну у начала и у конца балки (мм): до дальней грани колонны минус защитный слой, не больше заданного предела.
        /// Колонна ищется по габаритному ящику: конец оси балки должен лежать в нём (допуск 6 мм).
        /// </summary>
        private static ColumnEnds ColumnExtensions(Document doc, FamilyInstance beam, Frame frame, Run run)
        {
            var result = new ColumnEnds();
            if (run.AnchorCapMm <= 0.0) return result;
            if (run.Columns == null)
                run.Columns = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().OfType<FamilyInstance>().ToList();
            const double toleranceFt = 0.02;
            double lengthFt = frame.LengthMm * FeetPerMm;
            XYZ mid = frame.Origin + XYZ.BasisZ * (frame.HeightMm * FeetPerMm / 2.0);
            XYZ endPoint = mid + frame.Dir * lengthFt;

            foreach (FamilyInstance column in run.Columns)
            {
                BoundingBoxXYZ? box = column.get_BoundingBox(null);
                if (box == null) continue;
                Transform tr = box.Transform;
                XYZ min = box.Min, max = box.Max;

                bool Inside(XYZ p)
                {
                    XYZ q = tr.Inverse.OfPoint(p);
                    return q.X >= min.X - toleranceFt && q.X <= max.X + toleranceFt
                        && q.Y >= min.Y - toleranceFt && q.Y <= max.Y + toleranceFt
                        && q.Z >= min.Z - toleranceFt && q.Z <= max.Z + toleranceFt;
                }

                bool atStart = Inside(mid), atEnd = Inside(endPoint);
                if (!atStart && !atEnd) continue;

                double minProj = double.MaxValue, maxProj = double.MinValue;
                foreach (double x in new[] { min.X, max.X })
                    foreach (double y in new[] { min.Y, max.Y })
                        foreach (double z in new[] { min.Z, max.Z })
                        {
                            double proj = (tr.OfPoint(new XYZ(x, y, z)) - frame.Origin).DotProduct(frame.Dir);
                            if (proj < minProj) minProj = proj;
                            if (proj > maxProj) maxProj = proj;
                        }

                if (atStart) result.Start = Math.Max(result.Start, Anchor(-minProj * MmPerFoot, run.AnchorCapMm));
                if (atEnd) result.End = Math.Max(result.End, Anchor((maxProj - lengthFt) * MmPerFoot, run.AnchorCapMm));
            }
            return result;
        }

        /// <summary>Линии продольного стержня (или его куска) от sA до sB с плавными смещениями по высоте (нахлёст, заделка, обход колонны).</summary>
        private static List<Curve> ProfileCurves(Frame frame, BeamRebarPlan plan, double x, double y, double sA, double sB,
            List<OffsetSpan> vertical, List<OffsetSpan> lateral, out bool bentVertical, out bool bentLateral)
        {
            List<(double S, double Offset)> v = BarOffsetProfile.Points(sA, sB, vertical);
            List<(double S, double Offset)> h = BarOffsetProfile.Points(sA, sB, lateral);
            bentVertical = v.Any(p => Math.Abs(p.Offset) > 0.01);
            bentLateral = h.Any(p => Math.Abs(p.Offset) > 0.01);

            var stations = new SortedSet<double>();
            foreach (var p in v) stations.Add(Math.Round(p.S, 2));
            foreach (var p in h) stations.Add(Math.Round(p.S, 2));
            List<double> list = stations.ToList();

            var curves = new List<Curve>();
            for (int i = 0; i + 1 < list.Count; i++)
            {
                if (list[i + 1] - list[i] < 0.01) continue;
                curves.Add(Line.CreateBound(
                    Point(frame, list[i], x + Interpolate(h, list[i]), y + Interpolate(v, list[i]), plan.WidthMm),
                    Point(frame, list[i + 1], x + Interpolate(h, list[i + 1]), y + Interpolate(v, list[i + 1]), plan.WidthMm)));
            }
            return curves;
        }

        /// <summary>Смещение в точке s по ломаной (s, смещение); вне ломаной — крайнее значение.</summary>
        private static double Interpolate(List<(double S, double Offset)> points, double s)
        {
            if (points.Count == 0) return 0.0;
            if (s <= points[0].S) return points[0].Offset;
            for (int i = 0; i + 1 < points.Count; i++)
            {
                if (s <= points[i + 1].S)
                {
                    double length = points[i + 1].S - points[i].S;
                    if (length < 1e-9) return points[i + 1].Offset;
                    return points[i].Offset + (points[i + 1].Offset - points[i].Offset) * (s - points[i].S) / length;
                }
            }
            return points[points.Count - 1].Offset;
        }

        /// <summary>Опоры (колонны) для каждой балки: ключ — Id балки. Для балок, у которых геометрию прочитать нельзя, список пустой.</summary>
        public static Dictionary<string, List<SupportZone>> SupportsOf(Document doc, IEnumerable<FamilyInstance> beams)
        {
            var result = new Dictionary<string, List<SupportZone>>();
            var run = new Run();
            foreach (FamilyInstance beam in beams)
            {
                try { result[beam.Id.ToString() ?? ""] = FindSupports(doc, ReadFrame(beam), run); }
                catch (Exception) { result[beam.Id.ToString() ?? ""] = new List<SupportZone>(); }
            }
            return result;
        }

        /// <summary>Колонны, через которые проходит ось балки: габаритный ящик и участок вдоль балки от начала её тела (мм), обрезанный по длине балки.</summary>
        private static List<(BoundingBoxXYZ Box, double From, double To)> ColumnsOnAxis(Document doc, Frame frame, Run run)
        {
            var found = new List<(BoundingBoxXYZ Box, double From, double To)>();
            if (run.Columns == null)
                run.Columns = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().OfType<FamilyInstance>().ToList();

            double lengthFt = frame.LengthMm * FeetPerMm;
            XYZ a = frame.Origin + XYZ.BasisZ * (frame.HeightMm * FeetPerMm / 2.0);
            XYZ b = a + frame.Dir * lengthFt;
            foreach (FamilyInstance column in run.Columns)
            {
                BoundingBoxXYZ? box = column.get_BoundingBox(null);
                if (box == null) continue;
                Transform tr = box.Transform;
                if (!SegmentHitsBox(tr.Inverse.OfPoint(a), tr.Inverse.OfPoint(b), box.Min, box.Max)) continue;

                double minProj = double.MaxValue, maxProj = double.MinValue;
                foreach (double cx in new[] { box.Min.X, box.Max.X })
                    foreach (double cy in new[] { box.Min.Y, box.Max.Y })
                        foreach (double cz in new[] { box.Min.Z, box.Max.Z })
                        {
                            double proj = (tr.OfPoint(new XYZ(cx, cy, cz)) - frame.Origin).DotProduct(frame.Dir) * MmPerFoot;
                            if (proj < minProj) minProj = proj;
                            if (proj > maxProj) maxProj = proj;
                        }
                found.Add((box, Math.Max(0.0, minProj), Math.Min(frame.LengthMm, maxProj)));
            }
            return found;
        }

        /// <summary>Опоры балки: колонны на её оси, участки вдоль балки от начала тела, мм (пересекающиеся объединяются). Свободный торец — опора нулевой ширины.</summary>
        private static List<SupportZone> FindSupports(Document doc, Frame frame, Run run)
        {
            var result = new List<SupportZone>();
            foreach (var s in ColumnsOnAxis(doc, frame, run).OrderBy(f => f.From))
            {
                double from = Math.Min(s.From, s.To), to = Math.Max(s.From, s.To);
                if (result.Count > 0 && from <= result[result.Count - 1].ToMm + 1.0)
                    result[result.Count - 1] = new SupportZone(result[result.Count - 1].FromMm, Math.Max(result[result.Count - 1].ToMm, to));
                else
                    result.Add(new SupportZone(from, to));
            }
            return result;
        }

        /// <summary>
        /// Места, где стержни этой балки могут встретить стержни других балок: колонны в середине пролёта и пересечения с другими балками насквозь вне колонн
        /// (участки вдоль балки, мм). Нужен ли там обход, решает проверка по реальной арматуре в модели (ChooseOffset).
        /// </summary>
        private static List<(double From, double To)> MidJogZones(Document doc, FamilyInstance beam, Frame frame, Run run)
        {
            var zones = new List<(double From, double To)>();
            if (run.AnchorCapMm <= 0.0) return zones;
            var columns = ColumnsOnAxis(doc, frame, run);
            foreach (var column in columns)
            {
                if (column.From <= 1.0 || column.To >= frame.LengthMm - 1.0 || column.To - column.From <= 1.0) continue;   // не колонна в середине
                zones.Add((column.From, column.To));
            }

            foreach (FamilyInstance other in FramingOf(doc, run))
            {
                if (other.Id == beam.Id) continue;
                Frame? of = FrameOf(other, run);
                if (of == null) continue;
                double det = frame.Dir.X * of.Dir.Y - frame.Dir.Y * of.Dir.X;
                if (Math.Abs(det) < 0.1) continue;

                double dx = of.Origin.X - frame.Origin.X, dy = of.Origin.Y - frame.Origin.Y;
                double s = (dx * of.Dir.Y - dy * of.Dir.X) / det * MmPerFoot;
                double t = (dx * frame.Dir.Y - dy * frame.Dir.X) / det * MmPerFoot;
                bool weThrough = s > of.WidthMm / 2.0 && s < frame.LengthMm - of.WidthMm / 2.0;
                bool theyThrough = t > frame.WidthMm / 2.0 && t < of.LengthMm - frame.WidthMm / 2.0;
                if (!weThrough || !theyThrough) continue;
                if (columns.Any(c => s >= c.From - 50.0 && s <= c.To + 50.0)) continue;   // узел в колонне уже учтён выше

                double half = of.WidthMm / 2.0 / Math.Abs(det);
                zones.Add((s - half, s + half));
            }
            return zones;
        }

        // ---------- обход стержней по реальной арматуре в модели

        private sealed class Seg
        {
            public XYZ A { get; set; } = XYZ.Zero;
            public XYZ B { get; set; } = XYZ.Zero;
            public double RadiusFt { get; set; }
            public string Host { get; set; } = "";
        }

        /// <summary>Загружает отрезки осей уже существующей арматуры (кроме удалённой и хомутов «TY: хомут»), один раз за запуск.</summary>
        private static void LoadExisting(Document doc, Run run)
        {
            if (run.ExistingLoaded) return;
            run.ExistingLoaded = true;
            foreach (Rebar rebar in new FilteredElementCollector(doc).OfClass(typeof(Rebar)).Cast<Rebar>())
            {
                try
                {
                    if (!rebar.IsValidObject) continue;
                    string? comment = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString();
                    if (comment != null && comment.StartsWith("TY: хомут", StringComparison.Ordinal)) continue;

                    double radius = 12.5 * FeetPerMm;
                    Parameter? diameter = rebar.get_Parameter(BuiltInParameter.REBAR_BAR_DIAMETER);
                    if (diameter != null && diameter.AsDouble() > 0.0) radius = diameter.AsDouble() / 2.0;
                    string host = rebar.GetHostId().ToString() ?? "";

                    foreach (Curve curve in rebar.GetCenterlineCurves(false, true, true, MultiplanarOption.IncludeAllMultiplanarCurves, 0))
                    {
                        IList<XYZ> points = curve.Tessellate();
                        for (int i = 0; i + 1 < points.Count; i++)
                            run.Segments.Add(new Seg { A = points[i], B = points[i + 1], RadiusFt = radius, Host = host });
                    }
                }
                catch (Exception) { /* стержень, оси которого прочитать нельзя, пропускается */ }
            }
        }

        /// <summary>Наименьший просвет (футы) между отрезком a–b радиусом r и чужой арматурой (хозяин ≠ host).</summary>
        private static double Clearance(Run run, XYZ a, XYZ b, double radiusFt, string host)
        {
            double minX = Math.Min(a.X, b.X) - 1.0, maxX = Math.Max(a.X, b.X) + 1.0;
            double minY = Math.Min(a.Y, b.Y) - 1.0, maxY = Math.Max(a.Y, b.Y) + 1.0;
            double minZ = Math.Min(a.Z, b.Z) - 1.0, maxZ = Math.Max(a.Z, b.Z) + 1.0;
            double best = double.MaxValue;
            foreach (Seg seg in run.Segments)
            {
                if (seg.Host == host) continue;
                if (Math.Max(seg.A.X, seg.B.X) < minX || Math.Min(seg.A.X, seg.B.X) > maxX) continue;
                if (Math.Max(seg.A.Y, seg.B.Y) < minY || Math.Min(seg.A.Y, seg.B.Y) > maxY) continue;
                if (Math.Max(seg.A.Z, seg.B.Z) < minZ || Math.Min(seg.A.Z, seg.B.Z) > maxZ) continue;
                double clear = SegmentDistance(a, b, seg.A, seg.B) - radiusFt - seg.RadiusFt;
                if (clear < best) best = clear;
            }
            return best;
        }

        /// <summary>Расстояние между двумя отрезками в пространстве.</summary>
        private static double SegmentDistance(XYZ p1, XYZ q1, XYZ p2, XYZ q2)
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

        /// <summary>
        /// Наименьшее смещение стержня на участке s0–s1, при котором он не задевает арматуру других балок и колонн.
        /// vertical = false: в плане (поперёк балки, + вправо), direction — внутрь сечения; vertical = true: по высоте, direction — внутрь сечения
        /// (верхние вниз, нижние вверх). Порядок: прямо, на один диаметр, на 1,5 диаметра; центральные стержни пробуют и другую сторону.
        /// resolved = false — ни одно смещение не сняло пересечение (возвращается наилучшее).
        /// </summary>
        private static double ChooseOffset(Frame frame, BeamRebarPlan plan, Run run, string host, double x, double y, double diameterMm, double s0, double s1,
            bool vertical, double direction, bool central, out bool resolved)
        {
            resolved = true;
            if (s1 - s0 < 1.0) return 0.0;
            double radiusFt = diameterMm / 2.0 * FeetPerMm;
            double gapFt = -0.1 * FeetPerMm;   // касание допускается: обход «мимо» арматуры колонны на один диаметр
            var candidates = new List<double> { 0.0, direction * diameterMm, direction * 1.5 * diameterMm };
            if (central) candidates.Add(-direction * diameterMm);
            double bestOffset = 0.0, bestClear = double.MinValue;
            foreach (double offset in candidates)
            {
                XYZ a = vertical ? Point(frame, s0, x, y + offset, plan.WidthMm) : Point(frame, s0, x + offset, y, plan.WidthMm);
                XYZ b = vertical ? Point(frame, s1, x, y + offset, plan.WidthMm) : Point(frame, s1, x + offset, y, plan.WidthMm);
                double clear = Clearance(run, a, b, radiusFt, host);
                if (clear >= gapFt) return offset;
                if (clear > bestClear) { bestClear = clear; bestOffset = offset; }
            }
            resolved = false;
            return bestOffset;
        }

        /// <summary>Длина заделки: расстояние до дальней грани колонны минус защитный слой, не больше предела; меньше 50 мм не имеет смысла.</summary>
        private static double Anchor(double depthMm, double capMm)
        {
            double value = Math.Min(depthMm - 25.0, capMm);
            return value >= 50.0 ? Math.Floor(value) : 0.0;
        }

        // Способы создания хомута с замками; первый сработавший запоминается на весь запуск, при отказе всех — замки отключаются.
        private static readonly (string Label, RebarStyle Style, bool Open, bool Flip, bool CreateNewShape, bool BarInsets)[] HookAttempts =
        {
            ("Хомут, замкнутый контур", RebarStyle.StirrupTie, false, false, true, false),
            ("Хомут, разомкнутый контур с малым зазором", RebarStyle.StirrupTie, true, false, true, false),
            ("Хомут, разомкнутый контур, концы у центра углового стержня", RebarStyle.StirrupTie, true, false, true, true),
            ("Хомут, разомкнутый, замки в другую сторону", RebarStyle.StirrupTie, true, true, true, false),
            ("Хомут, разомкнутый, форма из проекта", RebarStyle.StirrupTie, true, false, false, false),
            ("Обычный стержень, разомкнутый контур", RebarStyle.Standard, true, false, true, false)
        };

        private static Rebar? CreateHookedStirrup(Document doc, Run run, RebarBarType type, FamilyInstance beam, Frame frame, XYZ[] corners, int startCorner,
            double startInsetMm, double endInsetMm, RebarHookType hook, RebarTerminationOrientation orientation)
        {
            if (run.HookName.Length == 0) run.HookName = hook.Name;
            while (run.HookStage < HookAttempts.Length)
            {
                var attempt = HookAttempts[run.HookStage];
                var sub = new SubTransaction(doc);
                sub.Start();
                try
                {
                    List<Curve> curves = attempt.Open
                        ? OpenCurves(corners, startCorner, attempt.BarInsets ? startInsetMm : 2.0, attempt.BarInsets ? endInsetMm : 2.0)
                        : ClosedCurves(corners, startCorner);
                    RebarTerminationOrientation o = attempt.Flip
                        ? (orientation == RebarTerminationOrientation.Left ? RebarTerminationOrientation.Right : RebarTerminationOrientation.Left)
                        : orientation;
                    Rebar? rebar = CreateRebar(doc, attempt.Style, type, beam, frame.Dir, curves, hook, o, attempt.CreateNewShape);
                    if (rebar != null && HasHooks(rebar, curves, hook))
                    {
                        sub.Commit();
                        run.HookedStirrups++;
                        return rebar;
                    }
                    sub.RollBack();
                    run.HookErrors.Add(rebar == null ? $"[{attempt.Label}] пустой результат." : $"[{attempt.Label}] Revit создал хомут без замков.");
                }
                catch (Exception ex)
                {
                    sub.RollBack();
                    run.HookErrors.Add($"[{attempt.Label}] {ex.Message}");
                }
                run.HookStage++;
            }
            return null;
        }

        /// <summary>Есть ли у созданного хомута замки: с замками длина стержня заметно больше суммы длин линий контура (замкнутый контур Revit принимает без замков).</summary>
        private static bool HasHooks(Rebar rebar, IList<Curve> curves, RebarHookType hook)
        {
            // форма хомута из проекта может сама задавать замки: тогда признак — совпадение типов замков на обоих концах (как в колоннах)
            try
            {
                if (rebar.GetHookTypeId(0) == hook.Id && rebar.GetHookTypeId(1) == hook.Id) return true;
            }
            catch (Exception)
            {
            }
            Parameter? length = rebar.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH);
            if (length == null) return true;   // проверить нельзя — считаем, что замки есть
            double sum = curves.Sum(c => c.Length);
            return length.AsDouble() > sum + 10.0 * FeetPerMm;   // с замками (гиб + хвост) длина больше суммы линий, без замков из-за скруглений — меньше
        }

        /// <summary>Метка в параметре «Комментарии»: по ней арматуру удобно фильтровать и считать в спецификациях.</summary>
        private static void Tag(Rebar rebar, string text)
        {
            Parameter? comment = rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
            if (comment != null && !comment.IsReadOnly) comment.Set(text);
        }

        /// <summary>
        /// Участки вдоль балки (от начала её тела, мм), где она пересекает другую балку насквозь: хомуты на них не ставятся,
        /// иначе они идут сквозь продольные стержни пересекающей балки. Из двух балок хомуты теряет та, что ниже (при равной высоте — с большим Id).
        /// </summary>
        private static List<(double From, double To)> JunctionZones(Document doc, FamilyInstance beam, Frame frame, Run run)
        {
            var zones = new List<(double From, double To)>();
            if (run.Framing == null)
                run.Framing = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().OfType<FamilyInstance>().ToList();

            foreach (FamilyInstance other in run.Framing)
            {
                if (other.Id == beam.Id) continue;
                string key = other.Id.ToString() ?? "";
                if (!run.Frames.TryGetValue(key, out Frame? o))
                {
                    try { o = ReadFrame(other); } catch (Exception) { o = null; }
                    run.Frames[key] = o;
                }
                if (o == null) continue;

                // пересечение осей в плане: this = P1 + d1*s, other = P2 + d2*t (футы)
                XYZ p1 = frame.Origin, p2 = o.Origin;
                double d1x = frame.Dir.X, d1y = frame.Dir.Y, d2x = o.Dir.X, d2y = o.Dir.Y;
                double cross = d1x * d2y - d1y * d2x;
                if (Math.Abs(cross) < 0.1) continue;   // параллельные или почти параллельные
                double dx = p2.X - p1.X, dy = p2.Y - p1.Y;
                double s = (dx * d2y - dy * d2x) / cross;
                double tt = (dx * d1y - dy * d1x) / cross;
                double sMm = s * MmPerFoot, tMm = tt * MmPerFoot;

                bool thisThrough = sMm > o.WidthMm / 2.0 && sMm < frame.LengthMm - o.WidthMm / 2.0;
                bool otherThrough = tMm > frame.WidthMm / 2.0 && tMm < o.LengthMm - frame.WidthMm / 2.0;
                if (!thisThrough || !otherThrough) continue;   // примыкание (Т-образный узел), а не пересечение насквозь

                bool thisLoses = frame.HeightMm < o.HeightMm - 1.0 || (Math.Abs(frame.HeightMm - o.HeightMm) <= 1.0 && beam.Id.GetIdValue() > other.Id.GetIdValue());
                if (!thisLoses) continue;

                double half = o.WidthMm / 2.0 + 25.0;
                zones.Add((sMm - half, sMm + half));
            }
            return zones;
        }

        /// <summary>
        /// Создание арматуры новым методом Revit 2026 (замки задаются через BarTerminationsData); hook == null — без замков.
        /// </summary>
        private static Rebar? CreateRebar(Document doc, RebarStyle style, RebarBarType type, Element host, XYZ normal, IList<Curve> curves,
            RebarHookType? hook, RebarTerminationOrientation orientation, bool createNewShape = true)
        {
            #if REVIT2026_OR_GREATER
            using (var terminations = new BarTerminationsData(doc))
            {
                if (hook != null)
                {
                    terminations.HookTypeIdAtStart = hook.Id;
                    terminations.HookTypeIdAtEnd = hook.Id;
                    terminations.TerminationOrientationAtStart = orientation;
                    terminations.TerminationOrientationAtEnd = orientation;
                }
                return Rebar.CreateFromCurves(doc, style, type, host, normal, curves, terminations, true, createNewShape);
            }
#else
            return Rebar.CreateFromCurves(doc, style, type, hook, hook, host, normal, curves, orientation, orientation, true, createNewShape);
#endif
        }

        private static XYZ Point(Frame f, double alongMm, double xFromLeftMm, double yFromBottomMm, double widthMm)
        {
            return f.Origin
                + f.Dir * (alongMm * FeetPerMm)
                + f.Left * ((widthMm / 2.0 - xFromLeftMm) * FeetPerMm)
                + XYZ.BasisZ * (yFromBottomMm * FeetPerMm);
        }

        /// <summary>Система координат балки по её телу: начало — середина нижней грани у начала балки.</summary>
        private static Frame ReadFrame(FamilyInstance beam)
        {
            var location = beam.Location as LocationCurve;
            var line = location != null ? location.Curve as Line : null;
            if (line == null) throw new InvalidOperationException("ось балки не прямая, такие балки не поддерживаются.");
            if (Math.Abs(line.Direction.Z) > 0.01) throw new InvalidOperationException("наклонная балка, такие балки не поддерживаются.");

            XYZ dir = new XYZ(line.Direction.X, line.Direction.Y, 0.0).Normalize();
            XYZ left = XYZ.BasisZ.CrossProduct(dir);
            XYZ basePoint = line.GetEndPoint(0);

            double minS = double.MaxValue, maxS = double.MinValue;
            double minN = double.MaxValue, maxN = double.MinValue;
            double minZ = double.MaxValue, maxZ = double.MinValue;
            bool any = false;

            void Take(XYZ p)
            {
                XYZ v = p - basePoint;
                double s = v.DotProduct(dir), n = v.DotProduct(left);
                if (s < minS) minS = s;
                if (s > maxS) maxS = s;
                if (n < minN) minN = n;
                if (n > maxN) maxN = n;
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
                    else if (obj is GeometryInstance instance)
                    {
                        Visit(instance.GetInstanceGeometry());
                    }
                }
            }

            GeometryElement? geometry = beam.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine, ComputeReferences = false });
            if (geometry != null) Visit(geometry);
            if (!any) throw new InvalidOperationException("не удалось прочитать геометрию балки.");

            double centerN = (minN + maxN) / 2.0;
            return new Frame
            {
                Dir = dir,
                Left = left,
                Origin = new XYZ(basePoint.X + dir.X * minS + left.X * centerN, basePoint.Y + dir.Y * minS + left.Y * centerN, minZ),
                LengthMm = (maxS - minS) * MmPerFoot,
                WidthMm = (maxN - minN) * MmPerFoot,
                HeightMm = (maxZ - minZ) * MmPerFoot
            };
        }

        /// <summary>Тип арматуры нужного диаметра; если такого нет — создаётся копированием ближайшего по диаметру.</summary>
        private static RebarBarType EnsureBarType(List<RebarBarType> types, double diameterMm, List<string> messages)
        {
            RebarBarType nearest = types.OrderBy(t => Math.Abs(t.GetModelDiameter() * MmPerFoot - diameterMm)).First();
            if (Math.Abs(nearest.GetModelDiameter() * MmPerFoot - diameterMm) <= DiameterToleranceMm) return nearest;

            string baseName = $"TY ⌀{diameterMm:0.#}";
            string name = baseName;
            for (int i = 2; types.Any(t => t.Name == name); i++) name = baseName + " (" + i + ")";

            var created = (RebarBarType)nearest.Duplicate(name);
            Parameter? diameter = created.get_Parameter(BuiltInParameter.REBAR_BAR_DIAMETER);
            if (diameter == null || diameter.IsReadOnly) throw new InvalidOperationException("не удалось задать диаметр у нового типа арматуры.");
            diameter.Set(diameterMm * FeetPerMm);

            types.Add(created);
            messages.Add($"Создан тип арматуры «{name}» (копия «{nearest.Name}»): в проекте не было ⌀{diameterMm:0.#} мм. Проверьте радиусы гибки и класс в его свойствах.");
            return created;
        }

        private static string HookTag(HookKind kind) => kind == HookKind.Hook135 ? "135" : kind == HookKind.Hook90 ? "90" : "180";

        private static double HookAngleRadians(HookKind kind) => (kind == HookKind.Hook135 ? 135 : kind == HookKind.Hook90 ? 90 : 180) * Math.PI / 180.0;

        /// <summary>
        /// Тип замка для хомутов, как в колоннах: берётся тип стиля «Хомут/стяжка» с нужным углом; если такого нет, создаётся копия
        /// любого типа с этим углом и ей назначается стиль «Хомут/стяжка» (иначе Revit создаёт хомут без замков).
        /// </summary>
        private static RebarHookType? EnsureStirrupHookType(Run run, HookKind kind)
        {
            double target = HookAngleRadians(kind);
            RebarHookType? existing = run.HookTypes.FirstOrDefault(h => h.Style == RebarStyle.StirrupTie && Math.Abs(h.HookAngle - target) < Math.PI / 180.0);
            if (existing != null) return existing;

            RebarHookType? source = run.HookTypes.FirstOrDefault(h => Math.Abs(h.HookAngle - target) < Math.PI / 180.0) ?? FindHookType(run.HookTypes, kind);
            if (source == null) return null;

            string baseName = $"TY Балка хомут {HookTag(kind)}°";
            string name = baseName;
            int suffix = 2;
            while (run.HookTypes.Any(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase)))
                name = baseName + " " + suffix++;
            if (!(source.Duplicate(name) is RebarHookType created)) return null;
            created.Style = RebarStyle.StirrupTie;
            run.HookTypes.Add(created);
            return created;
        }

        /// <summary>Тип отгиба ищется по числу угла в имени («… 135 …»).</summary>
        private static RebarHookType? FindHookType(List<RebarHookType> types, HookKind kind)
        {
            string tag = HookTag(kind);
            return types.FirstOrDefault(t => t.Name.Contains(tag));
        }
    }
}




