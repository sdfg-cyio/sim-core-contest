using System.Linq;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Newtonsoft.Json;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.18：试玩反馈界面修订用到的 Core 接口（预估质量、改名、主副题材、定位、外包报价、声优出价）。</summary>
public class UiRevisionTests
{
    private static (GameState State, Simulation Sim, AnimeWork Work) StandardSeason()
    {
        var state = new GameState(2003, 7UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "放学后，霸王龙在天台等我", 10);
        return (state, new Simulation(state), work);
    }

    [Fact]
    public void PreviewQuality_DoesNotConsumeRandomness()
    {
        // 打开看板（反复预估质量）不能改变结果：快照逐字节相同。
        (GameState state, Simulation sim, AnimeWork work) = StandardSeason();
        for (int i = 0; i < 6; i++) sim.AdvanceWeek();

        string before = JsonConvert.SerializeObject(state.Capture());
        int previews = 0;
        for (int round = 0; round < 100; round++)
        {
            foreach (Episode ep in work.Episodes)
            {
                foreach (ProcessState p in ep.Processes)
                {
                    previews += QualitySystem.PreviewProcessQuality(state, work, p) is null ? 0 : 1;
                }
            }
        }

        Assert.True(previews > 0);
        Assert.Equal(before, JsonConvert.SerializeObject(state.Capture()));
    }

    [Fact]
    public void PreviewQuality_StaysInRange_AndReturnsSettledValueWhenDone()
    {
        (GameState state, Simulation sim, AnimeWork work) = StandardSeason();
        for (int i = 0; i < 10; i++) sim.AdvanceWeek();

        foreach (ProcessState p in work.Episodes.SelectMany(e => e.Processes))
        {
            int? q = QualitySystem.PreviewProcessQuality(state, work, p);
            if (p.IsCompleted) Assert.Equal(p.Quality, q);
            if (q is not null) Assert.InRange(q.Value, 0, 100);
        }
    }

    [Fact]
    public void RenameTeam_RejectsDuplicatesAndBlank_DefaultNamesAreNumbered()
    {
        (GameState state, Simulation sim, _) = StandardSeason();
        Assert.Equal("作画部 1", RenameTeamCommand.NextFreeName(state, "作画部"));
        sim.ApplyCommand(new CreateDepartmentCommand { DepartmentTypeId = state.Data.Departments[0].Id, TeamName = RenameTeamCommand.NextFreeName(state, "作画部"), RoomCapacity = 6 });
        Assert.Equal("作画部 2", RenameTeamCommand.NextFreeName(state, "作画部"));

        Team dept = state.Teams.Last();
        Assert.Contains("已经有", sim.TryApplyCommand(new RenameTeamCommand { TeamId = dept.Id, TeamName = Team.StartingTeamName }));
        Assert.Equal("名字不能为空。", sim.TryApplyCommand(new RenameTeamCommand { TeamId = dept.Id, TeamName = "  " }));
        Assert.Null(sim.TryApplyCommand(new RenameTeamCommand { TeamId = dept.Id, TeamName = " 王牌作画部 " }));
        Assert.Equal("王牌作画部", dept.Name);
    }

    [Fact]
    public void CreateWork_LimitsSubElements_AndKeepsPosition()
    {
        var state = new GameState(2003, 7UL, TestEnv.LoadRealData());
        ScenarioSetup.AddStandardTeam(state);
        var sim = new Simulation(state);
        CastSpec[] cast = ScenarioSetup.DefaultCast
            .Select(c => new CastSpec { Name = c.Name, ArchetypeId = c.ArchetypeId, Role = c.Role, Position = CharacterPosition.FemaleLead })
            .ToArray();
        var command = new CreateWorkCommand
        {
            Title = "测试",
            ElementIds = state.Data.Elements.Take(4).Select(e => e.Id).ToArray(),
            Cast = cast,
            EpisodeTypeIds = ScenarioSetup.DefaultSeason,
            AirStartWeekIndex = 11,
        };
        Assert.Contains("题材最多 3 个", sim.TryApplyCommand(command));

        command.ElementIds = command.ElementIds.Take(3).ToArray();
        Assert.Null(sim.TryApplyCommand(command));
        Assert.Equal(command.ElementIds[0], state.Works[0].ElementIds[0]);
        Assert.All(state.Works[0].Cast, m => Assert.Equal(CharacterPosition.FemaleLead, state.GetCharacter(m.CharacterId)!.Position));
        Assert.Equal(CastRole.Main, CastSpec.DefaultRole(CharacterPosition.MaleLead));
        Assert.Equal(CastRole.Support, CastSpec.DefaultRole(CharacterPosition.Mascot));
    }

    [Fact]
    public void OutsourcingQuotes_ArePositive_AndScaleWithShare()
    {
        (GameState state, _, AnimeWork work) = StandardSeason();
        OutsourcerDef outsourcer = state.Data.Outsourcers.First(o => o.Processes.Contains("animation"));
        long half = EconomySystem.QuoteProcessOutsourcing(state, work, "animation", outsourcer, 500);
        long full = EconomySystem.QuoteProcessOutsourcing(state, work, "animation", outsourcer, 1000);
        Assert.True(half > 0);
        Assert.InRange(full, half * 2 - 12, half * 2 + 12);
        Assert.True(EconomySystem.QuoteGrossOutsourcing(work.Episodes.First(e => e.EpisodeNo == 1), outsourcer) > 0);
    }

    [Fact]
    public void VoiceChance_HigherOfferRaisesChance()
    {
        // 反馈第 7 条：加钱要明显提高意愿。用真实整数万出价比较（不经过百分比取整）。
        (GameState state, _, AnimeWork work) = StandardSeason();
        CastMember lead = work.Cast.First(m => m.Role == CastRole.Lead);
        VoiceActorDef def = state.Data.VoiceActors.Where(v => VoiceSystem.Validate(state, work.Id, lead.CharacterId, v.Id, VoiceSystem.Ask(state, v)) is null)
            .OrderBy(v => v.Fame).First();
        int ask = VoiceSystem.Ask(state, def);
        int atAsk = VoiceSystem.Chance(state, work.Id, lead.CharacterId, def.Id, ask).Chance;
        int doubled = VoiceSystem.Chance(state, work.Id, lead.CharacterId, def.Id, ask * 2).Chance;
        Assert.True(doubled > atAsk || doubled == 1000, $"要价 {ask}：100% → {atAsk}‰，200% → {doubled}‰");
    }
}
