using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 观众印象与期待清单（v0.8，设计 §13.4）。作品评价之后按 audience_notes.json 顺序逐条判定，全程整数、不抽随机数。
/// 每条结果只存事实（规则、角色、话、数值），满足「每条都能追溯到模拟事实」；文本由 Render 套模板。
/// 期待清单是续作的输入（W10 续作链读取）；播出中的粉丝呼声见 IncidentSystem 的 fanDemand 事件。
/// </summary>
public static class AudienceSystem
{
    public static void Generate(GameState state, AnimeWork work)
    {
        work.Impressions.Clear();
        work.Expectations.Clear();
        List<Episode> scored = ScoredEpisodes(work);

        foreach (AudienceNoteDef def in state.Data.AudienceNotes)
        {
            List<AudienceNote> target = def.Kind == AudienceNoteKinds.Expectation ? work.Expectations : work.Impressions;
            foreach (AudienceNote note in Evaluate(state, work, scored, def))
            {
                // v0.11 规则引擎：附加条件，上下文为作品 + 这条印象找到的话 / 角色。
                if (def.Conditions.Count > 0)
                {
                    CardSystem.TryFind(state, note.EpisodeId, out _, out Episode noteEpisode);
                    var rule = new Rules.RuleContext(state)
                    {
                        Work = work,
                        Episode = note.EpisodeId > 0 ? noteEpisode : null,
                        Character = state.GetCharacter(note.CharacterId),
                    };
                    if (!Rules.RuleEngine.Evaluate(rule, def.Conditions))
                    {
                        continue;
                    }
                }

                note.NoteId = def.Id;
                target.Add(note);
            }
        }

        state.PendingEvents.Add(new AudienceReactionEvent(
            state.WeekIndex, work.Id, work.Title,
            new List<AudienceNote>(work.Impressions), new List<AudienceNote>(work.Expectations)));
    }

    /// <summary>套模板：{character} {other} {episode} {value}。规则已从数据中删除时返回规则 ID。</summary>
    public static string Render(GameState state, AudienceNote note)
    {
        AudienceNoteDef? def = state.Data.AudienceNotes.Find(d => d.Id == note.NoteId);
        if (def is null)
        {
            return note.NoteId;
        }

        return def.Text
            .Replace("{character}", state.GetCharacter(note.CharacterId)?.Name ?? string.Empty)
            .Replace("{other}", state.GetCharacter(note.OtherCharacterId)?.Name ?? string.Empty)
            .Replace("{episode}", EpisodeLabel(state, note.EpisodeId))
            .Replace("{value}", note.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static List<AudienceNote> Evaluate(GameState state, AnimeWork work, List<Episode> scored, AudienceNoteDef def)
    {
        AudienceConditionDef c = def.Condition;
        var result = new List<AudienceNote>();
        switch (c.Type)
        {
            case AudienceConditions.EpisodeTypeQuality:
            {
                List<Episode> matching = scored.FindAll(e => e.EpisodeTypeId == c.EpisodeTypeId);
                if (matching.Count == 0)
                {
                    break;
                }

                int average = Average(matching);
                if (Passes(c, average))
                {
                    Episode pick = c.Below ? Lowest(matching) : Highest(matching);
                    result.Add(new AudienceNote { EpisodeId = pick.EpisodeId, Value = average, CharacterId = FirstCharacter(pick) });
                }

                break;
            }

            case AudienceConditions.FinaleGap:
            {
                if (scored.Count < 2)
                {
                    break;
                }

                Episode finale = scored[scored.Count - 1];
                int gap = Average(scored) - finale.OverallQuality;
                if (Passes(c, gap))
                {
                    result.Add(new AudienceNote { EpisodeId = finale.EpisodeId, Value = gap });
                }

                break;
            }

            case AudienceConditions.AnimationStability:
                if (scored.Count > 0 && Passes(c, work.AnimationStability))
                {
                    result.Add(new AudienceNote { Value = work.AnimationStability });
                }

                break;

            case AudienceConditions.GodAnimation:
            {
                List<Episode> gods = scored.FindAll(e => e.GodAnimation);
                if (gods.Count > 0 && Passes(c, gods.Count))
                {
                    Episode best = gods[0];
                    foreach (Episode e in gods)
                    {
                        if (Animation(e) > Animation(best))
                        {
                            best = e;
                        }
                    }

                    result.Add(new AudienceNote { EpisodeId = best.EpisodeId, Value = gods.Count, CharacterId = FirstCharacter(best) });
                }

                break;
            }

            case AudienceConditions.Breakdown:
            {
                List<Episode> broken = scored.FindAll(e => e.Breakdown);
                if (broken.Count > 0 && Passes(c, broken.Count))
                {
                    result.Add(new AudienceNote { EpisodeId = broken[0].EpisodeId, Value = broken.Count });
                }

                break;
            }

            case AudienceConditions.ForcedCount:
            {
                int count = scored.FindAll(e => e.ForcedDelivery || e.Unfinished).Count;
                if (count > 0 && Passes(c, count))
                {
                    result.Add(new AudienceNote { Value = count });
                }

                break;
            }

            case AudienceConditions.Always:
                result.Add(new AudienceNote { Value = work.Evaluation });
                break;

            case AudienceConditions.SoftRule:
                if (work.SoftRuleIds.Contains(c.SoftRuleId))
                {
                    result.Add(new AudienceNote());
                }

                break;

            case AudienceConditions.CoreCharacterWithoutEpisode:
                foreach (int id in WorkEvaluationSystem.UncoveredCoreCharacters(work))
                {
                    result.Add(new AudienceNote { CharacterId = id, Value = state.GetCharacter(id)?.Popularity ?? 0 });
                }

                break;

            case AudienceConditions.TopCharacter:
            {
                List<Character> ranked = PopularitySystem.RankCast(state, work);
                if (ranked.Count > 0 && Passes(c, ranked[0].Popularity))
                {
                    result.Add(new AudienceNote { CharacterId = ranked[0].Id, Value = ranked[0].Popularity });
                }

                break;
            }

            case AudienceConditions.TopRelationship:
            {
                Relationship? top = null;
                foreach (Relationship r in state.Relationships)
                {
                    bool inCast = work.Cast.Exists(m => m.CharacterId == r.CharacterA) && work.Cast.Exists(m => m.CharacterId == r.CharacterB);
                    if (inCast && (top is null || r.Heat > top.Heat))
                    {
                        top = r;
                    }
                }

                if (top is not null && Passes(c, top.Heat))
                {
                    result.Add(new AudienceNote { CharacterId = top.CharacterA, OtherCharacterId = top.CharacterB, Value = top.Heat });
                }

                break;
            }
        }

        return result;
    }

    private static bool Passes(AudienceConditionDef c, int value) => c.Below ? value < c.Threshold : value >= c.Threshold;

    /// <summary>已结算质量的正片，按 EpisodeNo 升序（EpisodeId 兜底）。</summary>
    private static List<Episode> ScoredEpisodes(AnimeWork work)
    {
        var scored = new List<Episode>();
        foreach (Episode episode in work.Episodes)
        {
            if (episode.EpisodeNo > 0 && episode.Quality.Count > 0)
            {
                scored.Add(episode);
            }
        }

        scored.Sort((a, b) => a.EpisodeNo != b.EpisodeNo ? a.EpisodeNo.CompareTo(b.EpisodeNo) : a.EpisodeId.CompareTo(b.EpisodeId));
        return scored;
    }

    private static int Average(List<Episode> episodes)
    {
        long sum = 0;
        foreach (Episode e in episodes)
        {
            sum += e.OverallQuality;
        }

        return episodes.Count == 0 ? 0 : (int)(sum / episodes.Count);
    }

    /// <summary>质量最高的一话（同分取 EpisodeNo 小的）。</summary>
    private static Episode Highest(List<Episode> episodes)
    {
        Episode best = episodes[0];
        foreach (Episode e in episodes)
        {
            if (e.OverallQuality > best.OverallQuality)
            {
                best = e;
            }
        }

        return best;
    }

    private static Episode Lowest(List<Episode> episodes)
    {
        Episode worst = episodes[0];
        foreach (Episode e in episodes)
        {
            if (e.OverallQuality < worst.OverallQuality)
            {
                worst = e;
            }
        }

        return worst;
    }

    private static int Animation(Episode episode)
    {
        int index = -1;
        for (int i = 0; i < Dimensions.All.Count; i++)
        {
            if (Dimensions.All[i] == Dimensions.Animation)
            {
                index = i;
            }
        }

        return index >= 0 && episode.Quality.Count > index ? episode.Quality[index] : 0;
    }

    private static int FirstCharacter(Episode episode) => episode.CharacterIds.Count > 0 ? episode.CharacterIds[0] : 0;

    private static string EpisodeLabel(GameState state, int episodeId)
    {
        if (episodeId == 0 || !CardSystem.TryFind(state, episodeId, out _, out Episode episode))
        {
            return string.Empty;
        }

        return $"第 {episode.EpisodeNo} 话";
    }
}
