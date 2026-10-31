using System;
using System.IO;
using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json.Linq;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.8：多目录叠加加载 + 命名空间 ID（tests/fixtures/mod-sample）。</summary>
public class ModTests
{
    [Fact]
    public void RealData_IdsAreQualifiedWithCore_AndBareLookupsStillWork()
    {
        GameData data = TestEnv.LoadRealData();

        Assert.Equal(new[] { "core" }, data.Namespaces);
        Assert.All(data.EpisodeTypes, t => Assert.StartsWith("core:", t.Id, StringComparison.Ordinal));
        Assert.All(data.CharacterTags, a => Assert.StartsWith("core:", a.Id, StringComparison.Ordinal));
        Assert.All(data.AudienceNotes, n => Assert.StartsWith("core:", n.Id, StringComparison.Ordinal));
        Assert.Same(data.GetEpisodeType("core:intro"), data.GetEpisodeType("intro"));

        // 测试包（命名空间 test）：自己的 id 补 test:，引用 core 的话型卡写完整 ID 原样保留。
        IncidentDef fan = TestEnv.LoadWithTestIncidents().GetIncident("test:fan_demand")!;
        Assert.Contains("episode.swap:core:character", fan.Choices.Find(c => c.Id == "swap")!.Effects);
    }

    [Fact]
    public void Overlay_AddsNewContent_OverridesById_AndMergesBalanceFields()
    {
        // 三层叠加：正式数据 → 事件示例包 → Mod（Mod 覆盖示例包里的一个事件、再加一个自己的）。
        DataLoadResult result = DataLoader.Load(RealDataPath(), TestEnv.FixturePath("incidents-test"), TestEnv.FixturePath("mod-sample"));
        Assert.True(result.Ok, string.Join("\n", result.Errors));
        GameData data = result.Data!;
        DataLoadResult twoLayers = DataLoader.Load(RealDataPath(), TestEnv.FixturePath("incidents-test"));
        Assert.True(twoLayers.Ok, string.Join("\n", twoLayers.Errors));
        GameData core = twoLayers.Data!; // 不去掉正式事件：和三层叠加同口径比较条数

        Assert.Equal(new[] { "core", "test", "sample" }, data.Namespaces);

        // 新增：按包命名空间补全；裸 ID 查询视为 core，所以查不到 Mod 内容。
        Assert.Equal(core.EpisodeTypes.Count + 1, data.EpisodeTypes.Count);
        Assert.NotNull(data.GetEpisodeType("sample:dinosaur"));
        Assert.Null(data.GetEpisodeType("dinosaur"));
        Assert.NotNull(data.GetCharacterTag("sample:paleontologist"));

        // 覆盖：同 ID 整条替换，位置不变。
        Assert.Equal("日常（Mod 改）", data.GetEpisodeType("daily")!.Name);
        Assert.Equal(core.EpisodeTypes.FindIndex(t => t.Id == EpisodeTypeIds.Daily), data.EpisodeTypes.FindIndex(t => t.Id == EpisodeTypeIds.Daily));
        Assert.Equal(500, data.GetIncident("test:deadline_crunch")!.Chance);
        Assert.Equal(core.Incidents.Count + 1, data.Incidents.Count);
        Assert.Contains("episode.swap:sample:dinosaur", data.GetIncident("sample:dino_fans")!.Choices[0].Effects);

        // balance：只改写出现的字段。
        Assert.Equal(7, data.Balance.SoftRulePenalty);
        Assert.Equal(core.Balance.OvertimeMultiplier, data.Balance.OvertimeMultiplier);
        Assert.Equal(core.Balance.SpeedCurve.Count, data.Balance.SpeedCurve.Count);
    }

    [Fact]
    public void ModContent_IsPlayable()
    {
        DataLoadResult result = DataLoader.Load(RealDataPath(), TestEnv.FixturePath("mod-sample"));
        var state = new GameState(2003, 20260926UL, result.Data!);
        ScenarioSetup.AddStandardTeam(state);
        string[] season = (string[])ScenarioSetup.DefaultSeason.Clone();
        season[3] = "sample:dinosaur";
        AnimeWork work = ScenarioSetup.CreateSeason(state, "恐龙", ScenarioSetup.StandardPreweeks, season);
        Character nerd = state.AddCharacter("考据党", ScenarioSetup.Design("core:serious", Gender.Male, new[] { "sample:paleontologist" }));
        ProductionSetup.AddToCast(state, work, nerd.Id, CastRole.Support);
        ProductionSetup.SetFeatured(state, work, work.Episodes[3], nerd.Id);

        ScheduleForecast forecast = ForecastSystem.Run(state, work.Id);

        Assert.True(forecast.Completed);
        Assert.Equal("sample:dinosaur", work.Episodes[3].EpisodeTypeId);
    }

    [Fact]
    public void BadPacks_AreRejected()
    {
        string root = Path.Combine(Path.GetTempPath(), "anime-packs-" + Guid.NewGuid().ToString("N"));
        try
        {
            string noPack = Directory.CreateDirectory(Path.Combine(root, "nopack")).FullName;
            string dupCore = WritePack(root, "dupcore", "core");
            string badNs = WritePack(root, "badns", "Bad NS");
            string badRef = WritePack(root, "badref", "badref");
            File.WriteAllText(Path.Combine(badRef, "incidents.json"), new JObject
            {
                ["incidents"] = new JArray(new JObject
                {
                    ["id"] = "x",
                    ["name"] = "引用错",
                    ["trigger"] = new JObject { ["type"] = "fanDemand" },
                    ["choices"] = new JArray(new JObject
                    {
                        ["id"] = "swap",
                        ["effects"] = new JArray("episode.swap:character"), // 裸 ID → badref:character，不存在
                    }),
                    ["default"] = "swap",
                }),
            }.ToString());
            File.WriteAllText(Path.Combine(badRef, "episode_types.json"), new JObject
            {
                ["episodeTypes"] = new JArray(new JObject
                {
                    ["id"] = "Upper",
                    ["name"] = "大写",
                    ["load"] = 1,
                    ["dimensionWeights"] = new JObject { ["script"] = 1 },
                }),
            }.ToString());

            DataLoadResult result = DataLoader.Load(RealDataPath(), noPack, dupCore, badNs, badRef);

            Assert.False(result.Ok);
            Assert.Contains(result.Errors, e => e.Contains("缺少 pack.json"));
            Assert.Contains(result.Errors, e => e.Contains("命名空间重复：core"));
            Assert.Contains(result.Errors, e => e.Contains("命名空间不合法") && e.Contains("Bad NS"));
            Assert.Contains(result.Errors, e => e.Contains("episode.swap:badref:character") && e.Contains("不存在的话型卡"));
            Assert.Contains(result.Errors, e => e.Contains("badref:Upper") && e.Contains("id 格式不合法"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void BrokenCharacterData_IsRejected()
    {
        string temp = Path.Combine(Path.GetTempPath(), "anime-chars-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            foreach (string file in Directory.GetFiles(RealDataPath(), "*.json"))
            {
                File.Copy(file, Path.Combine(temp, Path.GetFileName(file)));
            }

            // v0.38 人物：外貌萌点缺部件槽、偏好人群不存在；适配表的另一方不存在、CP 档不在 cpBase 里。
            string tagsPath = Path.Combine(temp, "character_tags.json");
            var tags = JObject.Parse(File.ReadAllText(tagsPath));
            var tagList = (JArray)tags["characterTags"]!;
            JToken look = tagList.First(t => (string?)t["kind"] == "look");
            look["slot"] = "tail";
            tagList[0]!["audience"] = new JArray("aliens");
            File.WriteAllText(tagsPath, tags.ToString());

            string fitPath = Path.Combine(temp, "character_fit.json");
            var fit = JObject.Parse(File.ReadAllText(fitPath));
            var fitList = (JArray)fit["characterFit"]!;
            fitList[0]!["other"] = "no-such-tag";
            fitList.First(t => (string?)t["kind"] == "cp")["tier"] = "ultra";
            File.WriteAllText(fitPath, fit.ToString());

            string notesPath = Path.Combine(temp, "audience_notes.json");
            var notes = JObject.Parse(File.ReadAllText(notesPath));
            var list = (JArray)notes["audienceNotes"]!;
            list[0]!["kind"] = "rumor";
            list[1]!["condition"]!["episodeTypeId"] = "no-such-card";
            list[2]!["condition"]!["type"] = "moonPhase";
            list[8]!["condition"]!["softRuleId"] = "no_such_rule";
            File.WriteAllText(notesPath, notes.ToString());

            DataLoadResult result = DataLoader.Load(temp);

            Assert.False(result.Ok);
            Assert.Contains(result.Errors, e => e.Contains("slot"));
            Assert.Contains(result.Errors, e => e.Contains("偏好人群不存在：aliens"));
            Assert.Contains(result.Errors, e => e.Contains("core:no-such-tag"));
            Assert.Contains(result.Errors, e => e.Contains("ultra"));
            Assert.Contains(result.Errors, e => e.Contains("kind \"rumor\""));
            Assert.Contains(result.Errors, e => e.Contains("core:no-such-card"));
            Assert.Contains(result.Errors, e => e.Contains("moonPhase"));
            Assert.Contains(result.Errors, e => e.Contains("no_such_rule"));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Theory]
    [InlineData("core:intro", true)]
    [InlineData("my-mod:dino_2", true)]
    [InlineData("intro", false)]
    [InlineData("a:b:c", false)]
    [InlineData("Core:intro", false)]
    [InlineData(":intro", false)]
    [InlineData("core:", false)]
    public void QualifiedIdFormat(string id, bool valid) => Assert.Equal(valid, ContentIds.IsValidQualified(id));

    private static string RealDataPath() => Path.Combine(TestEnv.FindRepoRoot(), "data");

    private static string WritePack(string root, string name, string ns)
    {
        string dir = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        File.WriteAllText(Path.Combine(dir, "pack.json"), new JObject { ["namespace"] = ns }.ToString());
        return dir;
    }
}
