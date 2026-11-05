using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Content;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;

namespace AnimeStudio.Unity
{
    /// <summary>
    /// 点击测试（exe 加 -uitest 报告文件）：按按钮上的文字找到真实按钮并点击，走一遍从开局到续作的主流程，
    /// 每一步检查 Core 状态有没有按预期变化。验证的是界面接线（按钮 → Command），数值规则由 Core 单元测试负责。
    /// </summary>
    public sealed partial class GameUI
    {
        private readonly List<string> _smoke = new List<string>();
        private int _smokeFail;

        public int RunClickTest(string reportFile)
        {
            try
            {
                ClickFlow();
            }
            catch (Exception e)
            {
                Check(false, "异常：" + e);
            }

            _smoke.Add($"== 合计：{_smoke.Count} 项，失败 {_smokeFail} 项");
            File.WriteAllLines(reportFile, _smoke);
            return _smokeFail;
        }

        private void ClickFlow()
        {
            GameSession.SavePath = Path.Combine(Path.GetTempPath(), "sim-uitest-save.json");
            Refresh();
            Check(_newStart == StartType.Mid, "开局：默认中等工作室（v0.24）");
            Find<DropdownField>(d => d.label == "开局").index = 2; // 老牌工作室（点击流程沿用 19 人）
            Click("开始！");
            Check(_session.Started && _session.State.Employees.Count == 19 && !_session.State.Teams.Exists(t => t.DepartmentTypeId == "core:promo-dept"),
                "开局：老牌工作室 19 人，不送宣传部（v0.29）");
            Check(Find<Label>(l => l.text.StartsWith("银行额度 ")) != null, "顶栏：显示银行额度（v0.29）");

            // v0.24 人才市场：开局就有候选人；招一个人进一号团队。
            Click("人才市场");
            Check(_page == Page.Talent && _session.State.Candidates.Count > 0 && Find<Label>(l => l.text.StartsWith("业界名气：")) != null, "人才市场：开局就有候选人与名气");
            Click("招聘", enabledOnly: true);
            Check(_session.State.Employees.Count == 20, "人才市场：招聘一名候选人");

            // v0.40：质量部 / 人力部要研究，培训班要先有人力部（按钮带锁）。测试直接记人力部已研究，建人力部后再开培训班。
            Click("专业部门");
            Check(Find<Button>(b => b.text.StartsWith("未解锁 培训班"))?.enabledSelf == false && Find<Button>(b => b.text.StartsWith("未解锁 质量部")) != null,
                "专业部门：质量部要研究、培训班要先有人力部（v0.40）");
            _session.State.Research!.Done.Add(_session.State.Data.Research.First(r => r.Kind == ResearchKinds.Department && r.Target.EndsWith("hr-dept")).Id);
            Refresh();
            Click("+ 人力部", prefix: true);
            Check(_session.State.Teams.Exists(t => CoverageSystem.IsKind(_session.State, t, CoverageSystem.Hr)) && Find<Label>(l => l.text.StartsWith("覆盖率 ")) != null
                && Find<Button>(b => b.name == "start-headhunt") != null, "人力部：建造后显示覆盖率条和猎头（v0.40）");

            // v0.24.1 培养室（v0.40 培训班）：在专业部门页建，带课程选择。
            long fundsBefore = _session.State.Funds;
            Click("+ 培训班", prefix: true);
            Check(_session.State.Teams.Exists(t => GrowthSystem.IsTrainingRoom(_session.State, t)) && _session.State.Funds < fundsBefore
                && Find<DropdownField>(d => d.label == "课程") != null, "培训班：建造（花建造费）并显示课程选择（v0.24.1）");

            // v0.34 研究：专业部门页建研究部；研究页开始研究一项，进队列第一项。
            Click("+ 研究部", prefix: true);
            Check(ResearchSystem.HasDepartment(_session.State), "研究：专业部门页建研究部（v0.34）");
            Click("研究");
            Check(_page == Page.Research && Find<Label>(l => l.text.StartsWith("本周研究点 ")) != null, "研究：研究页显示研究点与工艺代");
            Click("开始研究", enabledOnly: true);
            Check(_session.State.Research!.Queue.Count == 1, "研究：开始研究一项，进队列");

            Click("企划");
            Check(_plan?.Forecast != null && Find<Label>(l => l.text.StartsWith("按这个团队，开播前大约能做完")) != null, "企划：自动给出「开播前大约能做完几话」");
            Click("详细试跑");
            Check(Find<Label>(l => l.text == "详细试跑") != null, "企划：展开详细试跑");
            // v0.38 人物：捏人卡列出命中的适配；一键随机换人设；关系类型默认百合。
            Check(_plan!.Cast.All(m => m.Design.PersonalityId.Length > 0) && Find<Label>(l => l.text.StartsWith("适配度 ")) != null, "企划：默认角色有人设，卡面列出命中的适配（v0.38）");
            Check(Find<DropdownField>(d => d.name == "relation")?.value == "百合", "企划：关系类型声明默认百合（v0.38）");
            CharacterDesign before0 = _plan.Cast[3].Design;
            ClickIn(Find<TextField>(t => t.value == _plan.Cast[3].Name)!.parent, "随机");
            Check(!ReferenceEquals(before0, _plan.Cast[3].Design) && CreateWorkCommand.DesignError(_session.State.Data, _plan.Cast[3].Design) == null, "企划：一键随机换出合法人设（v0.38）");
            Check(Find<Label>(l => l.text.StartsWith("深夜档：")) != null, "企划：播出时段默认深夜档，带说明（v0.22）");
            // v0.35：题材改下拉，只列研究过的；副题材 2 选上再清掉
            DropdownField mainGenre = Find<DropdownField>(d => d.name == "main-element")!;
            Check(mainGenre != null && mainGenre.choices.Count == ResearchSystem.GenresKnown(_session.State) && mainGenre.choices.All(c => c.Contains(" · ")),
                "企划：主题材下拉只列研究过的题材，带大类（v0.35）");
            int before = _plan!.Elements.Count;
            DropdownField sub2 = Find<DropdownField>(d => d.label == "副题材 2")!;
            sub2.index = 1;
            Check(_plan.Elements.Count == before + 1 && _plan.Elements.Distinct().Count() == _plan.Elements.Count, "企划：副题材下拉加一个题材，不重复");
            Find<DropdownField>(d => d.label == "副题材 2")!.index = 0;
            Check(_plan.Elements.Count == before, "企划：副题材选「（无）」清掉");

            // v0.36 看点：主内核下拉选一个；技法下拉加一个（开局自带的技法），描述里带形态。
            DropdownField mainTheme = Find<DropdownField>(d => d.name == "main-theme")!;
            Check(mainTheme != null && mainTheme.choices.Count > 1, "企划：主内核下拉列出开局自带的内核（v0.36）");
            mainTheme.index = 1;
            Check(_plan.Themes.Count == 1, "企划：选了主内核");
            DropdownField addTechnique = Find<DropdownField>(d => d.name == "add-technique")!;
            Check(addTechnique != null && addTechnique.choices.Count > 1, "企划：技法下拉列出开局自带的技法（v0.36）");
            addTechnique.index = 1;
            Check(_plan.Techniques.Count == 1 && Find<Label>(l => l.text.StartsWith("技法 1/8 栏")) != null, "企划：加一个技法，栏位 1/8");

            // v0.37 机制组：第三集反转（创意技法，开局要研究；这里临时记成研究过）→ 第 3 话固定成反转回；去掉后恢复。
            ResearchState research = _session.State.Research!;
            const string twistItem = "core:tech-episode3-twist";
            bool hadTwist = research.Done.Contains(twistItem);
            if (!hadTwist) research.Done.Add(twistItem);
            _plan.Techniques.Add("core:episode3-twist");
            Refresh();
            Check(Find<Label>(l => l.text == "反转回（技法固定）") != null && Find<Label>(l => l.text.StartsWith("机制") || l.text.Contains("· 机制 ·")) != null,
                "企划：选第三集反转，第 3 话固定成反转回，技法写明机制（v0.37）");
            _plan.Techniques.Remove("core:episode3-twist");
            if (!hadTwist) research.Done.Remove(twistItem);
            Refresh();

            // v0.25 制作规格：24 话预设能试跑；整部 / 单话预算档；回到 12 话、第 1 话精良再开工。
            Click("两季度（24 话）");
            Check(_plan!.Episodes.Count == 24 && Find<Label>(l => l.text.StartsWith("按这个团队，开播前大约能做完")) != null,
                "企划：两季度 24 话预设，试跑能跑完（v0.25）");
            Click("精良");
            Check(_plan.Budget == "premium" && Find<Label>(l => l.text.StartsWith("按这个预算，总工作量比标准 +")) != null,
                "企划：整部改成精良，提示工作量多了多少");
            Click("套用通用模板（12 话）");
            Check(_plan.Episodes.Count == 12 && _plan.Budget == "premium", "企划：换模板不动整部预算档（v0.31 整部一档）");
            Click("标准");
            Click("开工！");
            Check(_session.State.Works.Count == 1 && _page == Page.Board, "企划：开工后建好作品并跳到看板");
            AnimeWork work = _session.State.Works[0];

            Episode ep10 = work.Episodes.First(e => e.EpisodeNo == 10);
            _boardEpisodeId = ep10.EpisodeId;
            Refresh();
            DropdownField type = Find<DropdownField>(d => d.label == "话型");
            type.value = "泳装回";
            Click("换卡");
            Check(ep10.EpisodeTypeId == "core:swimsuit", "看板：第 10 话换成泳装回");
            Check(work.BudgetTier == null && !_root.Query<Button>().ToList().Any(b => b.text == "剧场级"), "看板：预算档整部锁定，看板上不能逐话改（v0.31）");

            VisualElement row = Find<Label>(l => l.text == "作画" && l.ClassListContains("cell") && l.parent.Q<DropdownField>() != null).parent;
            DropdownField outsource = row.Q<DropdownField>();
            outsource.index = 1;
            ClickIn(row, "应用");
            Check(work.Outsourcing.Any(o => o.ProcessId == "animation"), "看板：作画外包已设置");

            Click("声优");
            Click("选角");
            string rookie = VoicePoolSystem.Active(_session.State).OrderBy(v => VoiceSystem.Fame(_session.State, v)).ThenBy(v => v.Id).First().Id;
            _voiceActorId = rookie;
            _offerFee = 0;
            Refresh();
            SliderInt offerSlider = Find<SliderInt>(x => x.label == "出价（万/话）");
            offerSlider.value = offerSlider.highValue;
            Check(Find<Label>(l => l.text.StartsWith("出价 ") && l.text.Contains("要价的 ") && !l.text.Contains("要价的 100%")) != null,
                "声优：出价加价后百分比如实显示（不再被取整回 100%）");
            int logBefore = _session.Log.Count;
            Click("开谈");
            Check(_session.Log.Skip(logBefore).Any(l => l.Text.Contains("【声优】")), "声优：谈判有结果消息");

            Click("专业部门");
            long fundsBeforeDept = _session.State.Funds;
            Click("+ 作画部", prefix: true); // v0.29：按钮带建造费「+ 作画部（200 万）」
            Team dept = _session.State.Teams.Last();
            Check(dept.IsDepartment && dept.Name == "作画部 1" && _session.State.Funds < fundsBeforeDept, "部门：新建作画部（花建造费），默认名「作画部 1」");
            Click("+ 作画部", prefix: true);
            Check(_session.State.Teams.Last().Name == "作画部 2", "部门：再建一个叫「作画部 2」");
            Click("团队");
            foreach (Employee e in _session.State.Employees.Where(e => e.JobId == "key-animator").Take(2).ToList())
            {
                VisualElement member = Find<Label>(l => l.text == e.Name && l.ClassListContains("cell")).parent;
                member.Q<DropdownField>(className: "move").value = dept.Name;
            }

            Check(_session.State.Employees.Count(e => e.TeamId == dept.Id) == 2, "团队：两名原画调进作画部");

            Click("专业部门");
            Invoke(_root.Query<Button>(className: "chip").ToList().FirstOrDefault(b => b.text == "12" && b.enabledInHierarchy), "话号 12");
            Check(_root.Query<Button>(className: "chip-on").ToList().Count == 1, "部门：话号按钮选中后高亮，且不串到其他工程包");
            Click("下单", enabledOnly: true);
            Check(_session.State.DepartmentJobs.Count == 1, "部门：下单一个工程包");

            // v0.29：宣传部要自己建、自己招宣传（建在专业部门页；招人走同一条 HireCommand，人才市场页的点击流程上面测过了）。
            Click("宣传");
            Check(Find<Label>(l => l.text.Contains("要先建「宣传部」")) != null, "宣传：没有宣传部时提示要先建（v0.29）");
            Click("专业部门");
            Click("+ 宣传部", prefix: true);
            Team promo = _session.State.Teams.Last();
            Check(promo.DepartmentTypeId == "core:promo-dept", "部门：建宣传部（v0.29）");
            foreach (TalentCandidate c in _session.State.Candidates.Where(c => c.Employee.JobId == "promoter").OrderBy(c => c.Id).Take(2).ToList())
            {
                _session.Apply(new HireCommand { CandidateId = c.Id, TeamId = promo.Id, Premium = TalentSystem.ReputationGap(_session.State, c) == 1 });
            }

            Check(_session.State.Employees.Any(e => e.TeamId == promo.Id), "部门：宣传部招到宣传");

            // v0.23 宣传：设宣传定位、下制作公告。
            Click("宣传");
            Check(_page == Page.Promotion && Find<DropdownField>(d => d.label == "宣传成（关系）") != null, "宣传：宣传计划（目标人群 / 定位 / 主推角色）");
            Find<DropdownField>(d => d.label == "宣传成（关系）").index = 4; // 百合
            Check(work.Promotion?.ClaimRelation == RelationIds.Yuri, "宣传：宣传定位设为百合");
            VisualElement magazine = Find<Label>(l => l.text.StartsWith("杂志专访")).parent;
            Check(magazine.Q<Label>("promo-preview")?.text.Contains("预计首话 +") == true, "宣传：宣传包下单前显示预计首话观众 / 期待（v0.23.2）");
            Check(Find<Label>(l => l.text.StartsWith("开播前期待")) != null && _root.Query<Label>().ToList().All(l => !l.text.Contains("知名度")),
                "宣传：效果栏用看板同一个热度块，不显示知名度（v0.23.2）");
            ClickIn(magazine, "下单");
            Check(_session.State.DepartmentJobs.Any(j => j.PackageId.EndsWith("promo-magazine")), "宣传：宣传部开始做杂志专访");

            Click("存档");
            int week = _session.State.WeekIndex;
            Click("读档");
            Check(_session.State.WeekIndex == week && _session.State.Works.Count == 1, "存档 / 读档：周数与作品一致");

            PlayToSequel();

            foreach ((Page page, string name) in NavItems)
            {
                Click(name);
                Check(_page == page, $"导航：{name}");
            }
        }

        /// <summary>一路「播到有事」，见到弹窗就点第一个选项，直到完结并做第二季。</summary>
        private void PlayToSequel()
        {
            int popups = 0;
            for (int guard = 0; guard < 400 && _session.State.Works.Count < 2; guard++)
            {
                Refresh();
                if (_session.State.PendingDecisions.Count > 0) { Click("延期一周", prefix: true); popups++; continue; }
                if (_session.NextIncident() != null) { ClickFirst("choice"); popups++; continue; }
                if (_session.EvaluatedQueue.Count > 0) { Click("做第二季"); continue; }
                if (_page == Page.Plan && _plan != null && _plan.SourceIpId > 0) { Click("开工！"); continue; } // v0.21：续作走企划页
                if (_session.ShowAiringCards && _session.AiredQueue.Count > 0) { Click("关闭"); popups++; continue; }
                Click("播到有事 ▶▶");
            }

            Check(_session.State.Works[0].Evaluated, $"播出：第一部完结（处理弹窗 {popups} 个）");
            Check(_session.State.Works.Count == 2 && _session.State.Works[1].Cast.Count == _session.State.Works[0].Cast.Count, "结算：做第二季，演员表沿用");
            Check(_session.State.Works.Count == 2 && _session.State.Works[1].IpId == _session.State.Works[0].IpId && _session.State.Works[1].SeasonNo == 2, "续作：同一个 IP，第 2 部");
            Check(ScoreText.Audience(_session.State, _session.State.Works[0]).Contains("观众眼中："), "完结：揭晓观众眼中的类型（v0.22）");

            // v0.23.2：报表的观众柱状图，选中一话列出口碑原因（与 Core 的口碑因子同源）。
            Episode firstAired = _session.State.Works[0].Episodes.Where(e => e.Viewers > 0).OrderBy(e => e.AirSlot).First();
            Click("报表");
            _heatPickEpisodeId = firstAired.EpisodeId;
            Refresh();
            Check(_root.Q<VisualElement>($"heat-bar-{firstAired.EpisodeId}") != null
                && Find<Label>(l => l.text.Contains("口碑 → 下一话") && l.text.Contains(ScoreText.WomReasons(firstAired))) != null,
                "报表：点观众柱子显示这一话口碑为什么涨跌（v0.23.2）");
            _heatPickEpisodeId = 0;

            // v0.39 部门升级：录音棚并入音响部，在音响部面板建（花建造费，之后显示「✔」）。
            Click("专业部门");
            Click("+ 音响部", prefix: true);
            Team sound = _session.State.Teams.Last();
            long fundsBeforeRoom = _session.State.Funds;
            Button? buildRoom = _root.Query<Button>().ToList().FirstOrDefault(b => b.name == "build-upgrade-recording-studio");
            if (DepartmentSystem.ValidateUpgrade(_session.State, sound.Id, "recording-studio") == null)
            {
                Invoke(buildRoom, "建录音棚");
                Check(DepartmentSystem.HasUpgrade(_session.State, "recording-studio") && _session.State.Funds < fundsBeforeRoom, "部门升级：音响部面板建录音棚，扣建造费");
            }
            else
            {
                Check(buildRoom != null && !buildRoom.enabledInHierarchy && !DepartmentSystem.HasUpgrade(_session.State, "recording-studio"), "部门升级：钱不够时建录音棚按钮置灰");
            }

            // v0.41 市场部 + 周边：没有市场部时周边页提示；记市场部已研究、建市场部、调一个人进去，周边页能开线。
            Click("周边");
            Check(_page == Page.Merch && Find<Label>(l => l.text.StartsWith("出周边要先有市场部")) != null, "周边：没有市场部时提示要先建（v0.41）");
            Click("专业部门");
            _session.State.Research!.Done.Add(_session.State.Data.Research.First(r => r.Kind == ResearchKinds.Department && r.Target.EndsWith("market-dept")).Id);
            Refresh();
            Click("+ 市场部", prefix: true);
            Team marketTeam = _session.State.Teams.Last();
            Employee marketer = _session.State.Employees.First(e => e.TeamId == Team.StartingTeamId);
            _session.Apply(new MoveEmployeeToTeamCommand { EmployeeId = marketer.Id, TeamId = marketTeam.Id });
            Refresh();
            Check(CoverageSystem.IsKind(_session.State, marketTeam, CoverageSystem.Market) && Find<Button>(b => b.name == "go-merch") != null, "市场部：建造后显示覆盖率条和周边入口（v0.41）");
            Check(Find<Button>(b => b.name == "start-biz-dev") != null, "市场部：商务拓展下单按钮（v0.42）");
            Invoke(Find<Button>(b => b.name == "go-merch"), "去周边页");
            Button openLine = Find<Button>(b => b.name == "open-merch-line");
            Check(_page == Page.Merch && openLine != null && Find<Label>(l => l.text.StartsWith("售价 ")) != null, "周边：开线面板给成本和预计销量区间（v0.41）");
            if (openLine!.enabledInHierarchy)
            {
                Invoke(openLine, "开线");
                Check(_session.State.MerchLines.Count == 1, "周边：开一条线（v0.41）");
            }

            // v0.42 版权合作：周边页有合作面板；有能收邀约的 IP 时（这一季没来就手工挂一份）签下一份，授权金到账。
            Check(Find<VisualElement>(v => v.name == "collab") != null, "周边：版权合作面板（v0.42）");
            IpRecord? collabIp = MerchSystem.EligibleIps(_session.State).FirstOrDefault();
            if (collabIp != null)
            {
                if (_session.State.CollabOffers.Count == 0)
                {
                    _session.State.CollabOffers.Add(new CollabDeal
                    {
                        Id = _session.State.NextCollabId++, IpId = collabIp.Id, Kind = "novel", Partner = "冒烟测试文库", Tier = "mid", Fee = 30, SharePermille = 50,
                        TermWeeks = 52, ExpiresWeek = _session.State.WeekIndex + 4,
                    });
                }

                Refresh();
                int deals = _session.State.CollabDeals.Count;
                long funds = _session.State.Funds;
                long fee = _session.State.CollabOffers[0].Fee;
                Invoke(Find<Button>(b => b.name == "accept-collab" && b.enabledInHierarchy), "签");
                Check(_session.State.CollabDeals.Count == deals + 1 && _session.State.Funds == funds + fee, "版权合作：签下邀约，授权金到账（v0.42）");
            }

            // v0.27 业界：对手工作室排名里有我们自己，本季有对手新番。
            Click("业界");
            Check(_page == Page.Industry && Find<Label>(l => l.text.EndsWith("（我们）")) != null
                && Find<Label>(l => l.text.Contains("季新番（")) != null, "业界：对手工作室排名（含我们）与新番发行表");
            // v0.27.2：本年潮流公告。
            Check(Find<Label>(l => l.text.Contains("年潮流：")) != null, "业界：本年潮流");
            // 比赛版：AI 制片顾问面板（默认回放模式，打包版也启用）。
            Check(Find<Label>(l => l.text == "AI 制片顾问") != null && Find<Button>(b => b.text == "问顾问") != null, "业界：AI 制片顾问面板");
            // 比赛版：cilicili 有播出的话时，评论区上方有「让 AI 观众看这一话」，点了之后进入流式状态（结果异步回来，这里只验入口）。
            AnimeWork? airedWork = _session.State.Works.LastOrDefault(w => w.Episodes.Any(e => e.DeliveryStatus == DeliveryStatus.Aired));
            if (airedWork != null)
            {
                // 默认显示最后一部，可能还没开播，先选中有播出话的那部
                _ciliWorkId = airedWork.Id;
                _ciliEpisodeId = 0;
                Go(Page.Cilicili);
                Button? watch = _root.Query<Button>().ToList().FirstOrDefault(b => b.text == "让 AI 观众看这一话");
                Check(watch != null, watch != null ? "cilicili：AI 观众入口" : $"cilicili：AI 观众入口（{(_aiProblem.Length > 0 ? _aiProblem : "没找到按钮")}）");
                if (watch != null)
                {
                    Invoke(watch, "让 AI 观众看这一话");
                    Check(Find<Label>(l => l.text.StartsWith("AI 观众正在看这一话")) != null && Find<Label>(l => l.text == "AI 思考") != null,
                        "cilicili：点下后显示进度与「AI 思考」面板");
                }
            }

            // v0.21 作品库：两部作品在同一个 IP 下；版权市场有原作可以改编。
            Click("作品库");
            Check(_page == Page.Library && _session.State.RightsOffers.Count > 0, "作品库：显示 IP 与版权市场");
            Check(Find<Label>(l => l.text.StartsWith("角色（")) != null && Find<Label>(l => l.text.Contains("第 1 部 主角")) != null,
                "作品库：IP 下列出角色、人气与出场履历（v0.22.2）");
            // 资金不够时按钮置灰，直接走同一个入口（资金够不够只影响开工，不影响立项页）。
            if (_root.Query<Button>().ToList().Any(x => x.text == "改编立项" && x.enabledInHierarchy)) Click("改编立项", enabledOnly: true);
            else StartAdaptation(_session.State.RightsOffers[0]);
            Check(_page == Page.Plan && _plan != null && _plan.RightsOfferId > 0, "版权市场：改编立项跳到企划页并锁定原作");

            // v0.26 委托公告板：看委托书、接下一单 → 企划页按委托书锁定要求，开工后作品挂上委托（承包）。
            Click("企划");
            Click("委托公告板", prefix: true);
            Check(_showCommissions && Find<Label>(l => l.text.StartsWith("制作费 ")) != null, "委托公告板：展开后能看到委托书（制作费 / 要求 / 条款）");
            Commission? pick = _session.State.Commissions.FirstOrDefault(c => c.MinReputation <= TalentSystem.Reputation(_session.State));
            if (pick != null)
            {
                Invoke(_root.Query<Button>().ToList().FirstOrDefault(b => b.name == $"accept-commission-{pick.Id}"), "接下这单");
                Check(_plan != null && _plan.CommissionId == pick.Id && _plan.Episodes.Count(e => e != EpisodeTypeIds.Recap) == pick.Episodes
                    && Find<Label>(l => l.text.StartsWith("委托要求")) != null, "委托：接下后企划页按委托书锁定话数、显示要求核对");
                int works = _session.State.Works.Count;
                string? error = _session.Apply(_plan!.ToCommand(_session.State.WeekIndex));
                Check(error != null || _session.State.Works.Count == works + 1 && _session.State.Works.Last().Commission != null,
                    $"委托：开工后作品是承包（{error ?? "已签约"}）");
            }
        }

        private void Check(bool ok, string what)
        {
            _smoke.Add((ok ? "通过  " : "失败  ") + what);
            if (!ok) _smokeFail++;
        }

        private T Find<T>(Func<T, bool> match) where T : VisualElement =>
            _root.Query<T>().ToList().FirstOrDefault(match) ?? throw new InvalidOperationException($"找不到控件 {typeof(T).Name}");

        private void Click(string text, bool enabledOnly = false, bool prefix = false)
        {
            Button? b = _root.Query<Button>().ToList().FirstOrDefault(x =>
                (prefix ? x.text.StartsWith(text) : x.text == text) && (!enabledOnly || x.enabledInHierarchy));
            Invoke(b, text);
        }

        private void ClickIn(VisualElement scope, string text) => Invoke(scope.Query<Button>().ToList().FirstOrDefault(x => x.text == text), text);

        /// <summary>点第一个能点的（v0.28：条件不满足的选项是灰的，玩家点不了，测试也不点）。</summary>
        private void ClickFirst(string cls) =>
            Invoke(_root.Query<Button>(className: cls).ToList().FirstOrDefault(b => b.enabledSelf), "." + cls);

        private void Invoke(Button? b, string text)
        {
            if (b?.userData is Action action)
            {
                action();
                return;
            }

            throw new InvalidOperationException($"找不到按钮「{text}」");
        }
    }
}
