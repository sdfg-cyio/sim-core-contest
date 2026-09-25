using System;
using System.Collections.Generic;
using AnimeStudio.Core.Data;

namespace AnimeStudio.Tools;

/// <summary>
/// 开发工具集，零依赖手写解析，子命令形式：
///   simulate  批量模拟器（W8）：跑大量随机番看数值分布、找万能解
///   preview   评论区预览器（W7）：随机组合一键生成评论区
///   validate  数据校验器（W1～W2）：结构校验走 Core/Data 加载器，这里附加开发专用检查
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            PrintHelp();
            return 1;
        }

        switch (args[0].ToLowerInvariant())
        {
            case "simulate":
                Console.WriteLine("批量模拟器：W8 实现。预期用法 simulate --n 1000 --seed 42");
                return 0;

            case "preview":
                Console.WriteLine("评论区预览器：W7 实现。预期用法 preview --elements jk,dinosaur");
                return 0;

            case "validate":
                return RunValidate(args);

            default:
                Console.WriteLine($"未知命令：{args[0]}");
                PrintHelp();
                return 1;
        }
    }

    /// <summary>validate [data 路径]（默认 ./data）。结构校验走 Core/Data 加载器。</summary>
    private static int RunValidate(string[] args)
    {
        string dataPath = args.Length > 1 ? args[1] : "data";
        DataLoadResult result = DataLoader.Load(dataPath);

        if (result.Ok)
        {
            Console.WriteLine($"数据校验通过：{result.Data!.EpisodeTypes.Count} 张话型卡，{result.Data.Processes.Count} 道工序。");
            return 0;
        }

        Console.WriteLine($"数据校验失败（{result.Errors.Count} 个错误）：");
        foreach (string error in result.Errors)
        {
            Console.WriteLine($"  - {error}");
        }

        return 1;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("AnimeStudio.Tools 子命令：");
        Console.WriteLine("  simulate  批量模拟器（W8）");
        Console.WriteLine("  preview   评论区预览器（W7）");
        Console.WriteLine("  validate  数据校验器：validate [data 路径]");
    }
}
