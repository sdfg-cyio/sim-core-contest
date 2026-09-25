using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;
using AnimeStudio.Core.Model;

namespace AnimeStudio.Core.Sim;

/// <summary>
/// 生产设置：从话型卡生成一话的工序状态，并做 W2 简化排班（按职种把员工固定分配到对应工序）。
/// 每个员工每周只做一项任务；多话争抢人手与优先级留给 W3。
/// </summary>
public static class ProductionSetup
{
    /// <summary>
    /// 创建作品并为每话初始化工序状态。工作量 = workloadPerEpisode × 话型负担倍率（取整）。
    /// </summary>
    public static AnimeWork CreateWork(GameState state, string title, params string[] episodeTypeIds)
    {
        var work = new AnimeWork { Id = NextWorkId(state), Title = title };
        for (int i = 0; i < episodeTypeIds.Length; i++)
        {
            EpisodeTypeDef? type = state.Data.GetEpisodeType(episodeTypeIds[i]);
            if (type is null)
            {
                throw new ArgumentException($"话型卡不存在：{episodeTypeIds[i]}", nameof(episodeTypeIds));
            }

            var episode = new Episode { Index = i + 1, EpisodeTypeId = type.Id };
            foreach (ProcessDef process in state.Data.Processes)
            {
                double multiplier = state.Data.Balance.LoadMultipliers[type.Load];
                int workload = (int)Math.Floor(process.WorkloadPerEpisode * multiplier);
                episode.Processes.Add(new ProcessState
                {
                    ProcessId = process.Id,
                    WorkloadTotal = workload,
                });
            }

            work.Episodes.Add(episode);
        }

        state.Works.Add(work);
        return work;
    }

    /// <summary>
    /// W2 简化排班：对每道工序，把职种允许参与的员工 ID 填进每话该工序的 AssignedEmployeeIds。
    /// 单话场景下每人天然只有一个任务；12 话争抢与优先级 W3 处理。
    /// </summary>
    public static void AutoAssignStaff(GameState state, AnimeWork work)
    {
        var byProcess = new Dictionary<string, List<int>>();
        foreach (Employee employee in state.Employees)
        {
            JobDef? job = state.Data.GetJob(employee.JobId);
            if (job is null)
            {
                continue;
            }

            foreach (string processId in job.Processes)
            {
                if (!byProcess.TryGetValue(processId, out List<int>? list))
                {
                    list = new List<int>();
                    byProcess[processId] = list;
                }

                list.Add(employee.Id);
            }
        }

        foreach (Episode episode in work.Episodes)
        {
            foreach (ProcessState process in episode.Processes)
            {
                if (byProcess.TryGetValue(process.ProcessId, out List<int>? employeeIds))
                {
                    process.AssignedEmployeeIds.AddRange(employeeIds);
                }
            }
        }
    }

    private static int NextWorkId(GameState state)
    {
        int max = 0;
        foreach (AnimeWork work in state.Works)
        {
            if (work.Id > max)
            {
                max = work.Id;
            }
        }

        return max + 1;
    }
}
