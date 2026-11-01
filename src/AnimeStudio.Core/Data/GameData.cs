using System.Collections.Generic;
using System.Linq;

namespace AnimeStudio.Core.Data;

/// <summary>
/// 加载完成并通过校验的全部配置。加载后只读。
/// 遍历一律用 List（Processes 保证按 Order 有序），不做字典遍历。
/// 内容类 ID（话型卡、事件、原型、观众印象）为 "namespace:key"；查询时不带冒号视为 core（见 ContentIds）。
/// </summary>
public sealed class GameData
{
    public List<EpisodeTypeDef> EpisodeTypes { get; } = new();

    public List<ProcessDef> Processes { get; } = new();

    public List<JobDef> Jobs { get; } = new();

    /// <summary>平衡数值。校验通过的加载结果中必被 DataLoader 赋值。</summary>
    public BalanceDef Balance { get; internal set; } = new();

    private readonly Dictionary<string, EpisodeTypeDef> _episodeTypeById = new();
    private readonly Dictionary<string, ProcessDef> _processById = new();
    private readonly Dictionary<string, JobDef> _jobById = new();

    /// <summary>事件定义（v0.7，文件顺序即检查顺序）。incidents.json 缺失时为空。</summary>
    public List<IncidentDef> Incidents { get; } = new();

    private readonly Dictionary<string, IncidentDef> _incidentById = new();

    /// <summary>人物标签（v0.38，character_tags.json）：性格 / 种族 / 设定萌点 / 外貌萌点。缺失时为空 = 不能建角色。</summary>
    public List<CharacterTagDef> CharacterTags { get; } = new();

    /// <summary>人物适配表（v0.38，character_fit.json）。</summary>
    public List<CharacterFitDef> CharacterFits { get; } = new();

    private Dictionary<string, CharacterTagDef>? _characterTagById;
    private Dictionary<string, string>? _fitTier;        // 「性格|另一方」→ classic / contrast
    private Dictionary<string, List<string>>? _genreTags; // 题材 → 适配的设定萌点 / 种族
    private Dictionary<string, string>? _cpTier;         // 「定位|定位」→ high / mid / low（两个方向都登记）
    private (int Tags, int Fits) _characterIndexed = (-1, -1);

    private void IndexCharacters()
    {
        if (_characterIndexed == (CharacterTags.Count, CharacterFits.Count))
        {
            return;
        }

        _characterTagById = new Dictionary<string, CharacterTagDef>();
        foreach (CharacterTagDef t in CharacterTags)
        {
            _characterTagById[t.Id] = t;
        }

        _fitTier = new Dictionary<string, string>();
        _genreTags = new Dictionary<string, List<string>>();
        _cpTier = new Dictionary<string, string>();
        foreach (CharacterFitDef f in CharacterFits)
        {
            switch (f.Kind)
            {
                case CharacterFitKinds.Fit:
                    _fitTier[f.Personality + "|" + f.Other] = f.Tier;
                    break;
                case CharacterFitKinds.Genre:
                    if (!_genreTags.TryGetValue(f.Element, out List<string>? list))
                    {
                        list = new List<string>();
                        _genreTags[f.Element] = list;
                    }

                    list.Add(f.Tag);
                    break;
                case CharacterFitKinds.Cp:
                    _cpTier[f.RoleA + "|" + f.RoleB] = f.Tier;
                    _cpTier[f.RoleB + "|" + f.RoleA] = f.Tier;
                    break;
            }
        }

        _characterIndexed = (CharacterTags.Count, CharacterFits.Count);
    }

    public CharacterTagDef? GetCharacterTag(string id)
    {
        IndexCharacters();
        return _characterTagById!.TryGetValue(ContentIds.Qualify(id), out CharacterTagDef? t) ? t : null;
    }

    /// <summary>某一类的全部标签（文件顺序）。</summary>
    public List<CharacterTagDef> CharacterTagsOf(string kind) => CharacterTags.FindAll(t => t.Kind == kind);

    /// <summary>性格 × 另一方（标签 id 或定位 id）的适配档；没列 = 空。</summary>
    public string FitTier(string personalityId, string other)
    {
        IndexCharacters();
        string key = ContentIds.Qualify(personalityId) + "|" + (Model.CastRoles.Parse(other) is null ? ContentIds.Qualify(other) : other);
        return _fitTier!.TryGetValue(key, out string? tier) ? tier : string.Empty;
    }

    /// <summary>设定萌点 / 种族 × 题材是否适配。</summary>
    public bool GenreFits(string tagId, string elementId)
    {
        IndexCharacters();
        return _genreTags!.TryGetValue(ContentIds.Qualify(elementId), out List<string>? list) && list.Contains(ContentIds.Qualify(tagId));
    }

    /// <summary>这个题材适配的设定萌点 / 种族（原作生成用）。</summary>
    public IReadOnlyList<string> GenreTags(string elementId)
    {
        IndexCharacters();
        return _genreTags!.TryGetValue(ContentIds.Qualify(elementId), out List<string>? list) ? list : new List<string>();
    }

    /// <summary>两个定位的 CP 档（不分先后）；没列 = 空。</summary>
    public string CpTier(Model.CastRole a, Model.CastRole b)
    {
        IndexCharacters();
        return _cpTier!.TryGetValue(Model.CastRoles.Id(a) + "|" + Model.CastRoles.Id(b), out string? tier) ? tier : string.Empty;
    }

    /// <summary>观众印象 / 期待清单规则（v0.8，文件顺序即判定顺序）。audience_notes.json 缺失时为空。</summary>
    public List<AudienceNoteDef> AudienceNotes { get; } = new();

    /// <summary>已加载的数据包命名空间，按叠加顺序（第一个为基础包）。</summary>
    public List<string> Namespaces { get; } = new();

    /// <summary>题材元素（v0.10）。elements.json 缺失时为空。</summary>
    public List<ElementDef> Elements { get; } = new();

    /// <summary>评论模板（v0.10，内容层，不影响模拟）。comment_templates.json 缺失时为空。</summary>
    public List<CommentTemplateDef> CommentTemplates { get; } = new();

    /// <summary>文本表（v0.10）：各包 lang/zh-CN.json 叠加。</summary>
    public TextTable Text { get; } = new();

    /// <summary>外包公司（v0.13）。outsourcers.json 缺失时为空。</summary>
    public List<OutsourcerDef> Outsourcers { get; } = new();

    /// <summary>对手工作室（v0.27）。rivals.json 缺失时为空（不模拟业界）。</summary>
    public RivalsDef Rivals { get; set; } = new();

    /// <summary>专业部门类型（v0.14）。departments.json 缺失时为空。</summary>
    public List<DepartmentDef> Departments { get; } = new();

    /// <summary>工程包（v0.14）。packages.json 缺失时为空。</summary>
    public List<PackageDef> Packages { get; } = new();

    public DepartmentDef? GetDepartment(string id)
    {
        string qualified = ContentIds.Qualify(id);
        return Departments.Find(d => d.Id == qualified);
    }

    /// <summary>研究项（v0.34，research.json；缺失时为空 = 不开研究，题材全部可用）。按文件顺序。</summary>
    public List<ResearchDef> Research { get; } = new();

    // v0.35：103 项后线性查找进了每周热路径（对手挑题材、委托、竞争），按 id / 题材建索引。
    // Research 只在 DataLoader 里一次性填好；数量变了就重建（测试里手动改列表时也不会读到旧索引）。
    private Dictionary<string, ResearchDef>? _researchById;
    private Dictionary<string, ResearchDef>? _researchByTarget; // 「类|目标」→ 研究项（题材、内核、技法各一项）
    private int _researchIndexed = -1;

    private void IndexResearch()
    {
        if (_researchIndexed == Research.Count)
        {
            return;
        }

        _researchById = new Dictionary<string, ResearchDef>();
        _researchByTarget = new Dictionary<string, ResearchDef>();
        foreach (ResearchDef r in Research)
        {
            _researchById[r.Id] = r;
            string key = r.Kind + "|" + r.Target;
            if ((r.Kind == ResearchKinds.Genre || ResearchKinds.IsSellingPoint(r.Kind)) && !_researchByTarget.ContainsKey(key))
            {
                _researchByTarget[key] = r;
            }
        }

        _researchIndexed = Research.Count;
    }

    public ResearchDef? GetResearch(string id)
    {
        IndexResearch();
        return _researchById!.TryGetValue(ContentIds.Qualify(id), out ResearchDef? r) ? r : null;
    }

    /// <summary>这个题材（带不带命名空间都行）的研究项；没有 = 不用研究。</summary>
    public ResearchDef? GetGenreResearch(string elementId) => GetTargetResearch(ResearchKinds.Genre, elementId);

    /// <summary>某类（genre / theme / technique）某个目标的研究项；没有 = 不用研究。</summary>
    public ResearchDef? GetTargetResearch(string kind, string targetId)
    {
        IndexResearch();
        return _researchByTarget!.TryGetValue(kind + "|" + ContentIds.Qualify(targetId), out ResearchDef? r) ? r : null;
    }

    /// <summary>看点（v0.36，selling_points.json）：内核 + 技法，按文件顺序。缺失时为空 = 不能选看点。</summary>
    public List<SellingPointDef> SellingPoints { get; } = new();

    /// <summary>搭配表（v0.36，pairings.json）。</summary>
    public List<PairingDef> Pairings { get; } = new();

    /// <summary>题材周边（v0.41，merch_genres.json）：缺失时为空 = 没有题材加成。</summary>
    public List<MerchGenreDef> MerchGenres { get; } = new();

    public MerchGenreDef? GetMerchGenre(string elementId)
    {
        string qualified = ContentIds.Qualify(elementId);
        return MerchGenres.Find(g => g.Element == qualified);
    }

    public MerchKindDef? GetMerchKind(string id) => Balance.Merch.Kinds.Find(k => k.Id == id);

    private Dictionary<string, SellingPointDef>? _sellingPointById;
    private Dictionary<string, int>? _pairingTier; // 「类|A|B」→ 半档（两个方向都登记）
    private (int SellingPoints, int Pairings) _sellingPointIndexed = (-1, -1);

    private void IndexSellingPoints()
    {
        if (_sellingPointIndexed == (SellingPoints.Count, Pairings.Count))
        {
            return;
        }

        _sellingPointById = new Dictionary<string, SellingPointDef>();
        foreach (SellingPointDef sp in SellingPoints)
        {
            _sellingPointById[sp.Id] = sp;
        }

        _pairingTier = new Dictionary<string, int>();
        foreach (PairingDef p in Pairings)
        {
            _pairingTier[p.Kind + "|" + p.A + "|" + p.B] = p.Tier;
            if (p.Kind != PairingKinds.ThemeGenre)
            {
                _pairingTier[p.Kind + "|" + p.B + "|" + p.A] = p.Tier; // 题材×题材、内核×内核不分先后
            }
        }

        _sellingPointIndexed = (SellingPoints.Count, Pairings.Count);
    }

    public SellingPointDef? GetSellingPoint(string id)
    {
        IndexSellingPoints();
        return _sellingPointById!.TryGetValue(ContentIds.Qualify(id), out SellingPointDef? sp) ? sp : null;
    }

    /// <summary>搭配档（半档）；没登记 = 0。theme-genre 的 a = 内核、b = 题材。</summary>
    public int PairingTier(string kind, string a, string b)
    {
        IndexSellingPoints();
        return _pairingTier!.TryGetValue(kind + "|" + ContentIds.Qualify(a) + "|" + ContentIds.Qualify(b), out int tier) ? tier : 0;
    }

    /// <summary>声优（v0.16）。voice_actors.json 缺失时为空。</summary>
    public List<VoiceActorDef> VoiceActors { get; } = new();

    public VoiceActorDef? GetVoiceActor(string id)
    {
        string qualified = ContentIds.Qualify(id);
        return VoiceActors.Find(v => v.Id == qualified);
    }

    /// <summary>员工特质（v0.15）。traits.json 缺失时为空。</summary>
    public List<TraitDef> Traits { get; } = new();

    public TraitDef? GetTrait(string id) => Traits.Find(t => t.Id == id);

    public PackageDef? GetPackage(string id)
    {
        string qualified = ContentIds.Qualify(id);
        return Packages.Find(p => p.Id == qualified);
    }

    public OutsourcerDef? GetOutsourcer(string id)
    {
        string qualified = ContentIds.Qualify(id);
        return Outsourcers.Find(o => o.Id == qualified);
    }

    public ElementDef? GetElement(string id)
    {
        string qualified = ContentIds.Qualify(id);
        return Elements.Find(e => e.Id == qualified);
    }

    /// <summary>加载完成后由 DataLoader 调用，构建索引并保证工序按 Order 有序。重复 ID 在校验阶段已拦截。</summary>
    internal void BuildIndexes()
    {
        foreach (EpisodeTypeDef def in EpisodeTypes)
        {
            _episodeTypeById[def.Id] = def;
        }

        // 稳定排序：文件顺序即次序，Order 相同时不交换（校验已保证 Order 从 1 连续）。
        List<ProcessDef> ordered = Processes.OrderBy(p => p.Order).ToList();
        Processes.Clear();
        Processes.AddRange(ordered);
        foreach (ProcessDef def in Processes)
        {
            _processById[def.Id] = def;
        }

        foreach (JobDef def in Jobs)
        {
            _jobById[def.Id] = def;
        }

        foreach (IncidentDef def in Incidents)
        {
            _incidentById[def.Id] = def;
        }

        // 评论模板按题材建索引（v0.11）：没有 element 条件的模板对所有作品可用；
        // 带 element 条件的只挂在第一个要求的题材下（其余条件求值时再查）。
        for (int i = 0; i < CommentTemplates.Count; i++)
        {
            List<string> required = Rules.RuleEngine.RequiredElements(CommentTemplates[i].Conditions);
            if (required.Count == 0)
            {
                _genericTemplates.Add(i);
            }
            else
            {
                if (!_templatesByElement.TryGetValue(required[0], out List<int>? list))
                {
                    list = new List<int>();
                    _templatesByElement[required[0]] = list;
                }

                list.Add(i);
            }
        }
    }

    private readonly List<int> _genericTemplates = new();
    private readonly Dictionary<string, List<int>> _templatesByElement = new();

    /// <summary>
    /// 某作品可能用到的评论模板下标（升序，保持文件顺序）：通用模板 + 作品任一题材下挂的模板。
    /// 模板上万条时也只检查相关的几百条。
    /// </summary>
    public List<int> CommentTemplateCandidates(IReadOnlyList<string> elementIds)
    {
        var result = new List<int>(_genericTemplates);
        foreach (string id in elementIds)
        {
            if (_templatesByElement.TryGetValue(id, out List<int>? list))
            {
                foreach (int index in list)
                {
                    if (!result.Contains(index))
                    {
                        result.Add(index);
                    }
                }
            }
        }

        result.Sort();
        return result;
    }

    // 索引在校验通过后才建立；校验期间（索引为空）退回按列表查找。
    public IncidentDef? GetIncident(string id) =>
        Lookup(_incidentById, Incidents, ContentIds.Qualify(id), d => d.Id);

    public EpisodeTypeDef? GetEpisodeType(string id) =>
        Lookup(_episodeTypeById, EpisodeTypes, ContentIds.Qualify(id), d => d.Id);

    public ProcessDef? GetProcess(string id) => Lookup(_processById, Processes, id, d => d.Id);

    public JobDef? GetJob(string id) => Lookup(_jobById, Jobs, id, d => d.Id);

    private static T? Lookup<T>(Dictionary<string, T> index, List<T> list, string id, System.Func<T, string> key)
        where T : class
    {
        if (index.Count > 0)
        {
            return index.TryGetValue(id, out T? def) ? def : null;
        }

        return list.Find(d => key(d) == id);
    }
}
