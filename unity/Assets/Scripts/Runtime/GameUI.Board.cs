using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>生产看板：每话 × 每道工序；点话型可以换卡 / 整话外包；下方是外包与加班。</summary>
    public sealed partial class GameUI
    {
        private int _boardWorkId;
        private int _boardEpisodeId;
        private readonly Dictionary<string, (int Outsourcer, int Share)> _outsourceDraft = new Dictionary<string, (int, int)>();

        /// <summary>按 Id 找作品；找不到时退回最新一部（多页面共用的作品选择）。</summary>
        private AnimeWork? PickWork(ref int workId)
        {
            List<AnimeWork> works = _session.State.Works;
            int id = workId;
            AnimeWork? work = works.Find(w => w.Id == id) ?? (works.Count > 0 ? works[works.Count - 1] : null);
            workId = work?.Id ?? 0;
            return work;
        }

        private VisualElement WorkPicker(int current, System.Action<int> onPick)
        {
            List<AnimeWork> works = _session.State.Works;
            return Dropdown("作品", works.Select(w => $"《{w.Title}》").ToList(), works.FindIndex(w => w.Id == current),
                k => { onPick(works[k].Id); Refresh(); });
        }

        private VisualElement BuildBoard()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("生产看板", "h1"));
            AnimeWork? work = PickWork(ref _boardWorkId);
            if (work == null)
            {
                page.Add(Label("还没有作品。", "dim"));
                page.Add(Button("去企划 →", () => Go(Page.Plan), "primary"));
                return page;
            }

            if (s.Works.Count > 1)
            {
                page.Add(WorkPicker(work.Id, id => { _boardWorkId = id; _boardEpisodeId = 0; }));
            }

            VisualElement head = Panel($"《{work.Title}》");
            List<Team> teams = s.Teams.Where(t => !t.IsDepartment).ToList();
            VisualElement headRow = Row();
            headRow.Add(Dropdown("团队", teams.Select(t => t.Name).ToList(), teams.FindIndex(t => t.Id == work.TeamId),
                k => { _session.Apply(new AssignWorkToTeamCommand { WorkId = work.Id, TeamId = teams[k].Id }); Refresh(); }));
            headRow.Add(Label($"  {WorkStatus(work)}"));
            head.Add(headRow);
            head.Add(Label($"开播 {GameClock.GetDate(work.AirStartWeekIndex, s.StartYear)}（W{work.AirStartWeekIndex}）· 交片 = 播出前 {s.Data.Balance.DeliveryLeadWeeks} 周", "dim"));
            if (work.Commission != null)
            {
                // v0.26 承包：制作费收了多少、条款判了没有。
                Commission c = work.Commission;
                head.Add(Label($"承包（{c.ClientName}）：制作费 {c.Fee} 万，已收 {c.Paid} 万；授权、配信、BD 周边归委员会。赶工硬交、落下都会扣钱。", "dim", "wrap-text"));
                foreach (CommissionClause clause in c.Clauses)
                {
                    head.Add(Label($"  {(clause.Kind == CommissionKinds.Kpi ? "对赌" : clause.Kind == CommissionKinds.Floor ? "底线" : "加分")}：{clause.Text} —— {CommissionSystem.ClauseStatus(clause)}",
                        clause.Result < 0 ? "warn" : clause.Result > 0 ? "good" : "dim", "small"));
                }
            }

            string? bottleneck = Bottleneck(s, work);
            if (bottleneck != null)
            {
                head.Add(Label($"瓶颈：{bottleneck}", "warn"));
            }

            page.Add(head);
            VisualElement pipeline = Row("wrap", "pipeline");
            foreach (ProcessDef process in s.Data.Processes)
            {
                var steps = work.Episodes.SelectMany(episode => episode.Processes).Where(step => step.ProcessId == process.Id).ToList();
                if (steps.Count == 0) continue;
                int done = steps.Count(step => step.IsCompleted);
                VisualElement station = Col("station");
                station.EnableInClassList("station-done", done == steps.Count);
                station.Add(Label(process.Name, "profile-skill", "wrap-text"));
                station.Add(Bar(done * 1000 / steps.Count, 85, "fill-good"));
                station.Add(Label($"完成 {done} / {steps.Count} 话", "dim", "small"));
                pipeline.Add(station);
            }
            page.Add(pipeline);
            page.Add(BuildQualitySummary(s, work));
            page.Add(BuildGrid(s, work));
            Episode? selected = work.Episodes.Find(e => e.EpisodeId == _boardEpisodeId);
            if (selected != null)
            {
                page.Add(BuildEpisodeEditor(s, work, selected));
            }

            page.Add(BuildOutsourcing(s, work));
            VisualElement legend = Row("wrap");
            foreach ((string cls, string name) in new[] { ("st-wait", "未开始"), ("st-run", "进行中"), ("st-done", "完成"), ("st-queue", "排队"), ("st-block", "堵塞"), ("st-out", "整话外包") })
            {
                legend.Add(Cell(name, 70, cls));
            }

            page.Add(legend);
            return page;
        }

        private VisualElement BuildGrid(GameState s, AnimeWork work)
        {
            VisualElement grid = Panel();
            VisualElement hdr = Row();
            hdr.Add(Cell("话", 44, "hdr"));
            hdr.Add(Cell("话型（点击编辑）", 150, "hdr"));
            hdr.Add(Cell("主角色", 110, "hdr"));
            foreach (ProcessDef def in s.Data.Processes)
            {
                hdr.Add(Cell(def.Name, ProcessCellWidth, "hdr"));
            }

            hdr.Add(Cell("交片 / 播出", 150, "hdr"));
            hdr.Add(Cell("质量", 60, "hdr"));
            grid.Add(hdr);

            foreach (Episode ep in work.Episodes.OrderBy(e => e.AirSlot))
            {
                VisualElement row = Row();
                if (ep.EpisodeId == _boardEpisodeId) row.AddToClassList("selected");
                row.Add(Cell(ep.EpisodeNo == 0 ? "总集" : ep.EpisodeNo.ToString(), 44));
                bool locked = CardSystem.IsLocked(s, ep);
                // v0.31：预算档整部一档，在作品标题旁显示，格子里不再逐话标。
                string tierTag = "";
                string censorTag = OverSlotLimit(s.Data, work.SlotId, s.Data.GetEpisodeType(ep.EpisodeTypeId)) ? "［打码］" : "";
                Label type = Cell((locked ? "〔锁〕" : "") + AnimeStudio.Core.Content.EventText.TypeName(s, ep.EpisodeTypeId) + tierTag + censorTag, 150, "left", "clickable");
                int id = ep.EpisodeId;
                type.RegisterCallback<ClickEvent>(_ => { _boardEpisodeId = _boardEpisodeId == id ? 0 : id; Refresh(); });
                row.Add(type);
                row.Add(Cell(string.Join("×", ep.CharacterIds.Select(c => s.GetCharacter(c)?.Name)), 110, "left"));
                foreach (ProcessState p in ep.Processes)
                {
                    (string text, string cls) = ProcessCell(ep, p);
                    int gain = _session.LastWeekGain.TryGetValue((ep.EpisodeId, p.ProcessId), out int g) ? g : 0;
                    QualitySystem.ProcessPreview? pv = QualitySystem.Preview(s, work, p);
                    VisualElement cell = Col();
                    int gainPct = p.WorkloadTotal <= 0 ? 0 : gain * 100 / p.WorkloadTotal;
                    cell.Add(Cell(text + (gain > 0 && !p.IsCompleted ? $" +{System.Math.Max(1, gainPct)}%" : ""), ProcessCellWidth, cls));
                    // 第二行：累积分（每周往上涨）· 照现在的做法做完时的质量。
                    cell.Add(Cell(pv == null ? "" : $"{pv.Value.Score} · 质{(p.IsCompleted ? "" : "≈")}{pv.Value.Quality}", ProcessCellWidth, "small", "dim"));
                    cell.tooltip = $"{s.Data.GetProcess(p.ProcessId)?.Name} 工作量 {p.WorkloadDone}/{p.WorkloadTotal} · 分数 {pv?.Score ?? 0}" +
                        "\n「质≈」只是这道工序的手艺，不含预算档、话型位置、企划、声优表演等加成；右边「质量」一栏是含这些的成片预估。";
                    row.Add(cell);
                }

                row.Add(Cell(DeliveryText(s, ep), 150, "left"));
                // v0.25：没交片的话显示成片预估（含预算档与单话因子层，不抽随机数）。
                int? estimate = ep.QualitySettled ? null : QualitySystem.EstimateEpisode(s, work, ep);
                Label quality = Cell(ep.QualitySettled ? ep.OverallQuality.ToString() : estimate != null ? $"≈{estimate}" : "", 60,
                    ep.Breakdown ? "bad" : ep.GodAnimation ? "good" : ep.QualitySettled ? "" : "dim");
                if (estimate != null) quality.tooltip = "照现在的做法做完时的成片质量（和本季基准比，含话型位置、主角色、声优表演、精修）。不含之后的事件和崩坏。";
                // v0.32：没有质量部时只显示崩坏档（几乎没有 / 有一些 / 不少 / 很多），制作中也显示。
                if (ep.EpisodeNo > 0 && ep.Processes.Exists(p => p.Breakdowns > 0))
                {
                    quality.tooltip = ScoreText.Breakdowns(s, ep) + (estimate != null ? "\n" + quality.tooltip : "");
                    if (QualitySystem.EpisodeTier(s.Data.Balance, ep) == BreakdownTier.Many) quality.AddToClassList("bad");
                }
                row.Add(quality);
                grid.Add(row);
            }

            return grid;
        }

        private const int ProcessCellWidth = 92;

        // v0.27.14：「美术」改「画面」，和工序名、TalentSystem.DimensionName 一致（测试报告：提示写画面、质量行写美术，对不上）。
        private static readonly string[] DimensionNames = { "剧本", "演出", "作画", "画面", "声音" };

        /// <summary>
        /// 作品五维总览：每一维 = 各正片该维度质量的均值（已交片用结算值，未交片用预估）；
        /// 旁边给出本作系列构成最看重的两维（各话型维度权重之和）。只读，不消耗随机数。
        /// </summary>
        private VisualElement BuildQualitySummary(GameState s, AnimeWork work)
        {
            // v0.31 累加制：每道工序有自己的基准分（标准工作量 × 本季基准技能），质量 50 = 刚好达到基准。
            BudgetTierDef? workTier = BudgetSystem.TierOf(s, work);
            VisualElement panel = Panel($"五维质量（质量 50 = 本季市场基准）· 预算 {workTier?.Name ?? "标准"}");
            // v0.20：开播前显示期待与预计首话观众，播出后显示观众走势。v0.23.2：热度块与宣传页 / 报表同源（含口碑原因）。
            panel.Add(HeatBlock(s, work));
            var weights = new int[Dimensions.All.Count];
            foreach (Episode ep in work.Episodes.Where(e => e.EpisodeNo > 0))
            {
                EpisodeTypeDef? type = s.Data.GetEpisodeType(ep.EpisodeTypeId);
                for (int i = 0; i < weights.Length; i++)
                {
                    weights[i] += type != null && type.DimensionWeights.TryGetValue(Dimensions.All[i], out int w) ? w : 0;
                }
            }

            int[] top = Enumerable.Range(0, weights.Length).OrderByDescending(i => weights[i]).ThenBy(i => i).Take(2).ToArray();
            for (int i = 0; i < Dimensions.All.Count; i++)
            {
                string dim = Dimensions.All[i];
                var values = new List<int>();
                foreach (Episode ep in work.Episodes.Where(e => e.EpisodeNo > 0))
                {
                    if (ep.QualitySettled && ep.Quality.Count == Dimensions.All.Count)
                    {
                        values.Add(ep.Quality[i]);
                        continue;
                    }

                    ProcessDef? def = s.Data.Processes.FirstOrDefault(d => d.SkillDimension == dim);
                    ProcessState? p = def == null ? null : ep.Processes.Find(x => x.ProcessId == def.Id);
                    int? q = p == null ? null : QualitySystem.PreviewProcessQuality(s, work, p);
                    if (q != null) values.Add(q.Value);
                }

                VisualElement row = Row();
                bool key = top.Contains(i);
                row.Add(Cell(DimensionNames[i] + (key ? " ★" : ""), 70, "left", key ? "good" : ""));
                int avg = values.Count == 0 ? 0 : (int)values.Average();
                row.Add(Bar(avg * 10, 260, avg >= 70 ? "fill-good" : avg >= 50 ? "fill-warn" : "fill-bad"));
                row.Add(Cell(values.Count == 0 ? "－" : avg.ToString(), 50));
                row.Add(Cell(values.Count == 0 ? "还没开工" : $"{values.Count} 话有数据", 120, "left", "dim", "small"));
                panel.Add(row);
            }

            panel.Add(Label($"★ = 这部作品的系列构成最看重的两维：{DimensionNames[top[0]]}、{DimensionNames[top[1]]}。" +
                "质量是累加的：每人每周画的量 × 当时的手艺记成分，加起来和本季基准比。班长往上拉，外包看公司。预算档高，工作量多、基准也高，做满了分更高。", "dim", "small", "wrap-text"));
            return panel;
        }

        private static (string, string) ProcessCell(Episode ep, ProcessState p)
        {
            if (p.IsCompleted) return ("✓", "st-done");
            if (ep.GrossOutsourcerId != null) return ($"外包{p.Completion / 10}%", "st-out");
            if (p.Phase == ProcessPhase.Blocked)
            {
                return p.BlockReason == BlockReason.Queued ? ($"排队{p.Completion / 10}%", "st-queue") : ($"堵{p.Completion / 10}%", "st-block");
            }

            if (p.WorkloadDone > 0) return ($"{p.Completion / 10}%", "st-run");
            return ("", "st-wait");
        }

        private static string DeliveryText(GameState s, Episode ep)
        {
            // v0.27.12：强行交片时一点没做的工序写出来（那一维质量按 0 算）。
            // v0.27.13：只做了一点的工序也写（「美术（11%）只做一点」）。
            var parts = new List<string>();
            if (ep.ForcedDelivery && !ep.Unfinished)
            {
                List<string> notStarted = ScheduleSystem.NotStartedProcesses(s.Data, ep);
                List<string> barely = ScheduleSystem.BarelyStartedProcesses(s.Data, ep);
                if (notStarted.Count > 0)
                {
                    parts.Add($"{string.Join("、", notStarted)}没开工");
                }

                if (barely.Count > 0)
                {
                    parts.Add($"{string.Join("、", barely)}只做一点");
                }
            }

            string flag = ep.Unfinished ? "（未完成版）"
                : ep.ForcedDelivery ? (parts.Count > 0 ? $"（强行，{string.Join("，", parts)}）" : "（强行）") : "";
            switch (ep.DeliveryStatus)
            {
                case DeliveryStatus.Aired: return "已播出" + flag;
                case DeliveryStatus.Delivered: return $"已交片 · W{ep.BroadcastWeekIndex}播" + flag;
                default:
                    int deadline = ep.BroadcastWeekIndex - s.Data.Balance.DeliveryLeadWeeks;
                    int left = deadline - s.WeekIndex;
                    return left >= 0 ? $"交片 W{deadline}（还有{left}周）" : $"交片 W{deadline}（已过）";
            }
        }

        private static string? Bottleneck(GameState s, AnimeWork work)
        {
            string? worst = null;
            int most = 0;
            foreach (ProcessDef def in s.Data.Processes)
            {
                int stuck = work.Episodes.Count(e => e.Processes.Any(p => p.ProcessId == def.Id && p.Phase == ProcessPhase.Blocked));
                if (stuck > most)
                {
                    most = stuck;
                    worst = $"{def.Name}（{stuck} 话在排队或堵塞）";
                }
            }

            return worst;
        }

        /// <summary>v0.27 试玩反馈 F9：话型尺度超过时段上限（会被打码）。只提示不禁止。</summary>
        internal static bool OverSlotLimit(GameData d, string? slotId, EpisodeTypeDef? type) =>
            type != null && d.Balance.Audience.Enabled && d.Balance.Heat.Enabled
            && DemographicSystem.GetSlot(d, slotId) is BroadcastSlotDef slot && type.Intensity > slot.IntensityLimit;

        /// <summary>当前卡的说明一行：「本话偏重：作画×2 画面×1 · 位置 −6% · 全日档会打码」。</summary>
        private static string EpisodeHint(GameState s, AnimeWork work, Episode ep, EpisodeTypeDef? type)
        {
            var parts = new List<string>();
            string focus = ScoreText.Focus(type);
            if (focus.Length > 0) parts.Add(focus);
            List<Episode> regular = work.Episodes.Where(e => e.EpisodeNo > 0).OrderBy(e => e.AirSlot).ThenBy(e => e.EpisodeNo).ToList();
            int fit = ScoreSystem.SlotFitPreview(s, ep.EpisodeTypeId, regular.FindIndex(e => e.EpisodeId == ep.EpisodeId), regular.Count);
            if (fit != 0) parts.Add($"放在这个位置 {ScoreText.Pct(fit)}");
            if (OverSlotLimit(s.Data, work.SlotId, type)) parts.Add($"{DemographicSystem.GetSlot(s.Data, work.SlotId)!.Name}会打码，下一话口碑 −{CoverageSystem.CensorPenalty(s, s.Data.Balance.Audience.CensorWomPenalty) / 10.0:0.#}%"); // v0.40 质量部 80% 减半
            return string.Join(" · ", parts);
        }

        /// <summary>话型下拉框的名字：超尺度的卡标「会被打码 −X%」。</summary>
        internal static string CardName(GameData d, string? slotId, EpisodeTypeDef type, string? extra = null) =>
            type.Name + (extra ?? "") + (OverSlotLimit(d, slotId, type) ? $"（{DemographicSystem.GetSlot(d, slotId)!.Name}会打码 −{d.Balance.Audience.CensorWomPenalty / 10}%）" : "");

        private VisualElement BuildEpisodeEditor(GameState s, AnimeWork work, Episode ep)
        {
            VisualElement panel = Panel($"第 {ep.EpisodeNo} 话");
            if (CardSystem.IsLocked(s, ep))
            {
                panel.Add(Label("分镜已经开工（或已交片），这一话的卡锁定了。", "dim"));
                string judged = MechanismText.EpisodeLine(ep); // v0.37：专属卡判定
                if (judged.Length > 0) panel.Add(Label(judged, "small", "wrap-text"));
            }
            else if (MechanismSystem.IsFixed(s.Data, ep.EpisodeTypeId))
            {
                // v0.37：嵌入类专属卡（反转回 / 意识流终话 / OP 回收终话）是技法固定的话，不能换。
                panel.Add(Label($"「{s.Data.GetEpisodeType(ep.EpisodeTypeId)!.Name}」是技法固定的话，不能换。", "dim"));
            }
            else
            {
                // v0.31：预算档改为整部一档，立项时定，开工后锁定，这里不再逐话改。
                // v0.37：下拉只列普通卡 + 作品技法的摆放类专属卡。
                List<EpisodeTypeDef> cards = MechanismSystem.Choices(s.Data, work.TechniqueIds);
                int typeIndex = cards.FindIndex(t => t.Id == ep.EpisodeTypeId);
                var picks = new List<int>(ep.CharacterIds);
                EpisodeTypeDef chosen = cards[System.Math.Max(0, typeIndex)];
                Button? swap = null;
                // 话型和主角色都没变时禁用换卡（Core 会拒绝「新卡与原卡相同」）；同卡换角色仍然可以。
                void SyncSwap()
                {
                    int[] ids = picks.Where(c => c != 0).Take(chosen.RequiredCharacters).ToArray();
                    swap?.SetEnabled(chosen.Id != ep.EpisodeTypeId || !ids.SequenceEqual(ep.CharacterIds));
                }

                panel.Add(Dropdown("话型", cards.Select(t => CardName(s.Data, work.SlotId, t)).ToList(), typeIndex, k => { chosen = cards[k]; SyncSwap(); }));
                List<CastMember> cast = work.Cast;
                List<string> castNames = cast.Select(m => s.GetCharacter(m.CharacterId)?.Name ?? "?").ToList();
                for (int slot = 0; slot < 2; slot++)
                {
                    int at = slot;
                    int current = at < picks.Count ? cast.FindIndex(m => m.CharacterId == picks[at]) : -1;
                    var names = new List<string> { "（无）" };
                    names.AddRange(castNames);
                    panel.Add(Dropdown($"主角色 {at + 1}", names, current + 1, k =>
                    {
                        while (picks.Count <= at) picks.Add(0);
                        picks[at] = k == 0 ? 0 : cast[k - 1].CharacterId;
                        SyncSwap();
                    }));
                }

                panel.Add(Label("角色回要 1 名主角色、关系回要 2 名，其他话型不需要。", "dim", "small"));
                panel.Add(Label(EpisodeHint(s, work, ep, s.Data.GetEpisodeType(ep.EpisodeTypeId)), "dim", "small", "wrap-text"));
                panel.Add(swap = Button("换卡", () =>
                {
                    int need = chosen.RequiredCharacters;
                    int[] ids = picks.Where(c => c != 0).Take(need).ToArray();
                    _session.Apply(new SwapEpisodeCardCommand { EpisodeId = ep.EpisodeId, EpisodeTypeId = chosen.Id, CharacterIds = ids });
                    Refresh();
                }, "primary"));
                SyncSwap();
            }

            if (ep.DeliveryStatus == DeliveryStatus.InProduction && ep.EpisodeNo > 0)
            {
                var outsourcers = new List<OutsourcerDef>(s.Data.Outsourcers);
                var names = new List<string> { "本社制作" };
                names.AddRange(outsourcers.Select(o => $"整话外包给 {o.Name}（质量 {o.Quality} · 约 {EconomySystem.QuoteGrossOutsourcing(s, ep, o)} 万）"));
                int current = ep.GrossOutsourcerId == null ? 0 : outsourcers.FindIndex(o => o.Id == ep.GrossOutsourcerId) + 1;
                panel.Add(Dropdown("整话外包", names, current, k =>
                {
                    _session.Apply(new GrossOutsourceEpisodeCommand { EpisodeId = ep.EpisodeId, OutsourcerId = k == 0 ? string.Empty : outsourcers[k - 1].Id });
                    Refresh();
                }));
                panel.Add(Label("整话外包：这一话外包公司能做的工序全交出去，按实际做完的量计费（价格为剩余工作量的估算）。", "dim", "small", "wrap-text"));
                // v0.32 指定精修：闲着的人优先修这一话，可以选到工序（只对能做那道工序的人生效）。没做完也能先设。
                var polishOptions = new List<string> { "不指定", "优先精修（各自修技能最高的那道）" };
                var polishProcesses = ep.Processes.Select(p => p.ProcessId).Where(id => s.Data.GetProcess(id)?.AllowedJobs.Count > 0).ToList();
                polishOptions.AddRange(polishProcesses.Select(id => $"优先精修：{s.Data.GetProcess(id)?.Name}"));
                int polishCurrent = !ep.PolishPriority ? 0 : ep.PolishProcessId == null ? 1 : polishProcesses.IndexOf(ep.PolishProcessId) + 2;
                panel.Add(Dropdown("精修", polishOptions, polishCurrent, k =>
                {
                    _session.Apply(new SetPolishPriorityCommand { EpisodeId = ep.EpisodeId, On = k > 0, ProcessId = k >= 2 ? polishProcesses[k - 2] : string.Empty });
                    Refresh();
                }));
                // v0.31：返工已删除；做完没交片的话由闲着的制作组员工自动精修（先修崩坏，再小幅加分）。
                // v0.32：没有质量部时只给崩坏档，不给剩几处（ScoreText.Breakdowns）。
                if (ep.Processes.All(p => p.IsCompleted))
                {
                    int polish = ep.Processes.Sum(p => p.PolishScore);
                    int repaired = ep.Processes.Sum(p => p.Repaired);
                    panel.Add(Label($"已做完，等交片。闲着的人会自动精修：已修好 {repaired} 处，现在{ScoreText.Breakdowns(s, ep)}，精修加分 {polish}。", "dim", "small", "wrap-text"));
                }
            }

            return panel;
        }

        private VisualElement BuildOutsourcing(GameState s, AnimeWork work)
        {
            VisualElement panel = Panel("外包与加班（按工序）");
            foreach (ProcessDef def in s.Data.Processes)
            {
                List<OutsourcerDef> candidates = s.Data.Outsourcers.Where(o => o.Processes.Contains(def.Id)).ToList();
                OutsourcingOrder? order = work.Outsourcing.Find(o => o.ProcessId == def.Id);
                VisualElement row = Row();
                row.Add(Cell(def.Name, 70, "left"));
                string pid = def.Id;
                row.Add(Toggle("加班", s.OvertimeProcessIds.Contains(pid), on =>
                {
                    _session.Apply(new SetOvertimeCommand { Target = pid, On = on });
                    Refresh();
                }));

                if (candidates.Count == 0)
                {
                    row.Add(Label("（没有外包公司接这道工序）", "dim"));
                    panel.Add(row);
                    continue;
                }

                if (!_outsourceDraft.TryGetValue(pid, out (int Outsourcer, int Share) draft))
                {
                    draft = (order == null ? 0 : candidates.FindIndex(o => o.Id == order.OutsourcerId) + 1, order?.SharePermille ?? 500);
                }

                var names = new List<string> { "不外包" };
                names.AddRange(candidates.Select(o => $"{o.Name}（质量 {o.Quality}）"));
                Label quote = Label("", "dim");
                void UpdateQuote()
                {
                    (int o, int share) = _outsourceDraft.TryGetValue(pid, out var d2) ? d2 : draft;
                    quote.text = o == 0 ? "" : $"预计最多约 {EconomySystem.QuoteProcessOutsourcing(s, work, pid, candidates[o - 1], share)} 万";
                }

                DropdownField pick = Dropdown("", names, draft.Outsourcer, k =>
                {
                    _outsourceDraft[pid] = (k, _outsourceDraft.TryGetValue(pid, out var d0) ? d0.Share : draft.Share);
                    UpdateQuote();
                });
                pick.style.width = 180;
                row.Add(pick);
                SliderInt share = Slider("比例%", 10, 100, draft.Share / 10, v =>
                {
                    _outsourceDraft[pid] = (_outsourceDraft.TryGetValue(pid, out var d0) ? d0.Outsourcer : draft.Outsourcer, v / 10 * 100);
                    UpdateQuote();
                });
                share.style.width = 260;
                row.Add(share);
                UpdateQuote();
                row.Add(Button("应用", () =>
                {
                    (int o, int share) = _outsourceDraft.TryGetValue(pid, out var d1) ? d1 : draft;
                    _session.Apply(new SetOutsourcingCommand { WorkId = work.Id, ProcessId = pid, OutsourcerId = o == 0 ? string.Empty : candidates[o - 1].Id, SharePermille = share });
                    _outsourceDraft.Remove(pid);
                    Refresh();
                }));
                row.Add(quote);
                row.Add(Label(order == null ? "当前：不外包" : $"当前：{s.Data.GetOutsourcer(order.OutsourcerId)?.Name} {order.SharePermille / 10}%", "dim"));
                panel.Add(row);
            }

            panel.Add(Label("外包不是提前备好的：外包公司和自家人走同一条时间线，每周有产能上限，按每周实际做完的量扣钱；质量看公司。" +
                $"比例 = 每话这道工序交给外包的份额。加班在这里按工序开：参与这道工序的人都加班，产能提高、工资按 {s.Data.Balance.OvertimePayMultiplier / 10}% 发、疲劳累积。",
                "dim", "small", "wrap-text"));
            return panel;
        }
    }
}
