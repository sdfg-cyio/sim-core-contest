using System.Collections.Generic;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using UnityEngine.UIElements;
using static AnimeStudio.Unity.UiKit;

namespace AnimeStudio.Unity
{
    /// <summary>专业部门：新建部门、工程包菜单（投预算和周数给作品做专项）、外单。</summary>
    public sealed partial class GameUI
    {
        private int _pkgWorkId;

        /// <summary>每个（部门, 工程包）各自的选话草稿，互不串。</summary>
        private readonly Dictionary<(int TeamId, string PackageId), List<int>> _pkgEpisodes = new Dictionary<(int, string), List<int>>();

        /// <summary>角色目标的包（角色歌）各自选中的角色。</summary>
        private readonly Dictionary<(int TeamId, string PackageId), int> _pkgCharacter = new Dictionary<(int, string), int>();

        private List<int> PackageDraft(int teamId, string packageId)
        {
            if (!_pkgEpisodes.TryGetValue((teamId, packageId), out List<int>? list))
            {
                list = new List<int>();
                _pkgEpisodes[(teamId, packageId)] = list;
            }

            return list;
        }

        private VisualElement BuildDepartment()
        {
            GameState s = _session.State;
            VisualElement page = Col();
            page.Add(Label("专业部门", "h1"));

            VisualElement create = Panel("新建部门");
            VisualElement row = Row("wrap");
            foreach (DepartmentDef def in s.Data.Departments)
            {
                string id = def.Id;
                string name = def.Name;
                long cost = EraSystem.Cost(s, def.BuildCost);
                string? locked = CoverageSystem.Unlock(s, def); // v0.40：质量部 / 人力部要研究；培训班要先有人力部
                Button add = Button((locked != null ? "未解锁 " : "+ ") + (cost > 0 ? $"{name}（{cost} 万）" : name), () =>
                {
                    _session.Apply(new CreateDepartmentCommand { DepartmentTypeId = id, TeamName = RenameTeamCommand.NextFreeName(s, name), RoomCapacity = 6 });
                    Refresh();
                });
                add.SetEnabled(locked == null);
                if (locked != null)
                {
                    add.tooltip = locked;
                }

                row.Add(add);
            }

            create.Add(row);
            create.Add(Label("部门是一间独立的房间，只收对口职种（在「团队」页把人调进来）。部门不接整部作品，只接工程包和外单：平时靠外单养活自己，自家作品需要时再给加成。", "dim", "small", "wrap-text"));
            page.Add(create);

            foreach (Team team in s.Teams.Where(t => t.IsDepartment))
            {
                page.Add(BuildDepartmentPanel(s, team));
            }

            return page;
        }

        private static readonly string[] CourseOptions =
            { Dimensions.Animation, Dimensions.Direction, Dimensions.Script, Dimensions.Visual, Dimensions.Sound,
              Dimensions.Social, Dimensions.Research, Dimensions.Management, GrowthSystem.Refresher, CoverageSystem.PotentialCourse };

        /// <summary>
        /// 培养室 / 培训班（v0.24.1；v0.40 开研究的局归人力部管）：课程方向、档次、学员进度。学员不干活、只发一半工资，一期结业回原团队。
        /// 能练到多少不显示（天赋上限隐藏），结业时只报「作画 41 → 52」；潜力课不报数。
        /// </summary>
        private VisualElement BuildTrainingPanel(GameState s, Team team)
        {
            TalentBalanceDef t = s.Data.Balance.Talent;
            List<Employee> members = s.Employees.Where(e => e.TeamId == team.Id).ToList();
            VisualElement panel = Panel($"{team.Name} · {members.Count}/{team.RoomCapacity} 人");
            panel.Add(RenameRow(team));
            int index = System.Math.Max(0, System.Array.IndexOf(CourseOptions, team.Course));
            int tid = team.Id;
            panel.Add(Dropdown("课程", CourseOptions.Select(TalentSystem.DimensionName).ToList(), index, k =>
            {
                _session.Apply(new SetCourseCommand { TeamId = tid, Course = CourseOptions[k] });
                Refresh();
            }));

            // v0.27.4：档次 = 花钱买时间（学费 / 经验倍率 / 周数），没有讲师，一直练到天赋上限。
            TrainingTierDef? tier = GrowthSystem.TierOf(s, team);
            int weeks = GrowthSystem.TrainingWeeks(s, team);
            if (t.TrainingTiers.Count > 0)
            {
                int tierIndex = System.Math.Max(0, t.TrainingTiers.IndexOf(tier!));
                panel.Add(Dropdown("档次", t.TrainingTiers.Select(x => $"{x.Name}（每人每周 {EraSystem.Cost(s, x.Fee)} 万 · {x.Weeks} 周 · 成长 ×{x.Exp / 100 / 10.0:0.#}）").ToList(),
                    tierIndex, k =>
                    {
                        _session.Apply(new SetCourseTierCommand { TeamId = tid, Tier = t.TrainingTiers[k].Id });
                        Refresh();
                    }));
            }

            string course = team.Course ?? Dimensions.Animation;
            if (course == GrowthSystem.Refresher)
            {
                panel.Add(Label($"进修：入行 {t.RefresherYears} 年以上的老手每进修 {t.RefresherWeeks} 周，抵消一年「手生」。不涨技能。", "dim", "small", "wrap-text"));
            }
            else if (course == CoverageSystem.PotentialCourse)
            {
                panel.Add(Label("潜力课（只有名师班）：结业时主技能的天赋上限往上抬一截，同一个人每多上一次抬得越少。不涨技能。", "dim", "small", "wrap-text"));
            }

            foreach (Employee e in members)
            {
                string skill = course == GrowthSystem.Refresher ? $"入行 {GrowthSystem.CareerYears(s, e)} 年"
                    : course == CoverageSystem.PotentialCourse ? $"上过 {e.PotentialClasses} 次"
                    : $"{TalentSystem.DimensionName(course)} {e.TrainingStartSkill} → {e.Skills.Get(course)}";
                panel.Add(Label($"· {e.Name}（{s.Data.GetJob(e.JobId)?.Name}）{skill} · 第 {e.TrainingWeeks}/{weeks} 周", "small"));
            }

            if (members.Count == 0)
            {
                panel.Add(Label("还没有学员。在「团队」页把人调进来，或在「人才市场」直接招进培训班。", "dim"));
            }

            panel.Add(Label($"学员不做本社作品、工资只发 {t.TrainingPay / 10}%，另按档次交学费；{weeks} 周后结业回原来的团队（忠诚 +）。" +
                "档次越高越贵、练得越快；一直练到这个人的天赋上限为止（上限看不见，练不动了就是到顶了）。练出来的人会要求加薪。", "dim", "small", "wrap-text"));
            return panel;
        }

        private VisualElement BuildDepartmentPanel(GameState s, Team team)
        {
            if (GrowthSystem.IsTrainingRoom(s, team))
            {
                return BuildTrainingPanel(s, team);
            }

            DepartmentDef? def = s.Data.GetDepartment(team.DepartmentTypeId!);
            List<Employee> members = s.Employees.Where(e => e.TeamId == team.Id).ToList();
            if (def != null && def.Coverage.Length > 0)
            {
                return BuildCoveragePanel(s, team, def, members); // v0.40 质量部 / 人力部
            }

            int free = DepartmentSystem.FreeMembers(s, team).Count;
            VisualElement panel = Panel($"{team.Name} · {members.Count}/{team.RoomCapacity} 人（空闲 {free}）");
            panel.Add(RenameRow(team));
            if (def != null)
            {
                panel.Add(Label($"收：{string.Join("、", def.Jobs.Select(j => s.Data.GetJob(j)?.Name ?? j))}", "dim", "small"));
                if (def.SkillDimension == Dimensions.Sound)
                {
                    // v0.27 试玩反馈 F3：音响部 = 自家音響監督，所有作品的声音维度按它算。
                    int? director = QualitySystem.SoundDirectorSkill(s);
                    panel.Add(Label(director != null
                        ? $"音響監督：所有作品的声音维度按本部门最高声音技能 {director} 算（没有音响部时外包给音响公司，固定 {s.Data.Balance.OutsourcedQuality}）。"
                        : $"还没有人：声音维度仍外包给音响公司（固定 {s.Data.Balance.OutsourcedQuality}）。", "small", "wrap-text"));
                }

                // v0.39：部门升级（录音棚并入音响部）。
                foreach (DepartmentUpgradeDef up in def.Upgrades)
                {
                    panel.Add(BuildUpgradeRow(s, team, up));
                }
            }

            foreach (DepartmentJob job in s.DepartmentJobs.Where(j => j.TeamId == team.Id && !j.Completed))
            {
                panel.Add(BuildJobRow(s, team, job));
            }

            foreach (ExternalOffer offer in s.ExternalOffers.Where(o => o.TeamId == team.Id))
            {
                VisualElement row = Row();
                string name = offer.JobId.Length > 0 ? DepartmentSystem.OfferName(s, team, offer.JobId) : s.Data.GetPackage(offer.PackageId)?.Name ?? offer.PackageId;
                row.Add(Label($"【外单】「{name}」{offer.Staff} 人 × {offer.Weeks} 周 · 报酬 {offer.Payout}万 · W{offer.ExpiresWeek} 前答复" + (offer.BusySeason ? "（旺季）" : "")));
                int oid = offer.Id;
                row.Add(Button("接", () => { _session.Apply(new AcceptOfferCommand { OfferId = oid }); Refresh(); }, "primary"));
                row.Add(Button("拒", () => { _session.Apply(new DeclineOfferCommand { OfferId = oid }); Refresh(); }));
                panel.Add(row);
            }

            AnimeWork? work = PickWork(ref _pkgWorkId);
            if (work == null)
            {
                panel.Add(Label("没有作品可以下单工程包。", "dim"));
                return panel;
            }

            panel.Add(Label($"工程包菜单（给《{work.Title}》）", "panel-title"));
            if (s.Works.Count > 1)
            {
                panel.Add(WorkPicker(work.Id, id => { _pkgWorkId = id; _pkgEpisodes.Clear(); }));
            }

            // v0.23：宣传包（含作画部的 PV、画面部的海报）统一在「宣传」页下单。
            foreach (PackageDef pkg in s.Data.Packages.Where(p => p.Promo.Length == 0 && s.Data.GetDepartment(p.Department)?.Id == team.DepartmentTypeId && DepartmentSystem.Visible(s, p)))
            {
                panel.Add(BuildPackageRow(s, team, work, pkg));
            }

            if (s.Data.Packages.Exists(p => p.Promo.Length > 0 && s.Data.GetDepartment(p.Department)?.Id == team.DepartmentTypeId))
            {
                panel.Add(Label("这个部门的宣传活儿（制作公告、PV、海报……）在「宣传」页下单。", "dim", "small"));
            }

            return panel;
        }

        private static readonly string[] QualityTierText =
        {
            "每话剩几处崩坏显示准确数",
            "企划时「开播能存几话」给精确值",
            "外包的崩坏判定少四成",
            "打码的口碑扣罚减半",
            "全工作室崩坏判定少一成",
        };

        private static readonly string[] HrTierText =
        {
            "候选人显示天赋上限区间",
            "忠诚显示准确数字",
            "事件扣忠诚减半、涨薪要求变少",
            "签约金和招聘费打八折",
            "解雇时同组士气打击减半",
        };

        private static readonly string[] MarketTierText =
        {
            "开始积累适配记录（作品完结时记下组合和观众反应）",
            "企划时显示各人群盘子大小",
            "企划时标出题材匹配",
            "匹配区分 +1 / +2；看到对手更远的企划题材",
            "年初就知道当年的隐性潮流",
        };

        /// <summary>
        /// v0.40 覆盖率部门：覆盖率条 + 五档门槛和功能；质量部可挂靠一部作品修崩坏；人力部下猎头单、管培训名额；
        /// v0.41 市场部：周边线名额，开线在「周边」页。
        /// </summary>
        private VisualElement BuildCoveragePanel(GameState s, Team team, DepartmentDef def, List<Employee> members)
        {
            bool quality = def.Coverage == CoverageSystem.Quality;
            bool market = def.Coverage == CoverageSystem.Market;
            VisualElement panel = Panel($"{team.Name} · {members.Count}/{team.RoomCapacity} 人");
            panel.Add(RenameRow(team));
            panel.Add(Label($"谁都能进（检查 / 人事 / 市场只能进对应部门）。读数 = {TalentSystem.DimensionName(def.SkillDimension)} 70% + {TalentSystem.DimensionName(def.SubDimension)} 30%。", "dim", "small", "wrap-text"));

            int permille = CoverageSystem.Permille(s, def.Coverage);
            int tier = CoverageSystem.Tier(s, def.Coverage);
            CoverageBalanceDef b = s.Data.Balance.Coverage;
            VisualElement bar = Row();
            bar.Add(Label($"覆盖率 {permille / 10}%", "small"));
            bar.Add(Bar(permille, 240, tier >= 5 ? "fill-good" : tier > 0 ? "fill-warn" : "fill-bad"));
            panel.Add(bar);
            string heads = quality ? "制作组人数" : "员工总数";
            panel.Add(Label($"分母：{heads} × {CoverageSystem.Share(b, def.Coverage)}；每人贡献 = 读数 − {b.MemberFloor}。工作室扩大或有人休假，覆盖率会掉。", "dim", "small", "wrap-text"));
            string[] texts = quality ? QualityTierText : market ? MarketTierText : HrTierText;
            for (int i = 0; i < texts.Length && i < b.Thresholds.Count; i++)
            {
                bool on = tier > i;
                panel.Add(Label($"{(on ? "✔" : "·")} {b.Thresholds[i] / 10}%：{texts[i]}", on ? "small" : "dim", "small"));
            }

            if (quality)
            {
                BuildAttachRow(s, team, panel);
            }
            else if (market)
            {
                VisualElement row = Row("wrap");
                row.Add(Label($"在售周边线 {MerchSystem.OpenLines(s).Count}/{MerchSystem.LineCap(s)}（每名在岗市场管 {s.Data.Balance.Merch.LinesPerMarketer} 条）· 适配记录 {s.AdaptationRecords.Count} 条", "small"));
                Button go = Button("去周边页", () => Go(Page.Merch));
                go.name = "go-merch";
                row.Add(go);
                panel.Add(row);
                panel.Add(Label("预估区间（首话观众、周边销量）随覆盖率变窄。市场部只提前看见市场，不改变潮流。", "dim", "small", "wrap-text"));
                BuildBizDevRow(s, team, panel); // v0.42
            }
            else
            {
                BuildHeadhuntRow(s, team, panel);
                int cap = CoverageSystem.TraineeCap(s);
                if (cap >= 0)
                {
                    int trainees = s.Employees.Count(e => GrowthSystem.InTraining(s, e));
                    panel.Add(Label($"培训名额：{trainees}/{cap}（每名人事带 {b.TraineesPerHr} 个学员）。开班在上面「+ 培训班」。", "small"));
                }
            }

            return panel;
        }

        /// <summary>质量部挂靠：选一部在制作品，修已完工未交片各话的崩坏；历史 / 军事 / 职业题材另有考证口碑。</summary>
        private void BuildAttachRow(GameState s, Team team, VisualElement panel)
        {
            List<AnimeWork> works = s.Works.Where(w => !w.Evaluated).ToList();
            var names = new List<string> { "不挂靠" };
            names.AddRange(works.Select(w => $"《{w.Title}》"));
            int index = works.FindIndex(w => w.Id == team.AttachedWorkId) + 1;
            int tid = team.Id;
            DropdownField pick = Dropdown("挂靠", names, index, k =>
            {
                _session.Apply(new AttachQualityCommand { TeamId = tid, WorkId = k == 0 ? 0 : works[k - 1].Id });
                Refresh();
            });
            pick.name = "attach-quality";
            panel.Add(pick);
            int weekly = s.Data.Balance.Coverage.AttachRepairPoints * CoverageSystem.Permille(s, CoverageSystem.Quality) / 1000;
            panel.Add(Label($"挂靠后每周 {weekly} 点修复量，修这部已完工、还没交片各话的崩坏（只减少已有的，不影响新出的）；" +
                $"题材属于历史 / 军事 / 职业时考证，每话口碑 +{s.Data.Balance.Coverage.ResearchWom / 10.0:0.#}%。同时只挂一部，作品完结自动解除。", "dim", "small", "wrap-text"));
        }

        /// <summary>人力部猎头：指定职种和档次，付费后每周判一次，找到的人只给本工作室留几周。</summary>
        private void BuildHeadhuntRow(GameState s, Team team, VisualElement panel)
        {
            int tid = team.Id;
            if (team.HeadhuntJob != null)
            {
                VisualElement row = Row("wrap");
                row.Add(Label($"猎头在找：{TalentSystem.TierName(s, team.HeadhuntTier ?? "")}{s.Data.GetJob(team.HeadhuntJob)?.Name} · 已找 {team.HeadhuntWeeks} 周 · 每周约 {CoverageSystem.HeadhuntChance(s, team) / 10}% 找到", "small"));
                row.Add(Button("撤单（费用不退）", () => { _session.Apply(new CancelHeadhuntCommand { TeamId = tid }); Refresh(); }));
                panel.Add(row);
                return;
            }

            List<JobDef> jobs = s.Data.Jobs.Where(j => s.Data.Balance.Talent.JobWeights.ContainsKey(j.Id)).ToList();
            List<HeadhuntTierDef> tiers = s.Data.Balance.Coverage.HeadhuntTiers;
            if (jobs.Count == 0 || tiers.Count == 0)
            {
                return;
            }

            _headhuntJob = System.Math.Min(_headhuntJob, jobs.Count - 1);
            _headhuntTier = System.Math.Min(_headhuntTier, tiers.Count - 1);
            VisualElement pickRow = Row("wrap");
            pickRow.Add(Dropdown("猎头·职种", jobs.Select(j => j.Name).ToList(), _headhuntJob, k => { _headhuntJob = k; Refresh(); }));
            pickRow.Add(Dropdown("档次", tiers.Select(x => $"{TalentSystem.TierName(s, x.Tier)}（{EraSystem.Cost(s, x.Cost)} 万）").ToList(), _headhuntTier, k => { _headhuntTier = k; Refresh(); }));
            string job = jobs[_headhuntJob].Id;
            string tierId = tiers[_headhuntTier].Tier;
            string? invalid = CoverageSystem.ValidateHeadhunt(s, tid, job, tierId);
            Button go = Button("下单", () => { _session.Apply(new StartHeadhuntCommand { TeamId = tid, JobId = job, Tier = tierId }); Refresh(); }, "primary");
            go.name = "start-headhunt";
            go.SetEnabled(invalid == null);
            pickRow.Add(go);
            panel.Add(pickRow);
            panel.Add(Label((invalid != null ? $"（{invalid}）" : string.Empty) +
                $"付费后每周判一次，成功率看人事的平均读数；找到的人只给我们留 {s.Data.Balance.Coverage.HeadhuntListedWeeks} 周，签不签照旧看签约金和名气。", "dim", "small", "wrap-text"));
        }

        private int _headhuntJob;
        private int _headhuntTier;

        /// <summary>v0.42 市场部的工作室级工程包（商务拓展）：在做的显示进度，没做的给下单按钮。</summary>
        private void BuildBizDevRow(GameState s, Team team, VisualElement panel)
        {
            foreach (DepartmentJob job in s.DepartmentJobs.Where(j => j.TeamId == team.Id && !j.Completed))
            {
                panel.Add(BuildJobRow(s, team, job));
            }

            foreach (PackageDef pkg in s.Data.Packages.Where(p => s.Data.GetDepartment(p.Department)?.Id == team.DepartmentTypeId && p.Target == PackageTargets.Studio && DepartmentSystem.Visible(s, p)))
            {
                VisualElement row = Row("wrap");
                string id = pkg.Id;
                int tid = team.Id;
                string? invalid = DepartmentSystem.Validate(s, tid, id, 0, System.Array.Empty<int>());
                Button go = Button($"{pkg.Name}（{DepartmentSystem.UnitCost(s, pkg)} 万 · {pkg.Weeks} 周 · {pkg.Staff} 人）", () =>
                {
                    _session.Apply(new StartPackageCommand { TeamId = tid, PackageId = id, WorkId = 0 });
                    Refresh();
                });
                go.name = "start-" + pkg.Id.Replace("core:", "");
                go.SetEnabled(invalid == null);
                row.Add(go);
                string effect = CollabSystem.BizDevActive(s) ? $"现在有效到 W{s.BizDevUntilWeek}" : "做完后一年内";
                row.Add(Label($"{effect}：版权合作邀约更多、报价更高" + (invalid != null ? $"（{invalid}）" : ""), "dim", "small", "wrap-text"));
                panel.Add(row);
            }
        }

        /// <summary>部门升级一行：已建显示效果，没建给按钮（钱不够置灰并说原因）。</summary>
        private VisualElement BuildUpgradeRow(GameState s, Team team, DepartmentUpgradeDef up)
        {
            VisualElement row = Row("wrap");
            string upkeep = $"每周维护 {EraSystem.Cost(s, up.WeeklyUpkeep)} 万";
            if (team.Upgrades.Contains(up.Id))
            {
                row.Add(Label($"✔ {up.Name}（{upkeep}）：{up.Description}", "small", "wrap-text"));
                return row;
            }

            string id = up.Id;
            int tid = team.Id;
            string? invalid = DepartmentSystem.ValidateUpgrade(s, tid, id);
            Button build = Button($"建{up.Name}（{EraSystem.Cost(s, up.BuildCost)} 万）", () =>
            {
                _session.Apply(new BuildUpgradeCommand { TeamId = tid, UpgradeId = id });
                Refresh();
            });
            build.name = "build-upgrade-" + id;
            build.SetEnabled(invalid == null);
            row.Add(build);
            row.Add(Label($"{upkeep} · {up.Description}" + (invalid != null ? $"（{invalid}）" : string.Empty), "dim", "small", "wrap-text"));
            return row;
        }

        /// <summary>进行中的活一行：外单 / 作品包 / 占到播完（音响监督）/ 持续工作（粉丝会，可停）。</summary>
        private VisualElement BuildJobRow(GameState s, Team team, DepartmentJob job)
        {
            VisualElement row = Row("wrap");
            PackageDef? pkg = s.Data.GetPackage(job.PackageId);
            string name = job.ExternalJobId.Length > 0 ? DepartmentSystem.OfferName(s, team, job.ExternalJobId) : pkg?.Name ?? job.PackageId;
            string target;
            if (job.IsExternal)
            {
                target = "外单";
            }
            else if (job.IpId > 0)
            {
                target = $"IP「{s.GetIp(job.IpId)?.Name}」";
            }
            else if (job.WorkId > 0)
            {
                target = $"《{_session.GetWork(job.WorkId)?.Title}》";
            }
            else
            {
                target = "工作室";
            }

            string time = job.Holding ? "占到作品播完"
                : job.Ongoing ? $"{job.WeeksLeft} 周后续费（每 {pkg?.Weeks} 周 {(pkg == null ? 0 : DepartmentSystem.UnitCost(s, pkg))} 万）"
                : $"还剩 {job.WeeksLeft} 周";
            row.Add(Label($"▶ {name} → {target}，{time}（{job.StaffIds.Count} 人）", "lv-Info"));
            if (job.Ongoing)
            {
                int jid = job.Id;
                row.Add(Button("停掉", () => { _session.Apply(new StopPackageCommand { JobId = jid }); Refresh(); }));
            }

            return row;
        }

        private VisualElement BuildPackageRow(GameState s, Team team, AnimeWork work, PackageDef pkg)
        {
            VisualElement box = Col("package");
            int discount = DepartmentSystem.AssetDiscount(s, team.Id, pkg, work);
            string phase = pkg.Phase == PackagePhases.PostAir ? "播出后" : "制作期";
            List<int> draft = PackageDraft(team.Id, pkg.Id);
            draft.RemoveAll(id => !work.Episodes.Exists(e => e.EpisodeId == id));
            string pickInfo = pkg.Target switch
            {
                PackageTargets.Episodes => $" · 选 1～{pkg.MaxTargets} 话（已选 {draft.Count}）",
                PackageTargets.Character => " · 选一个角色",
                PackageTargets.Studio => " · 整个工作室",
                PackageTargets.Ip => " · 整个 IP（持续）",
                _ => pkg.FullSeason ? " · 整部作品（人占到播完）" : " · 整部作品",
            };
            // v0.29：单价随年代成本涨；资产折扣是 ‰。
            long unit = DepartmentSystem.UnitCost(s, pkg);
            string discountInfo = string.Empty;
            DepartmentAsset? asset = discount > 0 ? DepartmentSystem.BestAsset(s, team.Id, pkg, work) : null;
            if (asset != null)
            {
                discountInfo = $"（{team.Name}·{s.Data.GetElement(asset.ElementId)?.Name ?? asset.ElementId} {asset.Level} 级，−{discount / 10}%）";
            }

            string every = pkg.Ongoing ? $"每 {pkg.Weeks} 周" : $"{pkg.Weeks} 周";
            box.Add(Label($"{pkg.Name} · {unit * (1000 - discount) / 1000} 万{discountInfo} · {every} · {pkg.Staff} 人 · {phase}{pickInfo}", "package-title"));
            // v0.39：星级 / 研究没到的包照样列出来，告诉玩家差什么。
            string? locked = DepartmentSystem.Unlock(s, pkg);
            if (locked != null)
            {
                box.Add(Label("未解锁：" + locked, "dim", "small"));
                return box;
            }

            int characterId = 0;
            if (pkg.Target == PackageTargets.Character)
            {
                var cast = work.Cast.Select(m => s.GetCharacter(m.CharacterId)).Where(c => c != null).ToList();
                if (cast.Count > 0)
                {
                    if (!_pkgCharacter.TryGetValue((team.Id, pkg.Id), out int picked) || !cast.Exists(c => c!.Id == picked))
                    {
                        picked = cast[0]!.Id;
                    }

                    characterId = picked;
                    int key = team.Id;
                    string pid = pkg.Id;
                    box.Add(Dropdown("角色", cast.Select(c => c!.Name).ToList(), cast.FindIndex(c => c!.Id == picked), k =>
                    {
                        _pkgCharacter[(key, pid)] = cast[k]!.Id;
                        Refresh();
                    }));
                }
            }

            var episodes = new List<int>();
            if (pkg.Target == PackageTargets.Episodes)
            {
                // 一排话号小按钮：点一下选中（高亮），再点取消；满了以后没选的按钮变灰。
                VisualElement picks = Row("wrap");
                foreach (Episode ep in work.Episodes.Where(e => e.EpisodeNo > 0).OrderBy(e => e.EpisodeNo))
                {
                    int eid = ep.EpisodeId;
                    bool on = draft.Contains(eid);
                    Button chip = Button(ep.EpisodeNo.ToString(), () =>
                    {
                        if (!draft.Remove(eid)) draft.Add(eid);
                        Refresh();
                    }, "chip");
                    if (on) chip.AddToClassList("chip-on");
                    chip.SetEnabled(on || draft.Count < pkg.MaxTargets);
                    picks.Add(chip);
                }

                box.Add(picks);
                episodes.AddRange(draft);
            }

            string? invalid = DepartmentSystem.Validate(s, team.Id, pkg.Id, work.Id, episodes, characterId);
            VisualElement act = Row();
            Button order = Button("下单", () =>
            {
                if (_session.Apply(new StartPackageCommand { TeamId = team.Id, PackageId = pkg.Id, WorkId = work.Id, EpisodeIds = episodes.ToArray(), CharacterId = characterId }) == null)
                {
                    draft.Clear();
                }

                Refresh();
            }, "primary");
            order.SetEnabled(invalid == null);
            act.Add(order);
            if (invalid != null)
            {
                act.Add(Label(invalid, "dim", "small"));
            }

            box.Add(act);
            return box;
        }
    }
}
