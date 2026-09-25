using System;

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
                Console.WriteLine("数据校验器：随 JSON 加载器实现（W1～W2）。预期用法 validate <data 路径>");
                return 0;

            default:
                Console.WriteLine($"未知命令：{args[0]}");
                PrintHelp();
                return 1;
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine("AnimeStudio.Tools 子命令：");
        Console.WriteLine("  simulate  批量模拟器（W8）");
        Console.WriteLine("  preview   评论区预览器（W7）");
        Console.WriteLine("  validate  数据校验器（W1～W2）");
    }
}
