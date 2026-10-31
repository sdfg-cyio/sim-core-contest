using System.Linq;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.17：企划界面的立项命令与 UI 用的 TryApplyCommand。</summary>
public class CreateWorkTests
{
    private static CreateWorkCommand DefaultCommand(int airStart) => new()
    {
        Title = "放学后，霸王龙在天台等我",
        ElementIds = ScenarioSetup.DefaultElements,
        Cast = ScenarioSetup.DefaultCast.Select((c, i) => new CastSpec
        {
            Name = c.Name, ArchetypeId = c.ArchetypeId, Role = c.Role, Position = ScenarioSetup.DefaultPositions[i],
        }).ToArray(),
        EpisodeTypeIds = ScenarioSetup.DefaultSeason,
        AirStartWeekIndex = airStart,
    };

    [Fact]
    public void CreateWork_MatchesScenarioSetupSeason()
    {
        // 用命令立项与 ScenarioSetup.CreateSeason 得到同样的快照：UI 与脚本场景走同一条路。
        var a = new GameState(2003, 7UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(a);
        ScenarioSetup.CreateSeason(a, "放学后，霸王龙在天台等我", 10);
        IpSystem.EnsureIps(a); // v0.21：脚本场景的作品在第一周补 IP；命令立项时立即建原创 IP，两者结果相同

        var b = new GameState(2003, 7UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(b);
        Assert.Null(new Simulation(b).TryApplyCommand(DefaultCommand(11)));

        Assert.Equal(JsonConvert.SerializeObject(a.Capture()), JsonConvert.SerializeObject(b.Capture()));
    }

    [Fact]
    public void TryApply_RejectsWithReason_AndLeavesStateUntouched()
    {
        var state = new GameState(2003, 7UL, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        string before = JsonConvert.SerializeObject(state.Capture());

        CreateWorkCommand noLead = DefaultCommand(11);
        noLead.Cast = noLead.Cast.Where(c => c.Role != CastRole.Lead).ToArray();
        Assert.Equal("需要正好一名主角。", sim.TryApplyCommand(noLead));

        CreateWorkCommand past = DefaultCommand(0);
        Assert.Contains("必须晚于本周", sim.TryApplyCommand(past));

        CreateWorkCommand badCard = DefaultCommand(11);
        badCard.EpisodeTypeIds = new[] { "core:nope" };
        Assert.Contains("话型卡不存在", sim.TryApplyCommand(badCard));

        Assert.Equal(before, JsonConvert.SerializeObject(state.Capture()));
        Assert.Empty(state.CommandLog);
    }

    [Fact]
    public void CreateWork_DuplicateTitleRejected()
    {
        var state = new GameState(2003, 7UL, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        Assert.Null(sim.TryApplyCommand(DefaultCommand(11)));
        Assert.Contains("已经有一部", sim.TryApplyCommand(DefaultCommand(11)));
        Assert.Single(state.Works);
    }

    [Fact]
    public void CreateSequel_KeepsCastAndElements()
    {
        var state = new GameState(2003, 7UL, TestEnv.LoadRealData());
        var sim = new Simulation(state);
        Assert.Null(sim.TryApplyCommand(DefaultCommand(11)));
        Assert.Null(sim.TryApplyCommand(new CreateSequelCommand { PrequelWorkId = 1, Title = "第二季", Preweeks = 10 }));
        Assert.Equal(2, state.Works.Count);
        Assert.Equal(state.Works[0].Cast.Select(m => m.CharacterId), state.Works[1].Cast.Select(m => m.CharacterId));
        Assert.Equal(state.Works[0].ElementIds, state.Works[1].ElementIds);
        Assert.Contains("已经有一部", sim.TryApplyCommand(new CreateSequelCommand { PrequelWorkId = 1, Title = "第二季", Preweeks = 10 }));
    }

    [Fact]
    public void EffectText_ReadableChinese()
    {
        Assert.Equal("本人休假 2 周", Content.EffectText.Describe("employee.leave:2"));
        Assert.Equal("本人周薪 +20%", Content.EffectText.Describe("employee.salary:200"));
        Assert.Equal("资金 -120万", Content.EffectText.Describe("work.funds:-120"));
        Assert.Equal("全队开始加班", Content.EffectText.Describe("team.overtime:on"));
        // 所有数据里的效果都能翻译（不会原样漏出英文）。
        foreach (Data.IncidentDef def in TestEnv.LoadRealData().Incidents)
        {
            foreach (Data.IncidentChoiceDef choice in def.Choices)
            {
                foreach (string effect in choice.Effects)
                {
                    Assert.NotEqual(effect, Content.EffectText.Describe(effect));
                }
            }
        }
    }

    [Fact]
    public void EventText_DescribesEveryEventOfAFullSeason()
    {
        // 标准团队跑完一季：消息不为空，且不会因为某种事件抛异常。
        var state = NewGame.Create(TestEnv.LoadRealData(), 7UL, 2003, StartType.Standard);
        var sim = new Simulation(state);
        CreateWorkCommand command = DefaultCommand(11);
        command.ElementIds = ScenarioSetup.NewGameElements; // v0.34：新局开研究，恐龙要先研究
        Assert.Null(sim.TryApplyCommand(command));
        int lines = 0;
        for (int i = 0; i < 60 && !GoldenScenario.AllAired(state.Works[0]); i++)
        {
            sim.AdvanceWeek();
            lines += Content.EventText.DescribeAll(state, state.PendingEvents).Count;
            state.PendingEvents.Clear();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }
        }

        Assert.True(state.Works[0].Evaluated);
        Assert.True(lines > 50);
    }
}
