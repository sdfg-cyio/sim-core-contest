using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.Core.Data;

/// <summary>
/// JSON 配置加载与结构校验。
/// 路径通过参数注入（Core 不硬编码路径；Console/Tools 从命令行取，Unity 从 StreamingAssets 取）。
/// 校验规则：ID 引用（含跨文件）、数值范围、必填字段、依赖无环。
/// Tools validate 复用本类，另附加开发专用检查。
/// 所有错误一次性收集返回，方便改一次 JSON 看全所有问题。
///
/// 多目录叠加（v0.8，见 DataLoader.Packs.cs）：Load(基础目录, 叠加目录…)。
/// 每个目录是一个数据包，命名空间来自 pack.json（基础包缺省为 core，叠加包必须声明）。
/// 列表文件按完整 ID 合并（同 ID 覆盖，新 ID 追加）；balance.json 按字段深度合并（数组整体替换）。
/// </summary>
public static partial class DataLoader
{
    public static DataLoadResult Load(params string[] dataPaths)
    {
        if (dataPaths is null || dataPaths.Length == 0)
        {
            throw new ArgumentException("至少需要一个 data 路径。", nameof(dataPaths));
        }

        foreach (string dataPath in dataPaths)
        {
            if (string.IsNullOrWhiteSpace(dataPath))
            {
                throw new ArgumentException("data 路径不能为空。", nameof(dataPaths));
            }
        }

        var errors = new List<string>();
        List<Pack> packs = ReadPacks(dataPaths, errors);

        EpisodeTypesFile? episodeTypesFile = LoadMerged<EpisodeTypesFile>(
            packs, "episode_types", "episodeTypes", required: true, QualifyEpisodeType, errors);
        ProcessesFile? processesFile = LoadMerged<ProcessesFile>(
            packs, "processes", "processes", required: true, null, errors);
        JobsFile? jobsFile = LoadMerged<JobsFile>(
            packs, "jobs", "jobs", required: true, null, errors);
        BalanceDef? balance = LoadMerged<BalanceDef>(
            packs, "balance", null, required: true, null, errors);

        var data = new GameData();
        foreach (Pack pack in packs)
        {
            data.Namespaces.Add(pack.Namespace);
        }

        if (episodeTypesFile?.EpisodeTypes is not null)
        {
            data.EpisodeTypes.AddRange(episodeTypesFile.EpisodeTypes);
        }

        if (processesFile?.Processes is not null)
        {
            data.Processes.AddRange(processesFile.Processes);
        }

        if (jobsFile?.Jobs is not null)
        {
            data.Jobs.AddRange(jobsFile.Jobs);
        }

        if (balance is not null)
        {
            data.Balance = balance;
        }

        // v0.7：事件配置可选（缺文件 = 无事件）。
        IncidentsFile? incidentsFile = LoadMerged<IncidentsFile>(
            packs, "incidents", "incidents", required: false, QualifyIncident, errors);
        if (incidentsFile?.Incidents is not null)
        {
            data.Incidents.AddRange(incidentsFile.Incidents);
        }

        // v0.38：人物标签与适配表可选（缺文件 = 不能建角色），观众印象可选。
        CharacterTagsFile? tagsFile = LoadMerged<CharacterTagsFile>(
            packs, "character_tags", "characterTags", required: false, QualifyIdOnly, errors);
        if (tagsFile?.CharacterTags is not null)
        {
            data.CharacterTags.AddRange(tagsFile.CharacterTags);
        }

        CharacterFitFile? fitFile = LoadMerged<CharacterFitFile>(
            packs, "character_fit", "characterFit", required: false, QualifyCharacterFit, errors);
        if (fitFile?.CharacterFit is not null)
        {
            data.CharacterFits.AddRange(fitFile.CharacterFit);
        }

        AudienceNotesFile? notesFile = LoadMerged<AudienceNotesFile>(
            packs, "audience_notes", "audienceNotes", required: false, QualifyAudienceNote, errors);
        if (notesFile?.AudienceNotes is not null)
        {
            data.AudienceNotes.AddRange(notesFile.AudienceNotes);
        }

        ValidateEpisodeTypes(data.EpisodeTypes, errors);
        ValidateProcesses(data.Processes, errors);
        ValidateJobs(data.Jobs, data.Processes, errors);
        ValidateBalance(data.Balance, data.Jobs, data.Processes, errors);
        ValidateCrossReferences(data.Processes, data.Jobs, errors);
        ValidateIncidents(data.Incidents, data.Processes, data.EpisodeTypes, errors);
        ValidateAudienceNotes(data.AudienceNotes, data.EpisodeTypes, errors);

        // v0.10：题材元素、评论模板、语言文件（内容层；缺文件 = 没有该类内容）。
        ElementsFile? elementsFile = LoadMerged<ElementsFile>(
            packs, "elements", "elements", required: false, QualifyIdOnly, errors);
        if (elementsFile?.Elements is not null)
        {
            data.Elements.AddRange(elementsFile.Elements);
        }

        CommentTemplatesFile? templatesFile = LoadMerged<CommentTemplatesFile>(
            packs, "comment_templates", "commentTemplates", required: false, QualifyCommentTemplate, errors);
        if (templatesFile?.CommentTemplates is not null)
        {
            data.CommentTemplates.AddRange(templatesFile.CommentTemplates);
        }

        // v0.36：看点与搭配表（可选；要在研究项之前读，研究项校验内核 / 技法目标）。
        // v0.37：挪到评论模板校验之前（模板 / 事件的条件能引用技法）；要在题材之后（适配题材）。
        SellingPointsFile? sellingFile = LoadMerged<SellingPointsFile>(packs, "selling_points", "sellingPoints", required: false, QualifySellingPoint, errors);
        if (sellingFile?.SellingPoints is not null)
        {
            data.SellingPoints.AddRange(sellingFile.SellingPoints);
        }

        PairingsFile? pairingsFile = LoadMerged<PairingsFile>(packs, "pairings", "pairings", required: false, QualifyPairing, errors);
        if (pairingsFile?.Pairings is not null)
        {
            data.Pairings.AddRange(pairingsFile.Pairings);
        }

        ValidateSellingPoints(data, errors);

        // v0.41 题材周边（可选；要在题材之后）。
        MerchGenresFile? merchFile = LoadMerged<MerchGenresFile>(packs, "merch_genres", "merchGenres", required: false, (item, ns) => QualifyField(item, "element", ns), errors);
        if (merchFile?.MerchGenres is not null)
        {
            data.MerchGenres.AddRange(merchFile.MerchGenres);
        }

        ValidateMerch(data, errors);
        ValidateCollab(data, errors);
        ValidateCharacters(data, errors);

        LoadText(packs, data.Text, errors);
        ValidateContent(data, errors);

        // v0.13：外包公司（可选）。
        OutsourcersFile? outsourcersFile = LoadMerged<OutsourcersFile>(
            packs, "outsourcers", "outsourcers", required: false, QualifyIdOnly, errors);
        if (outsourcersFile?.Outsourcers is not null)
        {
            data.Outsourcers.AddRange(outsourcersFile.Outsourcers);
        }

        ValidateOutsourcers(data, errors);

        // v0.27：对手工作室（可选；对象文件，mod 可以加工作室、改参数）。
        RivalsDef? rivals = LoadMerged<RivalsDef>(packs, "rivals", null, required: false, null, errors);
        if (rivals is not null)
        {
            data.Rivals = rivals;
        }

        ValidateRivals(data, errors);
        ValidateGenreMastery(data, errors);
        IncidentBalanceDef pace = data.Balance.Incidents; // v0.28 事件节奏
        if (pace.PerWeek < 1 || pace.FlavorPerWeek < 0 || pace.FlavorPerWeek > pace.PerWeek)
        {
            errors.Add($"[balance.incidents] perWeek 至少 1、flavorPerWeek 在 0～perWeek（当前 {pace.PerWeek} / {pace.FlavorPerWeek}）。");
        }

        if (data.Incidents.Exists(i => i.Choices.Exists(c => c.Effects.Exists(e => e.StartsWith("process.assist", StringComparison.Ordinal))))
            && data.GetOutsourcer(pace.AssistOutsourcer) is null)
        {
            errors.Add($"[balance.incidents] assistOutsourcer 外包公司不存在：{pace.AssistOutsourcer}。");
        }

        // v0.14：专业部门与工程包（可选）。
        DepartmentsFile? departmentsFile = LoadMerged<DepartmentsFile>(
            packs, "departments", "departments", required: false, QualifyIdOnly, errors);
        if (departmentsFile?.Departments is not null)
        {
            data.Departments.AddRange(departmentsFile.Departments);
        }

        PackagesFile? packagesFile = LoadMerged<PackagesFile>(
            packs, "packages", "packages", required: false, QualifyPackage, errors);
        if (packagesFile?.Packages is not null)
        {
            data.Packages.AddRange(packagesFile.Packages);
        }

        ValidateDepartments(data, errors);

        // v0.34：研究项（可选；缺失 = 不开研究）。id、前代补命名空间；题材目标补命名空间（工序 id 不带）。
        ResearchFile? researchFile = LoadMerged<ResearchFile>(packs, "research", "research", required: false, QualifyResearch, errors);
        if (researchFile?.Research is not null)
        {
            data.Research.AddRange(researchFile.Research);
        }

        ValidateResearch(data, errors);

        // v0.39：研究解锁的工程包要引用存在的研究项（研究表缺失时不查：不开研究的数据包看不到这些包）。
        if (data.Research.Count > 0)
        {
            foreach (PackageDef p in data.Packages)
            {
                if (p.Research.Length > 0 && data.GetResearch(p.Research) is null)
                {
                    errors.Add($"[packages]({p.Id}) research 引用了不存在的研究项：{p.Research}");
                }
            }
        }

        // v0.16：声优（可选）。擅长性格引用 character_tags.json，补命名空间。
        VoiceActorsFile? voicesFile = LoadMerged<VoiceActorsFile>(packs, "voice_actors", "voiceActors", required: false, QualifyVoiceActor, errors);
        if (voicesFile?.VoiceActors is not null)
        {
            data.VoiceActors.AddRange(voicesFile.VoiceActors);
        }

        var voiceIds = new HashSet<string>();
        for (int i = 0; i < data.VoiceActors.Count; i++)
        {
            VoiceActorDef v = data.VoiceActors[i];
            string where = $"[voice_actors[{i}]]({v.Id})";
            CheckContentId(v.Id, where, "声优", voiceIds, errors);
            if (string.IsNullOrWhiteSpace(v.Name) || v.Acting is < 0 or > 100 || v.Fame is < 0 or > 1000 || v.Slots < 1 || v.BirthYear <= 0)
            {
                errors.Add($"{where} 缺少 name，或 acting ∉ [0,100]、fame ∉ [0,1000]、slots < 1、birthYear 无效。");
            }

            if (v.Personalities.Count is < 1 or > 3)
            {
                errors.Add($"{where} personalities 要 1～3 个。");
            }

            foreach (string personality in v.Personalities)
            {
                if (data.GetCharacterTag(personality)?.Kind != CharacterTagKinds.Personality)
                {
                    errors.Add($"{where} personalities 引用了不存在的性格：{personality}");
                }
            }
        }

        // v0.15：员工特质（可选；特质 ID 是机制 ID，不补命名空间）。
        TraitsFile? traitsFile = LoadMerged<TraitsFile>(packs, "traits", "traits", required: false, null, errors);
        if (traitsFile?.Traits is not null)
        {
            data.Traits.AddRange(traitsFile.Traits);
        }

        var traitIds = new HashSet<string>();
        for (int i = 0; i < data.Traits.Count; i++)
        {
            TraitDef t = data.Traits[i];
            string where = $"[traits[{i}]]({t.Id})";
            if (!ContentIds.IsValidPart(t.Id) || !traitIds.Add(t.Id))
            {
                errors.Add($"{where} id 为空、格式不合法或重复。");
            }

            if (string.IsNullOrWhiteSpace(t.Name) || t.AutoSkill is < 0 or > 100 || t.MoraleDrainPerPeer is < 0 or > 100)
            {
                errors.Add($"{where} 缺少 name，或 autoSkill ∉ [0,100]、moraleDrainPerPeer ∉ [0,100]。");
            }
        }

        foreach (TraitDef t in data.Traits)
        {
            if (t.ClashWith.Length > 0 && !traitIds.Contains(t.ClashWith))
            {
                errors.Add($"[traits]({t.Id}) clashWith 引用了不存在的特质：{t.ClashWith}");
            }
        }

        if (errors.Count > 0)
        {
            return DataLoadResult.Failure(errors);
        }

        data.BuildIndexes();
        return DataLoadResult.Success(data);
    }

    private sealed class EpisodeTypesFile
    {
        public List<EpisodeTypeDef>? EpisodeTypes { get; set; }
    }

    private sealed class ProcessesFile
    {
        public List<ProcessDef>? Processes { get; set; }
    }

    private sealed class JobsFile
    {
        public List<JobDef>? Jobs { get; set; }
    }

    private sealed class IncidentsFile
    {
        public List<IncidentDef>? Incidents { get; set; }
    }


    private sealed class AudienceNotesFile
    {
        public List<AudienceNoteDef>? AudienceNotes { get; set; }
    }

    private sealed class OutsourcersFile
    {
        public List<OutsourcerDef>? Outsourcers { get; set; }
    }

    private static void ValidateOutsourcers(GameData data, List<string> errors)
    {
        var seen = new HashSet<string>();
        for (int i = 0; i < data.Outsourcers.Count; i++)
        {
            OutsourcerDef def = data.Outsourcers[i];
            string where = $"[outsourcers[{i}]]({def.Id})";
            CheckContentId(def.Id, where, "外包公司", seen, errors);
            if (string.IsNullOrWhiteSpace(def.Name))
            {
                errors.Add($"{where} 缺少 name。");
            }

            if (def.Processes.Count == 0)
            {
                errors.Add($"{where} processes 不能为空。");
            }

            foreach (string processId in def.Processes)
            {
                ProcessDef? process = data.Processes.Find(p => p.Id == processId);
                if (process is null || process.AllowedJobs.Count == 0)
                {
                    errors.Add($"{where} processes 含 \"{processId}\"：必须是已有的、由本社职种制作的工序（纯外包工序不需要再外包）。");
                }
            }

            if (def.WeeklyCapacity <= 0 || def.Quality is < 0 or > 100 || def.Stability is < 0 or > 1000 || def.PricePer100Points < 0)
            {
                errors.Add($"{where} weeklyCapacity 必须为正，quality ∈ [0,100]，stability ∈ [0,1000]，pricePer100Points 不能为负。");
            }
        }
    }

    /// <summary>对手工作室（v0.27）：性格、维度、题材、时段都要存在；数值在合理范围。</summary>
    private static void ValidateRivals(GameData data, List<string> errors)
    {
        RivalsDef rivals = data.Rivals;
        if (rivals.Studios.Count == 0)
        {
            return;
        }

        string[] dims = { Dimensions.Script, Dimensions.Direction, Dimensions.Animation, Dimensions.Visual, Dimensions.Sound };
        foreach (KeyValuePair<string, RivalPersonalityDef> p in rivals.Personalities)
        {
            RivalPersonalityDef def = p.Value;
            if (def.TrendFollow is < 0 or > 1000 || def.CapacityPermille <= 0 || def.BudgetPermille <= 0
                || def.LeadMin < 1 || def.LeadMax < def.LeadMin || def.ReserveWeeks < 0 || def.SequelPermille is < 0 or > 1000)
            {
                errors.Add($"[rivals] personalities.{p.Key}：trendFollow / sequelPermille ∈ [0,1000]，capacity / budget 为正，1 ≤ leadMin ≤ leadMax。");
            }
        }

        RivalBalanceDef b = rivals.Balance;
        if (b.YearlySalaryPerStaff <= 0 || b.StaffPerWork <= 0 || b.ReachCurve.Count < 2 || b.AftermarketCurve.Count < 2 || b.ProfitMultipleCurve.Count < 2
            || b.SkillMin < 0 || b.SkillMax > 100 || b.SkillMin >= b.SkillMax || b.StaffMin <= 0 || b.StaffMax < b.StaffMin
            || b.ActiveMin <= 0 || b.ActiveMax < b.ActiveMin || b.TrendMin < 0 || b.TrendMax > 1000 || b.TrendMin >= b.TrendMax
            || b.SaturationPermille is < 0 or >= 1000 || b.SpawnSkillMin > b.SpawnSkillMax || b.SpawnStaffMin > b.SpawnStaffMax)
        {
            errors.Add("[rivals] balance：yearlySalaryPerStaff / staffPerWork 为正，reach / aftermarket / profitMultiple 曲线至少 2 点，能力 / 人数 / 在营业数 / 热度上下限有效，saturationPermille ∈ [0,1000)。");
        }

        if (b.RevenueReachCurve.Count > 0)
        {
            ValidateCurve(b.RevenueReachCurve, "rivals.balance.revenueReachCurve", errors);
        }

        if (rivals.Names.StudioPrefixes.Count == 0 || rivals.Names.StudioSuffixes.Count == 0 || rivals.Names.CommonWords.Count == 0 || rivals.Names.TitlePatterns.Count == 0)
        {
            errors.Add("[rivals] names：studioPrefixes / studioSuffixes / commonWords / titlePatterns 都不能为空。");
        }

        var seen = new HashSet<string>();
        for (int i = 0; i < rivals.Studios.Count; i++)
        {
            RivalStudioDef s = rivals.Studios[i];
            string where = $"[rivals.studios[{i}]]({s.Id})";
            if (string.IsNullOrWhiteSpace(s.Id) || !seen.Add(s.Id) || string.IsNullOrWhiteSpace(s.Name))
            {
                errors.Add($"{where} id 为空或重复，或缺少 name。");
            }

            if (!rivals.Personalities.ContainsKey(s.Personality))
            {
                errors.Add($"{where} 性格不存在：{s.Personality}");
            }

            foreach (string dim in dims)
            {
                if (!s.Skills.TryGetValue(dim, out int v) || v is < 0 or > 100)
                {
                    errors.Add($"{where} skills.{dim} 缺失或不在 [0,100]。");
                }
            }

            if (s.Staff <= 0 || s.Founded <= 0 || s.LongSeriesPermille is < 0 or > 1000)
            {
                errors.Add($"{where} staff / founded 必须为正，longSeriesPermille ∈ [0,1000]。");
            }

            foreach (string genre in s.Genres.Keys)
            {
                if (data.GetElement(genre) is null)
                {
                    errors.Add($"{where} genres 引用了不存在的题材：{genre}");
                }
            }

            if (s.Slots.Count == 0)
            {
                errors.Add($"{where} slots 不能为空。");
            }

            foreach (string slot in s.Slots.Keys)
            {
                if (data.Balance.Audience.Slots.Find(x => x.Id == slot) is null)
                {
                    errors.Add($"{where} slots 引用了不存在的时段：{slot}");
                }
            }
        }

        foreach (string genre in rivals.Names.GenreWords.Keys)
        {
            if (data.GetElement(genre) is null)
            {
                errors.Add($"[rivals] names.genreWords 引用了不存在的题材：{genre}");
            }
        }

        // v0.27.2 潮流。
        FashionDef f = rivals.Fashion;
        if (f.Enabled && (f.SubPermille is < 0 or > 1000 || f.HistoryWeeks < 0 || f.SeasonStartWeeks is < 1 or > RivalSystemWeeksPerSeason
            || f.SpreadRatioFull <= f.SpreadRatioStart || f.SaturationSeasons < 1 || f.SpreadMax < 0 || f.ReshapePermille is < 0 or > 1000 || f.HegemonDelayWeeks < 0
            || f.MasteryTopGenres < 0 || f.VeteranYears <= 0
            || f.TrendPool is < 0 or > 3000 || f.LingerWeeks is < 0 or > 48 || f.LingerStart is < 0 or > 1000))
        {
            errors.Add("[rivals] fashion：subPermille / reshapePermille / lingerStart ∈ [0,1000]，seasonStartWeeks ∈ [1,12]，lingerWeeks ∈ [0,48]，trendPool ∈ [0,3000]，" +
                "spreadRatioFull > spreadRatioStart，saturationSeasons ≥ 1，其余非负。");
        }

        foreach (string relation in f.RelationWeights.Keys)
        {
            if (!Contains(RelationIds.All, relation))
            {
                errors.Add($"[rivals] fashion.relationWeights 未知关系类型：{relation}（可用：{string.Join("/", RelationIds.All)}）");
            }
        }
    }

    private const int RivalSystemWeeksPerSeason = 12;

    private static bool Contains(IReadOnlyList<string> list, string value)
    {
        foreach (string s in list)
        {
            if (s == value)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>题材熟练度（v0.27.2）：门槛升序为正，三档加成 / 波动齐全，波动 ∈ [1,1000]。</summary>
    private static void ValidateGenreMastery(GameData data, List<string> errors)
    {
        GenreMasteryDef m = data.Balance.GenreMastery;
        if (m.Thresholds.Count == 0 && m.SkillBonus.Count == 0 && m.NoisePermille.Count == 0)
        {
            return;
        }

        bool ascending = m.Thresholds.Count >= 2 && m.Thresholds[0] > 0;
        for (int i = 1; i < m.Thresholds.Count; i++)
        {
            ascending &= m.Thresholds[i] > m.Thresholds[i - 1];
        }

        bool noiseOk = m.NoisePermille.Count >= 3 && m.NoisePermille.TrueForAll(v => v is >= 1 and <= 1000);
        if (!ascending || m.SkillBonus.Count < 3 || m.SkillBonus.Exists(v => v < 0) || !noiseOk
            || m.SubEffectPermille is < 0 or > 1000 || m.MainPointsPerWeek < 0 || m.SubPointsPerWeek < 0)
        {
            errors.Add("[balance] genreMastery：thresholds 至少 2 个、为正、严格升序；skillBonus / noisePermille 各 3 个（加成非负、波动 ∈ [1,1000]）；subEffectPermille ∈ [0,1000]。");
        }
    }

    private sealed class VoiceActorsFile
    {
        public List<VoiceActorDef>? VoiceActors { get; set; }
    }

    private static void QualifyVoiceActor(JObject item, string ns)
    {
        QualifyField(item, "id", ns);
        QualifyList(item["personalities"], ns);
    }

    private sealed class TraitsFile
    {
        public List<TraitDef>? Traits { get; set; }
    }

    private sealed class DepartmentsFile
    {
        public List<DepartmentDef>? Departments { get; set; }
    }

    private sealed class ResearchFile
    {
        public List<ResearchDef>? Research { get; set; }
    }

    private static void QualifyResearch(JObject item, string ns)
    {
        QualifyField(item, "id", ns);
        QualifyField(item, "previous", ns);
        if ((string?)item["kind"] is string kind && (kind == ResearchKinds.Genre || ResearchKinds.IsSellingPoint(kind)))
        {
            QualifyField(item, "target", ns);
        }
    }

    private static void ValidateResearch(GameData data, List<string> errors)
    {
        var seen = new HashSet<string>();
        for (int i = 0; i < data.Research.Count; i++)
        {
            ResearchDef r = data.Research[i];
            string where = $"[research[{i}]]({r.Id})";
            CheckContentId(r.Id, where, "研究项", seen, errors);
            if (string.IsNullOrWhiteSpace(r.Name) || r.Points <= 0 || r.Cost < 0)
            {
                errors.Add($"{where} 缺少 name，或 points ≤ 0，或 cost 为负。");
            }

            if (!((IList<string>)ResearchGroups.All).Contains(r.Group))
            {
                errors.Add($"{where} group \"{r.Group}\" 不合法（survey / develop / department）。");
            }

            if (r.Gate is not (ResearchGates.Hard or ResearchGates.Soft or ResearchGates.Always))
            {
                errors.Add($"{where} gate \"{r.Gate}\" 不合法（hard / soft / always）。");
            }

            switch (r.Kind)
            {
                case ResearchKinds.Genre:
                    if (data.GetElement(r.Target) is null)
                    {
                        errors.Add($"{where} 题材 target 不存在：{r.Target}");
                    }

                    break;
                case ResearchKinds.Craft:
                    if (data.Processes.Find(p => p.Id == r.Target) is null || r.Generation < 2)
                    {
                        errors.Add($"{where} 工艺 target 必须是工序 id、generation ≥ 2：{r.Target} / {r.Generation}");
                    }

                    break;
                case ResearchKinds.Theme:
                case ResearchKinds.Technique:
                    if (data.GetSellingPoint(r.Target) is not SellingPointDef sp || sp.Kind != r.Kind)
                    {
                        errors.Add($"{where} {r.Kind} target 不存在或类不对：{r.Target}");
                    }

                    break;
                case ResearchKinds.Project:
                case ResearchKinds.Department:
                    break;
                default:
                    errors.Add($"{where} kind \"{r.Kind}\" 不合法。");
                    break;
            }

            if (r.Previous.Length > 0 && !data.Research.Exists(x => x.Id == r.Previous))
            {
                errors.Add($"{where} previous 不存在：{r.Previous}");
            }
        }

        // 同一个题材 / 内核 / 技法只能有一个研究项（解锁判定按目标找研究项）。
        var targets = new HashSet<string>();
        foreach (ResearchDef r in data.Research)
        {
            if ((r.Kind == ResearchKinds.Genre || ResearchKinds.IsSellingPoint(r.Kind)) && !targets.Add(r.Kind + "|" + r.Target))
            {
                errors.Add($"[research]({r.Id}) {r.Kind} {r.Target} 有两个研究项。");
            }
        }

        ResearchBalanceDef b = data.Balance.Research;
        if (b.CraftPermille.Count != b.CraftYears.Count || b.CraftPermille.Exists(x => x <= 0))
        {
            errors.Add("[balance] research.craftPermille / craftYears 长度要相同、‰ 为正。");
        }

        if (b.FollowCutMax is < 0 or > 1000 || b.StartGiftMin < 0 || b.StartGiftMax < b.StartGiftMin || b.SoftGateYears < 0)
        {
            errors.Add("[balance] research：followCutMax ∈ [0,1000]、startGiftMax ≥ startGiftMin ≥ 0、softGateYears ≥ 0。");
        }
    }

    private sealed class PackagesFile
    {
        public List<PackageDef>? Packages { get; set; }
    }

    /// <summary>工程包的 department 字段引用部门类型（内容 ID），同样补命名空间。</summary>
    private static void QualifyPackage(JObject item, string ns)
    {
        QualifyField(item, "id", ns);
        QualifyField(item, "department", ns);
    }

    private static void ValidateDepartments(GameData data, List<string> errors)
    {
        var seen = new HashSet<string>();
        for (int i = 0; i < data.Departments.Count; i++)
        {
            DepartmentDef def = data.Departments[i];
            string where = $"[departments[{i}]]({def.Id})";
            CheckContentId(def.Id, where, "部门", seen, errors);
            if (string.IsNullOrWhiteSpace(def.Name) || def.Jobs.Count == 0)
            {
                errors.Add($"{where} 缺少 name 或 jobs。");
            }

            foreach (string job in def.Jobs)
            {
                if (!data.Jobs.Exists(j => j.Id == job))
                {
                    errors.Add($"{where} jobs 引用了不存在的职种：{job}");
                }
            }

            if (!Dimensions.IsDepartmentSkill(def.SkillDimension))
            {
                errors.Add($"{where} skillDimension \"{def.SkillDimension}\" 不合法。");
            }

            if (def.SubDimension.Length > 0 && !Dimensions.IsDepartmentSkill(def.SubDimension))
            {
                errors.Add($"{where} subDimension \"{def.SubDimension}\" 不合法。");
            }

            // v0.40：覆盖率部门（质量部 / 人力部）。
            if (def.Coverage.Length > 0 && !((IList<string>)Sim.CoverageSystem.Kinds).Contains(def.Coverage))
            {
                errors.Add($"{where} coverage \"{def.Coverage}\" 不合法（{string.Join(" / ", Sim.CoverageSystem.Kinds)}）。");
            }

            // v0.39：升级（录音棚）、外单种类。
            var local = new HashSet<string>();
            foreach (DepartmentUpgradeDef u in def.Upgrades)
            {
                if (u.Id.Length == 0 || !local.Add(u.Id) || string.IsNullOrWhiteSpace(u.Name) || u.BuildCost < 0 || u.WeeklyUpkeep < 0 || u.SoundSkillBonus is < 0 or > 50)
                {
                    errors.Add($"{where} upgrades.{u.Id}：要有不重复的 id、name，buildCost / weeklyUpkeep ≥ 0，soundSkillBonus ∈ [0,50]。");
                }

                foreach (KeyValuePair<string, int> p in u.OutsourceCostPermille)
                {
                    ProcessDef? process = data.Processes.Find(x => x.Id == p.Key);
                    if (process is null || process.AllowedJobs.Count != 0 || p.Value is < 0 or > 1000)
                    {
                        errors.Add($"{where} upgrades.{u.Id}.outsourceCostPermille.{p.Key}：必须是纯外包工序，值 ∈ [0,1000]。");
                    }
                }
            }

            foreach (ExternalJobDef x in def.ExternalJobs)
            {
                if (x.Id.Length == 0 || !local.Add(x.Id) || string.IsNullOrWhiteSpace(x.Name) || x.MinStars < 1 || x.MinWeeks < 1
                    || x.MaxWeeks < x.MinWeeks || x.Staff < 1 || x.PayPerStaffWeek < 0)
                {
                    errors.Add($"{where} externalJobs.{x.Id}：要有不重复的 id、name，minStars ≥ 1，1 ≤ minWeeks ≤ maxWeeks，staff ≥ 1，payPerStaffWeek ≥ 0。");
                }
            }
        }

        seen.Clear();
        for (int i = 0; i < data.Packages.Count; i++)
        {
            PackageDef def = data.Packages[i];
            string where = $"[packages[{i}]]({def.Id})";
            CheckContentId(def.Id, where, "工程包", seen, errors);
            if (string.IsNullOrWhiteSpace(def.Name))
            {
                errors.Add($"{where} 缺少 name。");
            }

            if (!data.Departments.Exists(d => d.Id == def.Department))
            {
                errors.Add($"{where} department 引用了不存在的部门：\"{def.Department}\"。");
            }

            if (!ContainsText(PackagePhases.All, def.Phase) || !ContainsText(PackageTargets.All, def.Target))
            {
                errors.Add($"{where} phase / target 不合法（phase：{string.Join("/", PackagePhases.All)}；target：{string.Join("/", PackageTargets.All)}）。");
            }

            if (def.BeforeProcess.Length > 0 && !data.Processes.Exists(p => p.Id == def.BeforeProcess))
            {
                errors.Add($"{where} beforeProcess 引用了不存在的工序：{def.BeforeProcess}");
            }

            if (def.Cost < 0 || def.Weeks < 1 || def.Staff < 1 || def.MaxTargets < 1 || def.VolatilityPermille is < 0 or > 5000)
            {
                errors.Add($"{where} cost ≥ 0、weeks ≥ 1、staff ≥ 1、maxTargets ≥ 1、volatilityPermille ∈ [0,5000]。");
            }

            if (def.Effects.Count == 0 && def.Promo.Length == 0)
            {
                errors.Add($"{where} 至少需要一个效果。");
            }

            if (def.Promo.Length > 0 && !data.Balance.Promotion.Kinds.ContainsKey(def.Promo))
            {
                errors.Add($"{where} promo 引用了不存在的宣传种类：{def.Promo}（balance.promotion.kinds）");
            }

            if (def.FixedPower is < 0 or > 2000)
            {
                errors.Add($"{where} fixedPower ∉ [0, 2000]。");
            }

            foreach (string effect in def.Effects)
            {
                if (!PackageEffects.TryParse(effect, out PackageEffects.Parsed parsed, out string reason))
                {
                    errors.Add($"{where} 效果 \"{effect}\" 非法：{reason}。");
                }
                else if (parsed.Verb is "percent" or "calm")
                {
                    if (!ContainsText(Dimensions.All, parsed.ProcessId))
                    {
                        errors.Add($"{where} 效果 \"{effect}\" 引用了不存在的维度。");
                    }
                }
                else if (parsed.ProcessId.Length > 0 && !data.Processes.Exists(p => p.Id == parsed.ProcessId))
                {
                    errors.Add($"{where} 效果 \"{effect}\" 引用了不存在的工序。");
                }
            }

            // v0.39：解锁星级、话型限定 / 翻倍、占人到播完、常驻。
            if (def.MinStars < 1)
            {
                errors.Add($"{where} minStars ≥ 1。");
            }

            var types = new List<string>(def.EpisodeTypes);
            types.AddRange(def.DoubleOn);
            foreach (string type in types)
            {
                if (data.GetEpisodeType(type) is null)
                {
                    errors.Add($"{where} episodeTypes / doubleOn 引用了不存在的话型：{type}");
                }
            }

            if ((def.FullSeason || def.Ongoing) && def.Target is not PackageTargets.Work and not PackageTargets.Ip)
            {
                errors.Add($"{where} fullSeason / ongoing 只用于 work / ip 目标。");
            }

            if (def.Ongoing != (def.Target == PackageTargets.Ip))
            {
                errors.Add($"{where} ip 目标的包必须是 ongoing（常驻），ongoing 的包必须是 ip 目标。");
            }
        }
    }

    private sealed class ElementsFile
    {
        public List<ElementDef>? Elements { get; set; }
    }

    private sealed class CommentTemplatesFile
    {
        public List<CommentTemplateDef>? CommentTemplates { get; set; }
    }

    private static void ValidateIncidents(
        List<IncidentDef> defs, List<ProcessDef> processes, List<EpisodeTypeDef> episodeTypes, List<string> errors)
    {
        var processIds = new HashSet<string>();
        foreach (ProcessDef process in processes)
        {
            if (!string.IsNullOrWhiteSpace(process.Id))
            {
                processIds.Add(process.Id);
            }
        }

        var seenIds = new HashSet<string>();
        for (int i = 0; i < defs.Count; i++)
        {
            IncidentDef def = defs[i];
            string where = $"[incidents[{i}]]({def.Id})";

            if (string.IsNullOrWhiteSpace(def.Id))
            {
                errors.Add($"[incidents[{i}]] 缺少 id。");
            }
            else if (!seenIds.Add(def.Id))
            {
                errors.Add($"[incidents[{i}]] 事件 id 重复：{def.Id}");
            }
            else if (!ContentIds.IsValidQualified(def.Id))
            {
                errors.Add($"{where} id 格式不合法（应为 namespace:key，小写字母 / 数字 / - / _）。");
            }

            // v0.28：标题、插图（必填）、正文、时间刻。
            if (string.IsNullOrWhiteSpace(def.Title))
            {
                errors.Add($"{where} 缺少 title。");
            }

            if (def.Art is null || !ContentIds.IsValidPart(def.Art.Scene ?? string.Empty) || string.IsNullOrWhiteSpace(def.Art.Prompt))
            {
                errors.Add($"{where} 插图必填：art.scene（小写字母 / 数字 / - / _）和 art.prompt（画面描述）。");
            }
            else
            {
                foreach (string person in def.Art.People)
                {
                    if (person is not ("employee" or "other" or "president" or "character" or "voice"))
                    {
                        errors.Add($"{where} art.people 只能是 employee / other / president / character / voice，当前 \"{person}\"。");
                    }
                }
            }

            if (def.Body.Count == 0 || def.Body.Exists(string.IsNullOrWhiteSpace))
            {
                errors.Add($"{where} 至少需要一条 body（正文），且不能有空的。");
            }

            // 占位只认 IncidentPlaceholders；选项文字 / 代价 / 原因不套占位（界面原样显示）。
            foreach (string text in new List<string>(def.Body) { def.Title ?? string.Empty })
            {
                if (IncidentPlaceholders.Unknown(text) is string bad)
                {
                    errors.Add($"{where} 标题 / 正文里有不认识的占位 {bad}（可用：{string.Join(" ", IncidentPlaceholders.All)}）。");
                }
            }

            foreach (IncidentChoiceDef choice in def.Choices)
            {
                if ($"{choice.Text}{choice.Cost}{choice.RequiresText}".IndexOf('{') >= 0)
                {
                    errors.Add($"{where} 选项 {choice.Id} 的 text / cost / requiresText 不能用占位（写「Ta」「本话」）。");
                }
            }

            if (def.PerWork < 0)
            {
                errors.Add($"{where} perWork 不能为负。");
            }

            string type = def.Trigger?.Type ?? string.Empty;
            bool typeKnown = false;
            foreach (string known in IncidentTriggers.All)
            {
                if (known == type)
                {
                    typeKnown = true;
                }
            }

            if (!typeKnown)
            {
                errors.Add($"{where} trigger.type \"{type}\" 不合法（合法：{string.Join("/", IncidentTriggers.All)}）。");
            }

            if (def.Trigger is not null)
            {
                if (IncidentTriggers.NeedsProcess(type) && !processIds.Contains(def.Trigger.ProcessId))
                {
                    errors.Add($"{where} trigger.processId 引用了不存在的工序：\"{def.Trigger.ProcessId}\"。");
                }

                if (def.Trigger.Threshold < 0 || def.Trigger.Weeks < 0)
                {
                    errors.Add($"{where} trigger.threshold / weeks 不能为负。");
                }
            }

            if (def.Chance is < 0 or > 1000)
            {
                errors.Add($"{where} chance 必须在 [0, 1000]，当前 {def.Chance}。");
            }

            if (def.CooldownWeeks < 0)
            {
                errors.Add($"{where} cooldownWeeks 不能为负，当前 {def.CooldownWeeks}。");
            }

            if (def.Choices.Count == 0)
            {
                errors.Add($"{where} 至少需要一个选项。");
            }

            IReadOnlyList<string> targets = IncidentTriggers.Targets(type);
            var choiceIds = new HashSet<string>();
            foreach (IncidentChoiceDef choice in def.Choices)
            {
                if (string.IsNullOrWhiteSpace(choice.Id) || !choiceIds.Add(choice.Id))
                {
                    errors.Add($"{where} 选项 id 为空或重复：\"{choice.Id}\"。");
                }

                if (string.IsNullOrWhiteSpace(choice.Text))
                {
                    errors.Add($"{where} 选项 {choice.Id} 缺少 text。");
                }

                if (choice.Requires.Count > 0 && string.IsNullOrWhiteSpace(choice.RequiresText))
                {
                    errors.Add($"{where} 选项 {choice.Id} 有 requires 就要写 requiresText（灰掉时给玩家看的原因）。");
                }

                if (choice.Id == def.Default && choice.Requires.Count > 0)
                {
                    errors.Add($"{where} 默认选项 {choice.Id} 不能带 requires（不处理时必须总能走）。");
                }

                foreach (string effect in choice.Effects)
                {
                    if (!IncidentEffects.TryParse(effect, out IncidentEffects.Parsed parsed, out string reason))
                    {
                        errors.Add($"{where} 选项 {choice.Id} 效果 \"{effect}\" 非法：{reason}。");
                        continue;
                    }

                    bool targetOk = false;
                    foreach (string target in targets)
                    {
                        if (target == parsed.Target)
                        {
                            targetOk = true;
                        }
                    }

                    if (!targetOk)
                    {
                        errors.Add($"{where} 选项 {choice.Id} 效果 \"{effect}\" 的目标在 {type} 下不可用（可用：{string.Join("/", targets)}）。");
                    }

                    if (parsed.Verb == "swap")
                    {
                        EpisodeTypeDef? swapType = episodeTypes.Find(t => t.Id == parsed.Text);
                        if (swapType is null)
                        {
                            errors.Add($"{where} 选项 {choice.Id} 效果 \"{effect}\" 引用了不存在的话型卡。");
                        }
                        else if (swapType.RequiredCharacters != 1 || swapType.NoQuality)
                        {
                            errors.Add($"{where} 选项 {choice.Id} 效果 \"{effect}\"：换卡目标必须是只要求 1 名角色的普通话型卡。");
                        }
                    }
                }
            }

            if (!choiceIds.Contains(def.Default))
            {
                errors.Add($"{where} default \"{def.Default}\" 不是已有选项。");
            }
        }
    }

    private static void ValidateEpisodeTypes(List<EpisodeTypeDef> defs, List<string> errors)
    {
        if (defs.Count == 0)
        {
            errors.Add("[episode_types] 至少需要一张话型卡。");
            return;
        }

        var seenIds = new HashSet<string>();
        for (int i = 0; i < defs.Count; i++)
        {
            EpisodeTypeDef def = defs[i];
            string where = $"[episode_types[{i}]]";

            if (string.IsNullOrWhiteSpace(def.Id))
            {
                errors.Add($"{where} 缺少 id。");
            }
            else if (!seenIds.Add(def.Id))
            {
                errors.Add($"{where} 话型卡 id 重复：{def.Id}");
            }
            else if (!ContentIds.IsValidQualified(def.Id))
            {
                errors.Add($"{where}({def.Id}) id 格式不合法（应为 namespace:key，小写字母 / 数字 / - / _）。");
            }

            if (string.IsNullOrWhiteSpace(def.Name))
            {
                errors.Add($"{where}({def.Id}) 缺少 name。");
            }

            if (def.Load is < 0 or > 4)
            {
                errors.Add($"{where}({def.Id}) load 必须在 0～4，当前 {def.Load}。");
            }

            if (def.RequiredCharacters is < 0 or > 2)
            {
                errors.Add($"{where}({def.Id}) requiredCharacters 必须在 0～2，当前 {def.RequiredCharacters}。");
            }

            bool hasNonZeroWeight = false;
            foreach (KeyValuePair<string, int> weight in def.DimensionWeights)
            {
                if (!Dimensions.IsValid(weight.Key))
                {
                    errors.Add(
                        $"{where}({def.Id}) dimensionWeights 含未知维度键 \"{weight.Key}\"（合法：{string.Join("/", Dimensions.All)}）。");
                }

                if (weight.Value is < 0 or > 2)
                {
                    errors.Add($"{where}({def.Id}) dimensionWeights[{weight.Key}] 必须在 0～2，当前 {weight.Value}。");
                }

                if (weight.Value > 0)
                {
                    hasNonZeroWeight = true;
                }
            }

            // 总集篇等 noQuality 卡允许全 0；普通卡全 0 会在 W4 权重归一化时除零。
            if (!def.NoQuality && !hasNonZeroWeight)
            {
                errors.Add($"{where}({def.Id}) 普通话型卡 dimensionWeights 不能全为 0（总集篇等请显式标记 noQuality: true）。");
            }
        }
    }

    private static void ValidateProcesses(List<ProcessDef> defs, List<string> errors)
    {
        if (defs.Count == 0)
        {
            errors.Add("[processes] 至少需要一道工序。");
            return;
        }

        var seenIds = new HashSet<string>();
        for (int i = 0; i < defs.Count; i++)
        {
            ProcessDef def = defs[i];
            string where = $"[processes[{i}]]";

            if (string.IsNullOrWhiteSpace(def.Id))
            {
                errors.Add($"{where} 缺少 id。");
            }
            else if (!seenIds.Add(def.Id))
            {
                errors.Add($"{where} 工序 id 重复：{def.Id}");
            }

            if (string.IsNullOrWhiteSpace(def.Name))
            {
                errors.Add($"{where}({def.Id}) 缺少 name。");
            }

            if (!Dimensions.IsValid(def.SkillDimension))
            {
                errors.Add(
                    $"{where}({def.Id}) skillDimension \"{def.SkillDimension}\" 不合法（合法：{string.Join("/", Dimensions.All)}）。");
            }

            if (def.WorkloadPerEpisode <= 0)
            {
                errors.Add($"{where}({def.Id}) workloadPerEpisode 必须为正数，当前 {def.WorkloadPerEpisode}。");
            }
        }

        // order 只用于显示排序，仍要求从 1 连续编号（约定俗成，避免 UI 排序歧义）。
        for (int i = 0; i < defs.Count; i++)
        {
            if (defs[i].Order != i + 1)
            {
                errors.Add($"[processes[{i}]]({defs[i].Id}) order 必须从 1 连续编号，当前第 {i} 项 order = {defs[i].Order}。");
            }
        }
    }

    private static void ValidateJobs(List<JobDef> defs, List<ProcessDef> processes, List<string> errors)
    {
        if (defs.Count == 0)
        {
            errors.Add("[jobs] 至少需要一个职种。");
            return;
        }

        var processIds = new HashSet<string>();
        foreach (ProcessDef process in processes)
        {
            if (!string.IsNullOrWhiteSpace(process.Id))
            {
                processIds.Add(process.Id);
            }
        }

        var seenIds = new HashSet<string>();
        for (int i = 0; i < defs.Count; i++)
        {
            JobDef def = defs[i];
            string where = $"[jobs[{i}]]";

            if (string.IsNullOrWhiteSpace(def.Id))
            {
                errors.Add($"{where} 缺少 id。");
            }
            else if (!seenIds.Add(def.Id))
            {
                errors.Add($"{where} 职种 id 重复：{def.Id}");
            }

            if (string.IsNullOrWhiteSpace(def.Name))
            {
                errors.Add($"{where}({def.Id}) 缺少 name。");
            }

            foreach (string processId in def.Processes)
            {
                if (!processIds.Contains(processId))
                {
                    errors.Add($"{where}({def.Id}) processes 引用了不存在的工序 id：{processId}");
                }
            }

            // v0.33：主 / 副属性必须是八项之一；年代系数曲线 x 严格递增、y 非负。
            if (def.Dimension.Length > 0 && !Dimensions.IsDepartmentSkill(def.Dimension))
            {
                errors.Add($"{where}({def.Id}) dimension \"{def.Dimension}\" 不合法。");
            }

            if (def.SubDimension.Length > 0 && !Dimensions.IsDepartmentSkill(def.SubDimension))
            {
                errors.Add($"{where}({def.Id}) subDimension \"{def.SubDimension}\" 不合法。");
            }

            for (int k = 0; k < def.EraCurve.Count; k++)
            {
                if (def.EraCurve[k].Y < 0 || (k > 0 && def.EraCurve[k].X <= def.EraCurve[k - 1].X))
                {
                    errors.Add($"{where}({def.Id}) eraCurve 需要 x 严格递增、y 非负。");
                    break;
                }
            }
        }
    }

    private static void ValidateBalance(
        BalanceDef balance, List<JobDef> jobs, List<ProcessDef> processes, List<string> errors)
    {
        // 速度曲线：至少 2 个点、x 严格递增、y 为正。
        ValidateCurve(balance.SpeedCurve, "balance.speedCurve", errors);
        ValidateCurve(balance.FatigueCurve, "balance.fatigueCurve", errors);
        // v0.24.2：评论条数曲线（可选，为空 = 固定条数）
        foreach ((List<CurvePoint> curve, string name) in new[]
        {
            (balance.Comments.DanmakuByViewers, "danmakuByViewers"),
            (balance.Comments.CommentByViewers, "commentByViewers"),
            (balance.Comments.TrendByViewers, "trendByViewers"),
        })
        {
            if (curve.Count > 0)
            {
                ValidateCurve(curve, "balance.comments." + name, errors);
            }
        }

        if (balance.LoadMultipliers.Count != 5)
        {
            errors.Add($"[balance] loadMultipliers 必须恰好 5 项（负担 0～4），当前 {balance.LoadMultipliers.Count} 项。");
        }
        else
        {
            foreach (int multiplier in balance.LoadMultipliers)
            {
                if (multiplier <= 0)
                {
                    errors.Add($"[balance] loadMultipliers 每项必须为正（千分比整数），当前含 {multiplier}。");
                    break;
                }
            }
        }

        // jobs.json 里每个职种都必须有基础产能（可为 0，如音响、宣传）。
        foreach (JobDef job in jobs)
        {
            if (!string.IsNullOrWhiteSpace(job.Id) && !balance.BaseWeeklyCapacity.ContainsKey(job.Id))
            {
                errors.Add($"[balance] baseWeeklyCapacity 缺少职种 {job.Id} 的条目（不产出可填 0）。");
            }
        }

        foreach (KeyValuePair<string, int> pair in balance.BaseWeeklyCapacity)
        {
            if (pair.Value < 0)
            {
                errors.Add($"[balance] baseWeeklyCapacity[{pair.Key}] 不能为负，当前 {pair.Value}。");
            }
        }

        // 纯外包工序（allowedJobs 为空）必须有正的外包周产能。
        foreach (ProcessDef process in processes)
        {
            if (process.AllowedJobs.Count == 0 && !string.IsNullOrWhiteSpace(process.Id))
            {
                if (!balance.OutsourcedWeeklyCapacity.TryGetValue(process.Id, out int capacity) || capacity <= 0)
                {
                    errors.Add($"[balance] 工序 {process.Id} 无可参与职种（纯外包），outsourcedWeeklyCapacity 必须为正。");
                }
            }
        }

        if (balance.FatigueRecoveryPerIdleWeek < 0
            || balance.NormalNetFatiguePerWeek < 0
            || balance.OvertimeNetFatiguePerWeek < 0
            || balance.NormalFatigueCap < 0
            || balance.NormalFatigueDeclinePerWeek < 0
            || balance.MaxFatigue <= 0)
        {
            errors.Add("[balance] 疲劳参数不能为负，maxFatigue 必须为正。");
        }

        if (balance.NormalFatigueCap > balance.MaxFatigue)
        {
            errors.Add($"[balance] normalFatigueCap({balance.NormalFatigueCap}) 不能超过 maxFatigue({balance.MaxFatigue})。");
        }

        if (balance.OvertimeMultiplier < 1000)
        {
            errors.Add($"[balance] overtimeMultiplier 必须 ≥ 1000（千分比），当前 {balance.OvertimeMultiplier}。");
        }

        if (balance.DeliveryLeadWeeks < 1)
        {
            errors.Add($"[balance] deliveryLeadWeeks 必须 ≥ 1，当前 {balance.DeliveryLeadWeeks}。");
        }

        if (balance.DeadlineWarningWeeks < 0)
        {
            errors.Add($"[balance] deadlineWarningWeeks 不能为负，当前 {balance.DeadlineWarningWeeks}。");
        }

        if (balance.ForcedDeliveryThreshold <= 0 || balance.ForcedDeliveryThreshold > 1000)
        {
            errors.Add($"[balance] forcedDeliveryThreshold 必须在 (0, 1000]（千分比），当前 {balance.ForcedDeliveryThreshold}。");
        }

        if (balance.StartingRoomCapacity <= 0)
        {
            errors.Add($"[balance] startingRoomCapacity 必须为正，当前 {balance.StartingRoomCapacity}。");
        }

        // v0.6 质量参数。
        void CheckRange(string name, int value, int min, int max)
        {
            if (value < min || value > max)
            {
                errors.Add($"[balance] {name} 必须在 [{min}, {max}]，当前 {value}。");
            }
        }

        CheckRange("qualityVariance", balance.QualityVariance, 0, 100);
        CheckRange("leaderPull", balance.LeaderPull, 0, 1000);
        CheckRange("leaderBonusThreshold", balance.LeaderBonusThreshold, 0, 100);
        CheckRange("leaderBonusPerPoint", balance.LeaderBonusPerPoint, 0, 100);
        CheckRange("leaderBonusCap", balance.LeaderBonusCap, 0, 1000);
        CheckRange("departmentMainPermille", balance.DepartmentMainPermille, 0, 1000);
        CheckRange("outsourcedQuality", balance.OutsourcedQuality, 0, 100);
        CheckRange("godAnimationThreshold", balance.GodAnimationThreshold, 0, 101);
        CheckRange("evaluationKeyWeight", balance.EvaluationKeyWeight, 0, 1000);
        CheckRange("evaluationWorstCount", balance.EvaluationWorstCount, 0, 12);
        CheckRange("evaluationWorstPenalty", balance.EvaluationWorstPenalty, 0, 1000);
        CheckRange("animationStabilityScale", balance.AnimationStabilityScale, 0, 10000);
        CheckRange("animationVolatilityPenalty", balance.AnimationVolatilityPenalty, 0, 1000);
        CheckRange("softRulePenalty", balance.SoftRulePenalty, 0, 100);

        // v0.8 人气参数。
        CheckRange("popularityBaseGain", balance.PopularityBaseGain, 0, 10000);
        CheckRange("popularityFeaturedExposure", balance.PopularityFeaturedExposure, 0, 10000);
        CheckRange("popularityLeadExposure", balance.PopularityLeadExposure, 0, 10000);
        CheckRange("popularityMainExposure", balance.PopularityMainExposure, 0, 10000);
        CheckRange("popularitySupportExposure", balance.PopularitySupportExposure, 0, 10000);
        CheckRange("popularityGodAnimationBonus", balance.PopularityGodAnimationBonus, 1000, 10000);
        CheckRange("affectionRate", balance.AffectionRate, 0, 1000);
        CheckRange("attentionDecay", balance.AttentionDecay, 0, 1000);
        CheckRange("relationshipHeatGain", balance.RelationshipHeatGain, 0, 10000);
        CheckRange("swapAttentionPenalty", balance.SwapAttentionPenalty, 0, 1000);
        if (balance.PopularityQualityCurve.Count > 0)
        {
            ValidateCurve(balance.PopularityQualityCurve, "balance.popularityQualityCurve", errors);
        }

        if (!string.IsNullOrEmpty(balance.CardLockProcessId) && !processes.Exists(p => p.Id == balance.CardLockProcessId))
        {
            errors.Add($"[balance] cardLockProcessId 引用了不存在的工序：\"{balance.CardLockProcessId}\"。");
        }

        // v0.9 经济参数（金额为万日元整数）。
        CheckRange("startingFunds", balance.StartingFunds, 0, 1000000);
        CheckRange("overtimePayMultiplier", balance.OvertimePayMultiplier, 1000, 5000);
        CheckRange("rentPerSeat", balance.RentPerSeat, 0, 10000);
        CheckRange("licenseFeeBase", balance.LicenseFeeBase, 0, 100000);
        CheckRange("completionRevenueWeeks", balance.CompletionRevenueWeeks, 1, 52);
        foreach (KeyValuePair<string, int> pair in balance.BaseWeeklySalary)
        {
            if (pair.Value < 0 || !jobs.Exists(j => j.Id == pair.Key))
            {
                errors.Add($"[balance] baseWeeklySalary[{pair.Key}] 必须是已有职种且不为负，当前 {pair.Value}。");
            }
        }

        foreach (KeyValuePair<string, int> pair in balance.OutsourceCostPerEpisode)
        {
            if (pair.Value < 0 || !processes.Exists(p => p.Id == pair.Key))
            {
                errors.Add($"[balance] outsourceCostPerEpisode[{pair.Key}] 必须是已有工序且不为负，当前 {pair.Value}。");
            }
        }

        // v0.15 签约金与外单。
        CheckRange("signingWeeks", balance.SigningWeeks, 0, 200);
        CheckRange("starSigningEscalation", balance.StarSigningEscalation, 0, 5000);
        CheckRange("externalOfferChance", balance.ExternalOfferChance, 0, 1000);
        CheckRange("busySeasonWeeks", balance.BusySeasonWeeks, 0, 12);
        CheckRange("busySeasonMultiplier", balance.BusySeasonMultiplier, 1000, 5000);
        CheckRange("externalOfferWeeks", balance.ExternalOfferWeeks, 1, 12);
        CheckRange("externalFullPayPower", balance.ExternalFullPayPower, 1, 2000);
        CheckRange("externalFailPower", balance.ExternalFailPower, 0, 2000);
        DepartmentBalanceDef d = balance.Department;
        CheckRange("department.offerChancePerStar", d.OfferChancePerStar, 0, 1000);
        CheckRange("department.payPerStar", d.PayPerStar, 0, 5000);
        CheckRange("department.clientCooldownWeeks", d.ClientCooldownWeeks, 0, 520);
        CheckRange("department.castingWaiverWeeks", d.CastingWaiverWeeks, 1, 104);
        CheckRange("department.bdFixPerQuality", d.BdFixPerQuality, 0, 1000);
        CheckRange("department.godSongThreshold", d.GodSongThreshold, 0, 101);
        CheckRange("department.godSongSoundtrack", d.GodSongSoundtrack, 0, 1000);
        CheckRange("department.brandMaxLevel", d.BrandMaxLevel, 0, 10);
        CheckRange("department.brandDecayWeeks", d.BrandDecayWeeks, 1, 520);
        CheckRange("department.brandPremiumCut", d.BrandPremiumCut, 0, 1000);
        CheckRange("department.reminderWeeks", d.ReminderWeeks, 0, 12);
        CoverageBalanceDef cov = balance.Coverage; // v0.40 质量部 + 人力部
        CheckRange("coverage.memberFloor", cov.MemberFloor, 0, 100);
        CheckRange("coverage.qualityShare", cov.QualityShare, 1, 1000);
        CheckRange("coverage.hrShare", cov.HrShare, 1, 1000);
        CheckRange("coverage.marketShare", cov.MarketShare, 1, 1000);
        if (cov.EstimateHalfWidth.Count is not (0 or 2))
        {
            errors.Add("[balance] coverage.estimateHalfWidth 要么不写，要么两项（覆盖率 0 / 满时的半宽‰）。");
        }

        foreach (int half in cov.EstimateHalfWidth)
        {
            CheckRange("coverage.estimateHalfWidth[]", half, 0, 1000);
        }
        if (cov.Thresholds.Count is not (0 or 5))
        {
            errors.Add("[balance] coverage.thresholds 要么不写（部门没有档位功能），要么正好 5 档。");
        }

        for (int i = 0; i < cov.Thresholds.Count; i++)
        {
            CheckRange($"coverage.thresholds[{i}]", cov.Thresholds[i], i == 0 ? 0 : cov.Thresholds[i - 1], 1000);
        }

        CheckRange("coverage.outsourceBreakdownPermille", cov.OutsourceBreakdownPermille, 0, 1000);
        CheckRange("coverage.censorPenaltyPermille", cov.CensorPenaltyPermille, 0, 1000);
        CheckRange("coverage.studioBreakdownPermille", cov.StudioBreakdownPermille, 0, 1000);
        CheckRange("coverage.attachRepairPoints", cov.AttachRepairPoints, 0, 1000);
        CheckRange("coverage.researchWom", cov.ResearchWom, 0, 1000);
        CheckRange("coverage.potentialRangeHalfWidth", cov.PotentialRangeHalfWidth, 0, 50);
        CheckRange("coverage.loyaltyLow", cov.LoyaltyLow, 0, 1000);
        CheckRange("coverage.loyaltyHigh", cov.LoyaltyHigh, cov.LoyaltyLow, 1000);
        CheckRange("coverage.loyaltyLossPermille", cov.LoyaltyLossPermille, 0, 1000);
        CheckRange("coverage.raiseGapHr", cov.RaiseGapHr, 1, 100);
        CheckRange("coverage.signingPermille", cov.SigningPermille, 0, 1000);
        CheckRange("coverage.fireMoralePermille", cov.FireMoralePermille, 0, 1000);
        CheckRange("coverage.traineesPerHr", cov.TraineesPerHr, 1, 50);
        CheckRange("coverage.headhuntListedWeeks", cov.HeadhuntListedWeeks, 1, 52);
        CheckRange("coverage.headhuntBaseSkill", cov.HeadhuntBaseSkill, 1, 100);
        foreach (int gain in cov.PotentialGains)
        {
            CheckRange("coverage.potentialGains[]", gain, 0, 50);
        }

        foreach (HeadhuntTierDef h in cov.HeadhuntTiers)
        {
            if (!balance.Talent.Tiers.Exists(x => x.Id == h.Tier))
            {
                errors.Add($"[balance] coverage.headhuntTiers：没有这个人才档次（{h.Tier}）。");
            }

            CheckRange($"coverage.headhuntTiers[{h.Tier}].cost", h.Cost, 0, 100000);
            CheckRange($"coverage.headhuntTiers[{h.Tier}].chance", h.Chance, 0, 1000);
        }

        // v0.16 声优与角色星级。
        VoiceBalanceDef voice = balance.Voice;
        CheckRange("voice.baseChance", voice.BaseChance, 0, 1000);
        CheckRange("voice.cooldownWeeks", voice.CooldownWeeks, 0, 52);
        CheckRange("voice.counterRaise", voice.CounterRaise, 1000, 3000);
        CheckRange("voice.personalityMatch", voice.PersonalityMatch, 1000, 3000);
        CheckRange("voice.fameShare", voice.FameShare, 0, 1000);
        for (int i = 1; i < balance.CharacterStarThresholds.Count; i++)
        {
            if (balance.CharacterStarThresholds[i] <= balance.CharacterStarThresholds[i - 1])
            {
                errors.Add("[balance] characterStarThresholds 必须严格递增。");
            }
        }

        // v0.19 分数体系。
        ScoreBalanceDef score = balance.Score;
        // 累加制起没有旧口径：没配的曲线（测试 fixture、小 mod、崩坏曲线）补默认值。
        score.FillDefaultCurves();

        CheckRange("score.contributionDivisor", score.ContributionDivisor, 1, 10000);
        CheckRange("score.benchmarkBase", score.BenchmarkBase, 1, 1000000);
        CheckRange("score.breakdownCheckPoints", score.BreakdownCheckPoints, 1, 10000);
        CheckRange("score.breakdownBaseChance", score.BreakdownBaseChance, 0, 1000000);
        CheckRange("score.breakdownStabilityBase", score.BreakdownStabilityBase, 1000, 3000);
        CheckRange("score.breakdownFatigueScale", score.BreakdownFatigueScale, 0, 10000);
        CheckRange("score.breakdownOvertimeFactor", score.BreakdownOvertimeFactor, 0, 10000);
        CheckRange("score.breakdownLoadBase", score.BreakdownLoadBase, 0, 10000);
        CheckRange("score.breakdownLoadPerLevel", score.BreakdownLoadPerLevel, 0, 10000);
        CheckRange("score.majorBreakdownMin", score.MajorBreakdownMin, 1, 1000);
        CheckRange("score.majorBreakdownPermille", score.MajorBreakdownPermille, 0, 1000);
        CheckRange("score.shortfallBreakdownPermille", score.ShortfallBreakdownPermille, 0, 1000);
        CheckRange("score.dimensionBaseWeight", score.DimensionBaseWeight, 1, 100); // 底权重至少 1：不允许有一维完全不算
        CheckRange("score.dimensionFocusWeight", score.DimensionFocusWeight, 0, 100);
        CheckRange("score.godAnimationMaxBreakdownPermille", score.GodAnimationMaxBreakdownPermille, 0, 1000);
        CheckRange("score.autoPolishEfficiency", score.AutoPolishEfficiency, 0, 1000);
        CheckRange("score.autoPolishCap", score.AutoPolishCap, 0, 1000);
        CheckRange("score.repairCheckPoints", score.RepairCheckPoints, 1, 10000);
        CheckRange("score.repairBaseChance", score.RepairBaseChance, 0, 1000);
        CheckRange("score.repairStabilityBase", score.RepairStabilityBase, 0, 3000);
        CheckRange("score.repairFatigueScale", score.RepairFatigueScale, 0, 1000);
        CheckRange("score.dimensionPercentSoftCap", score.DimensionPercentSoftCap, 0, 10000);
        CheckRange("score.dimensionPercentFloor", score.DimensionPercentFloor, -999, 0); // 不让一维被扣到 0
        CheckRange("score.bonusPointsSoftCap", score.BonusPointsSoftCap, 0, 1000);
        CheckRange("score.bonusPointsFloor", score.BonusPointsFloor, -1000, 0);
        CheckRange("score.benchmarkYearGrowth", score.BenchmarkYearGrowth, 0, 500);
        CheckRange("score.rivalSwing", score.RivalSwing, 0, 500);
        CheckRange("score.bonusRatioPerPoint", score.BonusRatioPerPoint, 0, 1000);
        if (score.RatingCurve.Exists(p => p.Y > 100))
        {
            errors.Add("[balance] score.ratingCurve 的 y（质量）不能超过 100。");
        }

        var knownLayers = new List<string>(Model.ScoreLayers.Episode);
        knownLayers.AddRange(Model.ScoreLayers.Work);
        foreach (ScoreLayerDef layer in score.Layers)
        {
            if (!knownLayers.Contains(layer.Id) || layer.Min > 0 || layer.Max < 0 || layer.Min <= -1000)
            {
                errors.Add($"[balance] score.layers：未知层或范围不对（需要 -1000 < min ≤ 0 ≤ max）：{layer.Id} [{layer.Min}, {layer.Max}]。");
            }
        }

        // v0.20 热度。
        HeatBalanceDef heat = balance.Heat;
        if (heat.Enabled)
        {
            CheckRange("heat.expectMin", heat.ExpectMin, 1, 1000);
            CheckRange("heat.expectMax", heat.ExpectMax, 1000, 100000);
            CheckRange("heat.churn", heat.Churn, 0, 1000);
            CheckRange("heat.stepMin", heat.StepMin, -999, 0);
            CheckRange("heat.stepMax", heat.StepMax, 0, 10000);
            CheckRange("heat.softCap", heat.SoftCap, 1000, 1000000);
            CheckRange("heat.gapMax", heat.GapMax, 0, 900);
        }

        // v0.25 制作规格。
        BudgetBalanceDef budget = balance.Budget;
        if (budget.Enabled)
        {
            var tierIds = new HashSet<string>();
            foreach (BudgetTierDef tier in budget.Tiers)
            {
                if (string.IsNullOrWhiteSpace(tier.Id) || !tierIds.Add(tier.Id))
                {
                    errors.Add($"[balance] budget.tiers：id 为空或重复（{tier.Id}）。");
                }

                foreach (KeyValuePair<string, int> w in tier.Workload)
                {
                    if (!processes.Exists(p => p.Id == w.Key))
                    {
                        errors.Add($"[balance] budget.tiers({tier.Id}).workload：未知工序 {w.Key}。");
                    }

                    CheckRange($"budget.tiers({tier.Id}).workload.{w.Key}", w.Value, 100, 5000);
                }

                foreach (KeyValuePair<string, int> b in tier.Benchmark)
                {
                    if (!processes.Exists(p => p.Id == b.Key))
                    {
                        errors.Add($"[balance] budget.tiers({tier.Id}).benchmark：未知工序 {b.Key}。");
                    }

                    CheckRange($"budget.tiers({tier.Id}).benchmark.{b.Key}", b.Value, 100, 5000);
                }

                CheckRange($"budget.tiers({tier.Id}).revenuePermille", tier.RevenuePermille, 1, 10000);
            }

            if (!tierIds.Contains(budget.DefaultTier))
            {
                errors.Add($"[balance] budget.defaultTier（{budget.DefaultTier}）不在 tiers 里。");
            }

            CheckRange("budget.longSeriesRevenuePermille", budget.LongSeriesRevenuePermille, 0, 1000);
            CheckRange("budget.shrinkWom", budget.ShrinkWom, -500, 0);
        }

        // v0.26 出资方式 / 委托公告板。
        CommissionBalanceDef commission = balance.Commission;
        if (commission.Enabled)
        {
            var clientIds = new HashSet<string>();
            foreach (CommissionClientDef client in commission.Clients)
            {
                if (string.IsNullOrWhiteSpace(client.Id) || !clientIds.Add(client.Id))
                {
                    errors.Add($"[balance] commission.clients：id 为空或重复（{client.Id}）。");
                }

                if (client.Source.Length > 0 && Array.IndexOf(new[] { "manga", "lightNovel", "game" }, client.Source) < 0)
                {
                    errors.Add($"[balance] commission.clients({client.Id}).source：未知来源 {client.Source}（可用：manga / lightNovel / game，空 = 原创）。");
                }

                if (client.Slot.Length > 0 && !balance.Audience.Slots.Exists(s => s.Id == client.Slot))
                {
                    errors.Add($"[balance] commission.clients({client.Id}).slot：时段不存在 {client.Slot}。");
                }

                CheckRange($"commission.clients({client.Id}).longChance", client.LongChance, 0, 1000);
                CheckRange($"commission.clients({client.Id}).premiumChance", client.PremiumChance, 0, 1000);
            }

            var clauseIds = new HashSet<string>();
            string[] clauseFields = { "", "voice", "element" };
            foreach (CommissionClauseDef clause in commission.Clauses)
            {
                if (string.IsNullOrWhiteSpace(clause.Id) || !clauseIds.Add(clause.Id))
                {
                    errors.Add($"[balance] commission.clauses：id 为空或重复（{clause.Id}）。");
                }

                if (clause.Kind != "bonus" && clause.Kind != "kpi")
                {
                    errors.Add($"[balance] commission.clauses({clause.Id}).kind：只能是 bonus / kpi。");
                }

                if (clause.Timing != "premiere" && clause.Timing != "evaluation")
                {
                    errors.Add($"[balance] commission.clauses({clause.Id}).timing：只能是 premiere / evaluation。");
                }

                if (Array.IndexOf(clauseFields, clause.Param) < 0)
                {
                    errors.Add($"[balance] commission.clauses({clause.Id}).param：只能是空 / voice / element。");
                }
                else if (clause.Param.Length == 0
                    && (!System.Linq.Enumerable.Contains(Rules.BuiltInAtoms.CompareFields, clause.Field)
                        || !System.Linq.Enumerable.Contains(Rules.BuiltInAtoms.Ops, clause.Op) || clause.Thresholds.Count == 0))
                {
                    errors.Add($"[balance] commission.clauses({clause.Id})：field / op 不是 compare 可用的字段、比较符，或 values 为空。");
                }

                CheckRange($"commission.clauses({clause.Id}).rewardPermille", clause.RewardPermille, 0, 1000);
                CheckRange($"commission.clauses({clause.Id}).penaltyPermille", clause.PenaltyPermille, 0, 1000);
            }

            CheckRange("commission.advancePermille", commission.AdvancePermille, 0, 1000);
            CheckRange("commission.unfinishedPayPermille", commission.UnfinishedPayPermille, 0, 1000);
            CheckRange("commission.feeJitter", commission.FeeJitter, 0, 500);
            CheckRange("commission.feePerEpisode", commission.FeePerEpisode, 1, 100000);
            if (commission.AirByWeeksMax < commission.AirByWeeksMin || commission.AirByWeeksMin < 1)
            {
                errors.Add("[balance] commission.airByWeeksMin / Max：范围不对。");
            }

            foreach (CommissionGradeDef g in commission.Grades)
            {
                CheckRange("commission.grades.minLongChance", g.MinLongChance, 0, 1000);
                CheckRange("commission.grades.minPremiumChance", g.MinPremiumChance, 0, 1000);
                CheckRange("commission.grades.sharePermille", g.SharePermille, 0, 1000);
            }

            // v0.27：信誉、交付底线、按实绩报价。
            CheckRange("commission.repPerKpi", commission.RepPerKpi, 0, 1000);
            CheckRange("commission.floorEvaluation", commission.FloorEvaluation, 0, 100);
            CheckRange("commission.floorPenaltyPermille", commission.FloorPenaltyPermille, 0, 1000);
            CheckRange("commission.trackWorks", commission.TrackWorks, 1, 20);
            CheckRange("commission.trackDefaultPermille", commission.TrackDefaultPermille, 1, 5000);
            CheckRange("commission.tightPreweeks", commission.TightPreweeks, 0, 100);
            for (int i = 0; i < commission.TrackRecord.Count; i++)
            {
                CheckRange($"commission.trackRecord[{i}].feePermille", commission.TrackRecord[i].FeePermille, 1, 5000);
                if (i > 0 && commission.TrackRecord[i].MinEvaluation <= commission.TrackRecord[i - 1].MinEvaluation)
                {
                    errors.Add("[balance] commission.trackRecord：minEvaluation 要严格升序。");
                }
            }
        }

        // v0.27 工作室评级。
        StudioRatingDef rating = balance.StudioRating;
        if (rating.Enabled)
        {
            if (rating.Names.Count < rating.MaxStars)
            {
                errors.Add($"[balance] studioRating.names：至少要 {rating.MaxStars} 个名字（bars 有 {rating.Bars.Count} 根条）。");
            }

            for (int i = 0; i < rating.Bars.Count; i++)
            {
                CheckRange($"studioRating.bars[{i}]", rating.Bars[i], 1, 1_000_000);
            }

            CheckRange("studioRating.carryPermille", rating.CarryPermille, 0, 1000);
            CheckRange("studioRating.minWeeksPerStar", rating.MinWeeksPerStar, 0, 1000);
            CheckRange("studioRating.commissionedPermille", rating.CommissionedPermille, 0, 1000);
            CheckRange("studioRating.logSize", rating.LogSize, 1, 100);
            for (int i = 1; i < rating.EvaluationPoints.Count; i++)
            {
                if (rating.EvaluationPoints[i].X <= rating.EvaluationPoints[i - 1].X)
                {
                    errors.Add("[balance] studioRating.evaluationPoints：x 要严格递增。");
                }
            }

            foreach (KeyValuePair<string, int> start in rating.StartStars)
            {
                CheckRange($"studioRating.startStars.{start.Key}", start.Value, 1, rating.MaxStars);
            }
        }

        // v0.27 士气：0～max，基线在范围内，口碑档按评价升序。
        MoraleDef morale = balance.Morale;
        CheckRange("morale.max", morale.Max, 1, 1000);
        CheckRange("morale.baseline", morale.Baseline, 0, morale.Max);
        CheckRange("morale.driftPerWeek", morale.DriftPerWeek, 0, morale.Max);
        for (int i = 0; i < morale.Acclaim.Count; i++)
        {
            CheckRange($"morale.acclaim[{i}].morale", morale.Acclaim[i].Morale, -morale.Max, morale.Max);
            if (i > 0 && morale.Acclaim[i].MinEvaluation <= morale.Acclaim[i - 1].MinEvaluation)
            {
                errors.Add("[balance] morale.acclaim：minEvaluation 要严格升序。");
            }
        }

        for (int i = 0; i < balance.MoraleCurve.Count; i++)
        {
            if (balance.MoraleCurve[i].X < 0 || balance.MoraleCurve[i].X > morale.Max)
            {
                errors.Add($"[balance] moraleCurve[{i}]：x 要在 0～morale.max（{morale.Max}）之间。");
            }
        }

        string[] positions = { "first", "early", "late", "notLate", "last", "notLast" };
        foreach (SlotRuleDef rule in score.SlotRules)
        {
            if (Array.IndexOf(positions, rule.Position) < 0)
            {
                errors.Add($"[balance] score.slotRules：未知位置 {rule.Position}（可用：{string.Join(" / ", positions)}）。");
            }
        }

        foreach ((List<CurvePoint> curve, string name) in new[]
                 {
                     (score.SkillValueCurve, "score.skillValueCurve"),
                     (score.PerformanceCurve, "score.performanceCurve"),
                     (score.RatingCurve, "score.ratingCurve"),
                     (voice.AskCurve, "voice.askCurve"),
                     (voice.PriceCurve, "voice.priceCurve"),
                     (voice.ActingCurve, "voice.actingCurve"),
                     (balance.Heat.VoiceFameCurve, "heat.voiceFameCurve"),
                     (balance.Heat.WordOfMouthCurve, "heat.wordOfMouthCurve"),
                     (balance.Heat.CoreFanCurve, "heat.coreFanCurve"),
                     (balance.Heat.LicenseExpectCurve, "heat.licenseExpectCurve"),
                     (balance.StudioRating.ChartEvaluationCurve, "studioRating.chartEvaluationCurve"),
                 })
        {
            if (curve.Count > 0)
            {
                ValidateCurve(curve, "balance." + name, errors);
            }
        }

        foreach ((List<CurvePoint> curve, string name) in new[]
                 {
                     (balance.SalarySkillCurve, "salarySkillCurve"),
                     (balance.LicenseQualityCurve, "licenseQualityCurve"),
                     (balance.CompletionRevenueCurve, "completionRevenueCurve"),
                     (balance.MoraleCurve, "moraleCurve"),
                     (balance.Ip.Sequel.ReturnCurve, "ip.sequel.returnCurve"),
                 })
        {
            if (curve.Count > 0)
            {
                ValidateCurve(curve, "balance." + name, errors);
            }
        }

        // v0.27 续作观众：新观众比例‰ 在 [0, 1000]。
        for (int i = 0; i < balance.Ip.Sequel.NewcomerBySeason.Count; i++)
        {
            CheckRange($"ip.sequel.newcomerBySeason[{i}]", balance.Ip.Sequel.NewcomerBySeason[i], 0, 1000);
        }

        // v0.27.4 培养档次：id 不重复，学费非负，经验倍率 ≥ 1000‰，周数 ≥ 1。
        var trainingIds = new HashSet<string>();
        foreach (TrainingTierDef training in balance.Talent.TrainingTiers)
        {
            if (string.IsNullOrWhiteSpace(training.Id) || !trainingIds.Add(training.Id))
            {
                errors.Add($"[balance] talent.trainingTiers：id 为空或重复（{training.Id}）。");
            }

            CheckRange($"talent.trainingTiers[{training.Id}].fee", training.Fee, 0, 10000);
            CheckRange($"talent.trainingTiers[{training.Id}].exp", training.Exp, 1000, 100000);
            CheckRange($"talent.trainingTiers[{training.Id}].weeks", training.Weeks, 1, 96);
        }

        // v0.27.3 续作落差：都非负，封顶不超过 1000‰。
        SequelAudienceDef sq = balance.Ip.Sequel;
        CheckRange("ip.sequel.letdownTolerance", sq.LetdownTolerance, 0, 100);
        CheckRange("ip.sequel.letdownPerPoint", sq.LetdownPerPoint, 0, 1000);
        CheckRange("ip.sequel.letdownMax", sq.LetdownMax, 0, 1000);
        CheckRange("ip.sequel.premiereLetdownPerPoint", sq.PremiereLetdownPerPoint, 0, 1000);
        CheckRange("ip.sequel.premiereLetdownMax", sq.PremiereLetdownMax, 0, 1000);
        CheckRange("ip.sequel.steadyCoreFanPermille", sq.SteadyCoreFanPermille, 0, 1000);
        CheckRange("ip.sequel.returnHypePermille", sq.ReturnHypePermille, 0, 1000);

        // 完成度权重：每道工序都必须出现且为正。
        foreach (ProcessDef process in processes)
        {
            if (string.IsNullOrWhiteSpace(process.Id))
            {
                continue;
            }

            if (!balance.ProcessWeights.TryGetValue(process.Id, out int weight))
            {
                errors.Add($"[balance] processWeights 缺少工序 {process.Id} 的条目。");
            }
            else if (weight <= 0)
            {
                errors.Add($"[balance] processWeights[{process.Id}] 必须为正数，当前 {weight}。");
            }
        }

        var processIdsHashSet = new HashSet<string>();
        foreach (ProcessDef process in processes)
        {
            if (!string.IsNullOrWhiteSpace(process.Id))
            {
                processIdsHashSet.Add(process.Id);
            }
        }

        foreach (KeyValuePair<string, int> pair in balance.ProcessWeights)
        {
            if (!processIdsHashSet.Contains(pair.Key))
            {
                errors.Add($"[balance] processWeights 含未知工序 id：{pair.Key}");
            }
        }
    }

    private static void ValidateCurve(List<CurvePoint> curve, string name, List<string> errors)
    {
        if (curve.Count < 2)
        {
            errors.Add($"[{name}] 至少需要 2 个控制点。");
            return;
        }

        for (int i = 0; i < curve.Count; i++)
        {
            if (curve[i].Y <= 0)
            {
                errors.Add($"[{name}] 控制点的 y（千分比倍率）必须为正数，第 {i} 项 y = {curve[i].Y}。");
            }

            if (i > 0 && curve[i].X <= curve[i - 1].X)
            {
                errors.Add($"[{name}] 控制点的 x 必须严格递增，第 {i} 项 x = {curve[i].X}。");
            }
        }
    }

    /// <summary>跨文件引用与依赖图校验：allowedJobs 引用 jobs.json；dependsOn 引用 processes.json 且无环。</summary>
    private static void ValidateCrossReferences(List<ProcessDef> processes, List<JobDef> jobs, List<string> errors)
    {
        var jobIds = new HashSet<string>();
        foreach (JobDef job in jobs)
        {
            if (!string.IsNullOrWhiteSpace(job.Id))
            {
                jobIds.Add(job.Id);
            }
        }

        var processIds = new HashSet<string>();
        var dependencies = new Dictionary<string, List<string>>();
        foreach (ProcessDef process in processes)
        {
            if (string.IsNullOrWhiteSpace(process.Id))
            {
                continue;
            }

            processIds.Add(process.Id);
            dependencies[process.Id] = process.DependsOn;

            foreach (string jobId in process.AllowedJobs)
            {
                if (!jobIds.Contains(jobId))
                {
                    errors.Add($"[processes]({process.Id}) allowedJobs 引用了不存在的职种 id：{jobId}");
                }
            }
        }

        // dependsOn 引用检查（全集收集完毕后）。
        foreach (ProcessDef process in processes)
        {
            foreach (string upstream in process.DependsOn)
            {
                if (!processIds.Contains(upstream))
                {
                    errors.Add($"[processes]({process.Id}) dependsOn 引用了不存在的工序 id：{upstream}");
                }
            }
        }

        // 拓扑序校验：order 必须是合法拓扑序（所有依赖的 order 严格小于本工序）。
        // 推进逻辑按 List 顺序遍历，此规则保证同周内先算上游、下游看到的是周初状态。
        var orderById = new Dictionary<string, int>();
        foreach (ProcessDef process in processes)
        {
            if (!string.IsNullOrWhiteSpace(process.Id))
            {
                orderById[process.Id] = process.Order;
            }
        }

        foreach (ProcessDef process in processes)
        {
            foreach (string upstream in process.DependsOn)
            {
                if (orderById.TryGetValue(upstream, out int upstreamOrder)
                    && upstreamOrder >= process.Order)
                {
                    errors.Add(
                        $"[processes]({process.Id}) order 不是合法拓扑序：依赖 {upstream}(order {upstreamOrder}) 必须排在本工序(order {process.Order})之前。");
                }
            }
        }

        // 环检测：DFS，三色标记。
        var color = new Dictionary<string, int>(); // 0 未访问 1 访问中 2 完成
        foreach (string id in processIds)
        {
            color[id] = 0;
        }

        foreach (string id in processIds)
        {
            if (color[id] == 0)
            {
                Dfs(id, dependencies, color, processIds, errors);
            }
        }
    }

    private static void Dfs(
        string id,
        Dictionary<string, List<string>> dependencies,
        Dictionary<string, int> color,
        HashSet<string> processIds,
        List<string> errors)
    {
        color[id] = 1;
        if (dependencies.TryGetValue(id, out List<string>? upstreams))
        {
            foreach (string upstream in upstreams)
            {
                if (!processIds.Contains(upstream))
                {
                    continue; // 引用不存在已单独报错
                }

                if (color[upstream] == 1)
                {
                    errors.Add($"[processes] 依赖成环：{id} → {upstream} → … → {id}");
                }
                else if (color[upstream] == 0)
                {
                    Dfs(upstream, dependencies, color, processIds, errors);
                }
            }
        }

        color[id] = 2;
    }
}
