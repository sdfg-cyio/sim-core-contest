# Studio Sim：会「看番」的动画工作室经营模拟

一款经营动画工作室的模拟游戏。玩家立项、排期、雇人、选声优、做宣传，作品逐话播出，观众、口碑、收入由规则引擎逐周结算。

在此之上加了两个 AI 能力：

- **AI 观众**：每话播出后，把这一话的模拟事实（质量涨跌、作画崩坏、名场面、角色人气、声优……）整理成事实单交给大模型，由它扮演不同立场的观众写弹幕、长评和热搜，流式逐条刷出。**每一条都必须标注依据的事实**，标不出就丢弃。
- **AI 制片顾问**：一个「思考 → 调工具 → 看结果 → 回答」的智能体。它自己查本社资金、题材风向、对手档期、过往作品，再给出下一部做什么的建议。**推荐的题材必须出现在它查到的数据里**，否则回答作废、重答。

两者都只「读懂并说出来」，不改任何数值：评分、观众、收入仍由确定性的规则引擎决定，同一个种子永远得到同一局。

## 10 分钟复现

### A. 只装 .NET（约 5 分钟，推荐评委先跑这个）

需要 [.NET SDK 8](https://dotnet.microsoft.com/download/dotnet/8.0)（开发时用 8.0.412），Windows / macOS / Linux 都可以。

```bash
git clone <本仓库地址> && cd sim-core-contest
dotnet build                                    # 编译全部项目
dotnet test --filter "Data!=Full"              # 651 项测试（含 AI 层 17 项）
```

不需要网络和密钥，直接回放录好的 AI 输出：

```bash
cp .env.example .env                            # 默认 STUDIO_AI_MODE=replay
dotnet run --project src/AnimeStudio.Tools -- ai-audience --episodes 1,2,6,12 --show-brief
dotnet run --project src/AnimeStudio.Tools -- ai-advisor
```

第一条会跑完一整季，然后对第 1、2、6、12 话打印事实单和 AI 观众的输出，每行后面是它引用的事实。第二条打印制片顾问每一步的思考、调用的工具和最终建议。回放结果与录制时逐字一致。

想看实时调用：在 `.env` 里把 `STUDIO_AI_MODE` 改成 `live`，填任意 OpenAI 兼容接口的 `STUDIO_AI_BASE_URL` / `STUDIO_AI_KEY` / `STUDIO_AI_MODEL`。

### B. 直接玩（Windows）

从本仓库 Releases 下载 `StudioSim-win64.zip`，解压后双击 `StudioSim.exe`。

- 播出几话后进 **cilicili** 页，点「让 AI 观众看这一话」。
- 进 **业界** 页，在顶部「AI 制片顾问」里提问。

没有 `.env` 时游戏默认读回放缓存；缓存里没有的话会明确提示，并换成模板评论，游戏照常进行。

### C. 从 Unity 工程构建（可选）

Unity 6（6000.6.3f1）。先运行 `bash unity/sync-core.sh` 把 Core 与数据同步进工程，再用 Unity 打开 `unity/`。

## 架构

```
src/AnimeStudio.Core        纯 C# 模拟内核（net8.0 + netstandard2.1），不引用 Unity
  Sim/                      周循环：工序、质量、观众、口碑、市场、对手……（确定性，禁用浮点）
  Rules/                    条件规则引擎：评论模板、委托、事件都用同一套条件原子
  Content/                  模板评论生成器（AI 失败时的兜底）
  Ai/                       AI 层（本次新增）
    EpisodeBrief            模拟状态 → 带引用的事实单
    AiAudience              JSON Lines 流式解析、逐行校验、模板补齐
    AdvisorTools / AiAdvisor  只读工具快照 + 多轮智能体
    ChatClient              OpenAI 兼容流式客户端、录制 / 回放缓存
    AiConfig                环境变量 / .env 配置
src/AnimeStudio.Tools       命令行工具：ai-audience、ai-advisor、batch、validate……
src/AnimeStudio.Console     控制台驱动（黄金指纹）
tests/AnimeStudio.Core.Tests  xUnit
unity/                      Unity 前端（UI Toolkit）
data/                       演示数据集；data/ai/ 下是提示词和回放缓存
```

AI 层的几个约束，都有测试守着：

| 约束 | 怎么保证 | 测试 |
|---|---|---|
| 不编造 | 每行输出必须引用事实单 / 工具结果里的 ref，否则丢弃或作废 | `InventedFacts_…_AreDropped`、`PicksNotSeenInToolResults_AreRejected…` |
| 不影响模拟 | AI 只读状态；生成前后对整个状态做快照比对 | `Generating_DoesNotTouchSimulationState`、`Snapshot_…_DoesNotTouchState` |
| 永远可用 | 断网、无密钥、乱格式都退回模板评论，并写明原因 | `Failures_FallBackToTemplates_WithAReason` |
| 可复现 | 回放缓存按「提示词 + 事实单」哈希命中，逐字复现 | `RecordThenReplay_GivesTheSameFeed…` |
| 线程安全 | Unity 里主线程读状态生成任务，后台只跑网络，结果经队列回主线程 | `AiAudience.Prepare` / `RunAsync` 拆分 |

## 关于数据和测试

完整的游戏数据（题材、平衡数值、事件）不在本仓库公开。这里的 `data/` 是从完整数据裁出的演示集：21 个题材、4 家对手、10 名声优、不含事件。

有 64 项测试写死了演示集里没有的内容，或对照完整数据的平衡区间，标记为 `Data=Full`，默认跳过。其余测试全部通过。

## 关于美术

本次提交的界面是功能性 UI 加一套临时演示美术：标题和主界面的侧视楼背景、播出主视觉、4 个员工坐姿立绘（`unity/Assets/Resources/Art/`）。这些图来自项目早期的画风样张，由 AI 生成或辅助绘制，正式美术还在制作中。去掉这个目录后游戏照常运行，人物会退回色块。

## 开发方式

本项目从 2026-09-25 第一个提交起，就用 Claude Code 以意图驱动的方式开发：开发者负责定方向、做设计取舍、验收，代码由 AI 生成，每个功能模块一次提交。提交历史保留了完整的演进过程。

AI 协同过程的 Prompt 链见 `docs/prompt-chains/`，技术文档见 `docs/技术文档.pdf`。
