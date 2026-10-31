using System.Linq;
using AnimeStudio.Core.Model;
using AnimeStudio.Core.Sim;
using Xunit;

namespace AnimeStudio.Core.Tests;

/// <summary>v0.21 IP：作品归属、版权池确定性、改编锁定、续作粉丝回流、粉丝衰减、评级。</summary>
public class IpTests
{
    private const ulong Seed = 20261004UL;

    [Fact]
    public void EveryWork_BelongsToAnIp_AndSequelSharesIt()
    {
        (GameState state, Simulation sim, AnimeWork first) = RunFirstSeason();
        IpRecord ip = state.GetIp(first.IpId)!;
        Assert.Equal(IpSource.Original, ip.Source);
        Assert.Equal(first.Title, ip.Name);
        Assert.Equal(1, first.SeasonNo);
        Assert.All(first.Cast, m => Assert.Equal(ip.Id, state.GetCharacter(m.CharacterId)!.IpId));
        Assert.True(ip.Fans > 0, "完结后核心粉丝并入 IP");

        sim.ApplyCommand(new CreateWorkCommand
        {
            Title = "第二季",
            SourceIpId = ip.Id,
            Cast = first.Cast.Select(m => new CastSpec { CharacterId = m.CharacterId, Role = m.Role }).ToArray(),
            EpisodeTypeIds = ScenarioSetup.DefaultSeason,
            AirStartWeekIndex = state.WeekIndex + 11,
        });
        AnimeWork second = state.Works.Last();
        Assert.Equal(ip.Id, second.IpId);
        Assert.Equal(2, second.SeasonNo);
        Assert.Equal(first.ElementIds, second.ElementIds);
        Assert.Equal(first.Cast.Select(m => m.CharacterId), second.Cast.Select(m => m.CharacterId));
        Assert.Contains(HeatSystem.HypeFactors(state, second), f => f.Id == ScoreFactorIds.IpFans && f.Value > 0);
        Assert.Equal(0, second.RightsFee); // 自家 IP 不用版权费

        // v0.22.2 作品库角色表：按人气排序；出场履历按作品顺序列出两部。
        var ranked = IpSystem.CharactersByPopularity(state, ip.Id);
        Assert.Equal(first.Cast.Count, ranked.Count);
        Assert.True(ranked.Zip(ranked.Skip(1), (a, b) => a.Popularity >= b.Popularity).All(x => x));
        Assert.True(ranked[0].Popularity > 0, "播完一季的角色有人气");
        var history = IpSystem.AppearancesOf(state, ranked[0]);
        Assert.Equal(new[] { 1, 2 }, history.Select(h => h.Work.SeasonNo));
    }

    [Fact]
    public void RightsMarket_IsDeterministic_AndDoesNotTouchRngStreams()
    {
        GameState a = NewState();
        GameState b = NewState();
        ulong pipeline = a.PipelineRng.Capture().State;
        IpSystem.RunWeek(a);
        IpSystem.RunWeek(b);
        Assert.Equal(pipeline, a.PipelineRng.Capture().State);
        Assert.Equal(a.Data.Balance.Ip.RightsPerSeason, a.RightsOffers.Count);
        Assert.Equal(a.RightsOffers.Select(o => o.Name), b.RightsOffers.Select(o => o.Name));
        Assert.All(a.RightsOffers, o =>
        {
            Assert.True(o.Price > 0 && o.Readers > 0 && o.ExpiresWeek > a.WeekIndex);
            Assert.InRange(o.Characters.Count, 3, 4);
            Assert.Equal(CastRole.Lead, o.Characters[0].Role);
        });
        Assert.Equal(a.RightsOffers.Count, a.RightsOffers.Select(o => o.Name).Distinct().Count());
    }

    [Fact]
    public void Adaptation_LocksSourceElementsAndCharacters_ChargesRights()
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        IpSystem.RunWeek(state);
        RightsOffer offer = state.RightsOffers.OrderBy(o => o.Price).First();
        long funds = state.Funds;
        var sim = new Simulation(state);

        // 原作已经有主角，再加一名主角不行（v0.38：主角正好 1 名）。
        var bad = new CreateWorkCommand
        {
            Title = "改编",
            RightsOfferId = offer.Id,
            Cast = new[] { new CastSpec { Name = "新主角", Design = ScenarioSetup.Design("core:genki", Gender.Male), Role = CastRole.Lead } },
            EpisodeTypeIds = ScenarioSetup.DefaultSeason,
            AirStartWeekIndex = 12,
        };
        Assert.NotNull(CreateWorkCommand.Validate(state, bad));

        sim.ApplyCommand(new CreateWorkCommand
        {
            Title = "改编",
            RightsOfferId = offer.Id,
            ElementIds = new[] { "core:mecha" }, // 被忽略：用原作题材
            Cast = new[] { new CastSpec { Name = "原创配角", Design = ScenarioSetup.Design("core:genki", Gender.Female), Role = CastRole.Support } },
            EpisodeTypeIds = ScenarioSetup.DefaultSeason,
            AirStartWeekIndex = 12,
        });
        AnimeWork work = state.Works.Last();
        IpRecord ip = state.GetIp(work.IpId)!;
        Assert.True(ip.IsExternal);
        Assert.Equal(offer.Readers, ip.Readers);
        Assert.Equal(offer.ElementIds, work.ElementIds);
        Assert.Equal(offer.Characters.Count + 1, work.Cast.Count);
        Assert.Equal(offer.Price, work.RightsFee);
        Assert.Equal(funds - offer.Price, state.Funds);
        Assert.False(ip.RightsHeld, "一部作品用掉一次改编权");
        Assert.DoesNotContain(state.RightsOffers, o => o.Id == offer.Id);
        Assert.All(work.Cast, m => Assert.Equal(ip.Id, state.GetCharacter(m.CharacterId)!.IpId));

        // 外部 IP 做续作要按当前价重新买版权。
        int price = IpSystem.RightsPrice(state.Data.Balance, ip.Source, ip.TotalFans);
        Assert.True(price > 0);
        sim.ApplyCommand(new CreateWorkCommand { Title = "改编 2", SourceIpId = ip.Id, EpisodeTypeIds = ScenarioSetup.DefaultSeason, AirStartWeekIndex = 40 });
        Assert.Equal(price, state.Works.Last().RightsFee);
        Assert.Equal(offer.Characters.Count, state.Works.Last().Cast.Count); // 原作角色自动出场
    }

    [Fact]
    public void IpFans_DecayWhenIdle_AndRatingFollowsThresholds()
    {
        GameState state = NewState();
        IpRecord ip = IpSystem.CreateIp(state, "老番", IpSource.Original, new[] { "core:jk" });
        ip.Fans = 100_000;
        IpSystem.RunWeek(state);
        Assert.True(ip.Fans < 100_000, "没作品时粉丝流失");
        Assert.Equal("E", IpSystem.RatingName(state.Data.Balance, 5_000));
        Assert.Equal("B", IpSystem.RatingName(state.Data.Balance, 200_000));
        Assert.Equal("S", IpSystem.RatingName(state.Data.Balance, 2_000_000));
        Assert.True(IpSystem.RightsPrice(state.Data.Balance, IpSource.Manga, 1_000_000) > IpSystem.RightsPrice(state.Data.Balance, IpSource.Manga, 50_000));
    }

    private static (GameState, Simulation, AnimeWork) RunFirstSeason()
    {
        GameState state = NewState();
        ScenarioSetup.AddStandardTeam(state);
        AnimeWork work = ScenarioSetup.CreateSeason(state, "第一季", ScenarioSetup.StandardPreweeks);
        var sim = new Simulation(state);
        while (!work.Evaluated && state.WeekIndex < 80)
        {
            sim.AdvanceWeek();
            while (state.PendingDecisions.Count > 0)
            {
                sim.ApplyCommand(new ResolveDeadlineCommand { DecisionId = state.PendingDecisions[0].Id, Option = DropOption.Delay });
            }
        }

        return (state, sim, work);
    }

    private static GameState NewState() => new(2003, Seed, TestEnv.LoadRealData());
}
