# Prompt 链 1：季度榜 Bug 定位（纠正测试方向）

导出自 Claude Code 会话记录（47a4c345-9b16-4bcc-a380-757e12c374d1.jsonl）。开发者原话与 AI 回复为原文；工具调用只保留一行摘要，工具输出、思考过程、密钥与本机路径已省略或打码。

> 看点：开发者纠正 AI 测错了对象（去核对清单而不是自己跑测试）；AI 中途停下时被催回；最后开发者追问「到底花了多少游戏内时间」，逼 AI 承认结论口径错误并重跑。

## 开发者（2026-10-18 13:22）

我让你干测试不是让你测试测试清单

<details><summary>AI 执行了 7 个操作</summary>

- `Bash` List tool commands and test projects
- `Bash` Show tools usage text
- `Bash` Show tool help output
- `Bash` Run unit tests and data validation
- `Bash` Show batch and score command options
- `Bash` Inspect batch and score commands
- `Read` src\AnimeStudio.Tools\Program.cs

</details>

### AI

Three automated paths: career batch, market simulation, and the Unity check. Running them in parallel.

<details><summary>AI 执行了 12 个操作</summary>

- `Bash` Run career batch simulation over 20 seeds
- `Bash` Run 30-year market sim and 20-seed market summary
- `Read` ~\AppData\Local\Temp\market1.txt
- `Bash` Locate check script and Unity editor processes
- `Bash` Run Unity batch check (tests, screenshots, layout)
- `Bash` List screenshots and new build stamp
- `Bash` Find smoke output and current build
- `Bash` List smoke artifacts and check build output path
- `Bash` List screenshots and read build stamp
- `Read` unity\smoke\shots\08-industry.png
- `Read` unity\smoke\shots\12-evaluation.png
- `Read` unity\smoke\layout.txt

</details>

### AI

Screenshots still come back empty when I read them, so I'll skip visual checks. While the career batch runs, I'm digging into three anomalies.

<details><summary>AI 执行了 4 个操作</summary>

- `Agent`
- `Bash` Simulate 2015 start and small-studio start careers
- `BashOutput`
- `Read` ~\AppData\Local\Temp\claude\D--worker\47a4c345-9b16-4bcc-a380-757e12c374d1\tasks\b6las3jp3.output

</details>

### AI

Key signal: except for new-mid-manager, every strategy has 0.0 player hegemonies. Pulling the top half of the profit table.

<details><summary>AI 执行了 5 个操作</summary>

- `Bash` Show career batch profit table
- `Bash` Inspect manager strategy, care flag, and rank metric
- `Bash` Find how SeasonRank is computed
- `Read` src\AnimeStudio.Core\Sim\CareerSimulation.cs
- `Bash` Detail run for 2020 cheap strategy

</details>

### AI

Main findings are in. Writing the report while the code investigation finishes.

<details><summary>AI 执行了 2 个操作</summary>

- `Read` <设计文档>
- `Write` <设计文档>

</details>

### AI

The report is drafted. Two of the issues (forced-episode sound 0, genre-boom/mecha) are waiting on the code investigation to come back before I fill them in.

## 开发者（2026-10-18 13:36）

continue

<details><summary>AI 执行了 3 个操作</summary>

- `Grep` Viewers\s*=|EraSystem|Overseas|overseas
- `Read` src\AnimeStudio.Core\Sim\RivalSystem.cs
- `Edit` <设计文档>

</details>

### AI

T2 has a lead now. Opponent viewer counts scale with the era audience pool much more gently than the player's, and they're also capped (exact formula omitted), which is probably why players get further ahead the later the start year. I haven't checked the player-side formula yet, so the report marks this as a guess.

The code investigation into the other two (sound dropping to 0 on the crunched episode, and genre booms/mecha) is still running. Once it's back I'll fill in the "代码调查" section of `<设计文档>` and commit it.

*（此段删减了设计稿细节）*

## 开发者（2026-10-18 13:39）

还有吗，为什么一直停下

<details><summary>AI 执行了 4 个操作</summary>

- `Grep` EstimatePool\(|Overseas|overseas
- `Grep` static .*(Premiere|InitialViewers|PremiereViewers|Pool)\w*\(
- `Read` src\AnimeStudio.Core\Sim\DemographicSystem.cs
- `Edit` <设计文档>

</details>

### AI

Next I'm checking the two things in the checklist that are easy to break: star-rating gaps and the threshold for unlocking talent.

<details><summary>AI 执行了 4 个操作</summary>

- `Bash` Check star-rating and talent-gate balance values
- `Grep` 本作底色|会打码|ClaimMood
- `Edit` <设计文档>
- `Bash` Commit and push test report

</details>

### AI

之前停下来，是我在等后台的代码调查，其实可以先测别的。这次把能自己查的都查完了，报告写在 `<设计文档>`，已推送（f945a48）。没有改任何游戏代码。

跑的东西：单元测试 455 个全部通过，数据校验通过，Unity 的 check.sh 61 项全部通过。我还跑了生涯模拟（38 种玩法 × 20 个种子）和业界模拟（20 个种子 × 30 年）。截图读出来还是空的，所以界面没能目测，只能以 check.sh 的自动检查为准。

主要问题：

- **T2 2020 年开局的季度榜像 bug，最严重。** 本社作品评价都很低，但每一季都是第一。
  - 原因是季度榜按观众数排名，而两边的观众算法不一致：玩家的观众随年代人口同比放大，对手放大得慢得多，还有封顶。
  - 2020 年开局时，本社首话观众是对手作品平均的好几倍。
  - 结果是 2015 年以后开局，排行榜基本被本社包场。2015 年本身差多少我没测，模拟里只有 2020 年开局的玩法。
- **T1 普通玩法拿不到霸权。** 普通玩法的评价离霸权门槛差得远。38 种玩法里只有"会经营、连做 20 部"那一种拿到过，而且要好几年。清单写的霸权节奏太乐观了。
- **T9 星级停在 3★。** 普通玩法 3～4 年里一局都没到 4★，所以清单里 4★、5★ 的解锁项在主线局里基本测不到。
- **T3 季度榜标题大多是"互啄"。** 十季里大约八季写"第一没到门槛，无霸权"。
- **T4 部门已经能回本（F4 已修）。** 但多建录音棚多赚得很少，最低资金反而更低。
- **T5 后期还是没难度。** 会经营的玩法 10 年就赚得盆满钵满，20 局全部 5★。
- **T8 打包时版本号带 -dirty。** 原因是工作区里有其他会话没提交的文件。

上次反馈里的 F8、F9（含换卡被拒）、F7 修复，在代码里都确认了。

还剩两项在后台查，结果出来后我补进报告的"代码调查"一节：
- 冒烟局里赶工的那一话声音分是 0，其他话都正常。
- 业界里"题材爆火"30 年一次都没触发；机甲热度最低，作品数却最多。

*（此段删减了设计稿细节）*

## 开发者（2026-10-18 13:48）

完成了吗

### AI

The background investigation hasn't come back yet, so I'm finishing those two items myself.

<details><summary>AI 执行了 13 个操作</summary>

- `Grep` Forced|forced
- `Grep` 爆火|Boom|boom|Viral
- `Read` src\AnimeStudio.Core\Sim\QualitySystem.cs
- `Grep` static int DimensionScore\(
- `Grep` Trends\[|PickElement|ChooseElement|Specialty|FavoriteElement
- `Grep` ElementIds\s*=|Elements\[|ElementIds\.Add
- `Read` src\AnimeStudio.Core\Sim\RivalSystem.cs
- `Bash` Count mecha genre preferences in rival presets
- `Bash` Compare preset weights for mecha vs newer genres
- `Edit` <设计文档>
- `Edit` <设计文档>
- `Bash` Commit and push completed report
- `TaskStop`

</details>

### AI

完成了。报告是 `<设计文档>`，已推送（c99f53a），游戏代码一行没改。后台那个调查一直没返回，最后两项是我自己查完补上的。

两项补查的结论：

- **业界里"题材爆火"30 年 0 次：** 不是 bug。现在用年度潮流代替了随机爆火，潮流系统开着时爆火就关掉了（`RivalSystem.cs:841`）。之所以显示 0 次，是因为业界模拟的统计报表还在统计旧的爆火，这一行已经过期。
- **对手作品满屏机甲：** 对手选题材主要看预设偏好。预设对手的偏好集中在几个老题材上，新加的题材几乎没有对手偏好。热度低只会让权重小幅打折，扭转不了偏好，所以玩家在业界页基本看不到新题材。

  这一项还有一处没查清：异世界的偏好比机甲还高，实际作品份额却明显更少，原因还没找到。
- **赶工那一话声音 0 分：** 强行交片时，配音工序一点都没做。代码规定没开工的工序记 0 分（`QualitySystem.cs:589-592`），所以这是成立的，不算 bug。问题在界面：玩家只看到声音 0 分，没有任何提示说明是配音没做就交了片。

整份报告里，最该先给主会话修的是这两条：

- **T2 季度榜：** 季度榜按观众数排名，但玩家和对手的观众随年代放大的算法不一致，对手放大得慢还封顶。结果是 2020 年开局时，本社的 D 档作品每一季都排第一。
- **T1 / T9 门槛：** 普通玩法的评价离霸权门槛差得远，所以 3～4 年里既拿不到霸权，星级也停在 3★。测试清单里霸权、4★、5★ 相关的项，主线局基本测不到。

*（此段删减了设计稿细节）*

### AI

完成了。报告是 `<设计文档>`，已推送（c99f53a）。

有三处没覆盖到，报告里都写明了：

- 界面没能目测，因为截图读出来是空的。排版只能以 check.sh 的自动检查为准，结果是 0 处问题。
- 季度榜被本社包场的问题只在 2020 年开局测过。开局滑条最多到 2015，模拟里没有 2015 年开局的玩法，要测得改模拟代码。这一条留给试玩的人看，或者交给主会话。
- 业界页里异世界偏好比机甲高，作品数却明显比机甲少，原因没查。

剩下要做的是修复，按我们的分工交给主会话 c4df6000。让它读这份报告，优先修 T2（季度榜观众口径）和 T1/T9（霸权和星级门槛）。

*（此段删减了设计稿细节）*

<details><summary>AI 执行了 3 个操作</summary>

- `Bash` Pull latest main and show status
- `Grep` dirty|build\.txt|describe
- `Bash` Inspect Unity batch script paths

</details>

### AI

Three docs from other sessions are modified in the working tree. I'm not touching their files, so I'll build from a clean worktree instead.

<details><summary>AI 执行了 3 个操作</summary>

- `Bash` Create clean worktree at 6a72ffa and seed Unity Library
- `Bash` Run full Unity check in the clean worktree
- `Read` <设计文档>

</details>

### AI

While Unity builds, I'm running the simulations in the same clean worktree.

<details><summary>AI 执行了 2 个操作</summary>

- `Bash` List strategies with start years in new version
- `Bash` Run full career batch and market sims on v0.27.12

</details>

### AI

While those run, I'm reading the code for the two fix commits.

<details><summary>AI 执行了 4 个操作</summary>

- `Bash` Show files changed in the two fix commits
- `Bash` Show key code diffs for rating, forced, board, rival viewers
- `Grep` ChartPoints|ChartMinEvaluation|本社所得
- `Read` unity\Assets\Scripts\Runtime\GameUI.Industry.cs

</details>

### AI

The chart explanation doesn't mention that D-tier works earn no points. Checking the hegemony thresholds and rival data changes.

<details><summary>AI 执行了 2 个操作</summary>

- `Bash` Show hegemon params and rival diff summary
- `Read` ~\AppData\Local\Temp\claude\D--worker\47a4c345-9b16-4bcc-a380-757e12c374d1\tasks\b1ojq540r.output

</details>

### AI

Clean build passed, and the version stamp is `6a72ffa` with no `-dirty`. Checking the smoke playlog's forced-delivery handling.

<details><summary>AI 执行了 3 个操作</summary>

- `Bash` Look for forced delivery in smoke playlog and logs
- `Bash` Run smoke scenario in console to see forced-delivery message
- `Bash` Check whether any forced delivery lists unstarted processes

</details>

### AI

Of the 11 forced deliveries in the console run, none mentions an unstarted process. Checking whether any of them has a dimension at 0.

<details><summary>AI 执行了 1 个操作</summary>

- `Bash` Find quality settlement lines for forced episodes

</details>

### AI

Confirmed bug: episodes 2–12 all have a dimension at 0, yet the forced-delivery message never says "没开工". Finding out why.

<details><summary>AI 执行了 3 个操作</summary>

- `Bash` Check console event formatter and process workload fields
- `Bash` Show the new W3 test for unstarted processes
- `Bash` Write a small probe for forced-delivery NotStarted coverage

</details>

### AI

The probe confirms Core already produces "没开工". The console tool's own message format just wasn't updated, so this is a tool issue, not a game bug. Checking simulation results.

<details><summary>AI 执行了 1 个操作</summary>

- `Bash` Check simulation progress and test results

</details>

### AI

Market sim: mecha's share among rival works has dropped, and rivals move onto 配信 slots over time (almost none early on, a sizable share by the late 2010s). Pulling the career results.

*（此段删减了设计稿细节）*

<details><summary>AI 执行了 3 个操作</summary>

- `Bash` Extract key career batch rows for retest items
- `Bash` Extract hegemony, rank, star and viewer-ratio rows
- `Grep` static string Grade\(

</details>

### AI

Retest is done. Writing the report.

<details><summary>AI 执行了 1 个操作</summary>

- `Write` <设计文档>

</details>

### AI

Copying the clean build to the main workspace, then removing the temporary worktree.

<details><summary>AI 执行了 4 个操作</summary>

- `Bash` Replace main build with clean build, remove temp worktree
- `Bash` Retry worktree cleanup after release
- `Bash` Commit and push v0.27.12 retest report
- `SendMessage`

</details>

### AI

<observation>
v0.27.12 已复测完。报告是 `<设计文档>`，已推送（d65c651），结果也发给了主会话。游戏代码我没有改。

**打包**：主工作区有其他会话没提交的三个文件，我没有动它们。我在 6a72ffa 上另开了一个干净的工作区打包，版本号是 `6a72ffa`，不带 -dirty。新包已经替换了 `unity/Builds/StudioSim/`，可以直接发给测试的人。临时工作区已经删掉了。

单元测试 459 个通过，check.sh 全部通过，截图仍然读不出来。

**修好的部分**
- 2020 年开局时，便宜作品每季都排第一的问题：季度第一的比例从 100% 降到 55%。
- 机甲在对手作品里的份额下降了，对手也开始做配信档。
- 强行交片的提示在游戏里能看到了。
- 只有"会经营"那一种玩法拿到过霸权，普通玩法停在 3★。这些都和主会话的预期一致。

**新发现的问题**
- **晚开局时，便宜作品的榜单奖励反而更多。** 2015 年和 2020 年开局，便宜作品一半的季度能排第一，评价更高的认真作品几乎拿不到第一，榜单点数也更少。2003 年开局没有这个问题。
- **D 档门槛只挡住了一半。** 便宜作品的平均评价正好卡在门槛上（具体数值略）。
- **季度榜下面的说明没写"评价太低不加点"。** 玩家看到自己排第一，"本社所得"却是空的，会以为出了 bug。
- **对手更难倒闭了。** 30 年里关门的工作室明显变少，开业 10 年内关门的降到 0 家。
- **控制台工具的强行交片文字没有更新。** 不影响游戏本身。
</observation>

*（此段删减了设计稿细节）*

<details><summary>AI 执行了 3 个操作</summary>

- `Bash` Pull and create clean worktree at 78060dd
- `Bash` Run Unity check in clean worktree
- `Bash` Run tests, market and career sims on v0.27.13

</details>

### AI

While those run, I'm reviewing the code changes.

<details><summary>AI 执行了 3 个操作</summary>

- `Bash` Show code diff for v0.27.13
- `Bash` Show forced-delivery shortfall and board diffs
- `Read` ~\AppData\Local\Temp\claude\D--worker\47a4c345-9b16-4bcc-a380-757e12c374d1\tasks\bq19cg8cv.output

</details>

### AI

I've finished reviewing the v0.27.13 code changes. Points are now discounted by evaluation along a curve. When a work scores below the D-tier line but still makes the chart, the table shows "评价太低，不加", and the rules text explains it. The forced-delivery note also flags processes that are only partly done. All three are in the code.

At rank 1, the curve gives low-evaluation works only a fraction of the full points, rising with evaluation (exact values omitted).

The clean worktree build and the simulations are still running in the background. Once they finish I'll write the report.

*（此段删减了设计稿细节）*

<details><summary>AI 执行了 3 个操作</summary>

- `Read` ~\AppData\Local\Temp\claude\D--worker\47a4c345-9b16-4bcc-a380-757e12c374d1\tasks\bq19cg8cv.output
- `Bash` Check smoke playlog for forced-delivery note
- `Read` unity\smoke\shots\08-industry.png

</details>

### AI

The build is clean (version stamp `78060dd`). Screenshots still read as empty. Waiting for the sims to finish.

<details><summary>AI 执行了 5 个操作</summary>

- `Bash` Extract key results for v0.27.13
- `Bash` Check forced-delivery notes in console output
- `Bash` Replace main build with clean build, remove worktree
- `Write` <设计文档>
- `Bash` Verify star log text for chart points

</details>

### AI

Confirmed: the star log just says "X季度榜第 N 名《作品》" with no discount ratio. Fixing the example in the report, then cleaning up the leftover directory.

<details><summary>AI 执行了 3 个操作</summary>

- `Edit` <设计文档>
- `Bash` Remove leftover worktree directory, commit and push report
- `SendMessage`

</details>

### AI

v0.27.13 已经复测完。报告是 `<设计文档>`，已推送（e0ab188），结论也发给了主会话。我没改代码。新包是在干净的工作区打的，版本号 `78060dd`，不带 -dirty，已经放进 `unity/Builds/StudioSim/`，可以直接玩。单元测试 462 个通过，check.sh 全部通过。截图还是读不出来，所以界面部分我只看了代码。

**这次修好了**
- **认真做的作品赢回来了。** 上次我拿不同题材的作品对比，比法不公平，主会话指出得对。这次 2020 年开局，用同题材、同时段比较：认真做的作品在榜单点数、星级、利润上都明显高于省钱做的（具体数值略）。

  烂片人气照样高，但拿不到多少业界认可。
- **对手又会倒闭了。** 30 年里关门的工作室回到修改前的水平，解散、收购、出走的次数也回到了 v0.27.10 的水平。
- **强行交片的提示全部出现了，读得懂。** 比如"配音还没开工，对应的质量按 0 分算；画面只做了一点"。
- **会经营的玩法照样能拿霸权。** 20 局全拿到，平均在第 4.1 年。

**新问题**
- **主线升星变慢了，这条最值得注意。** 中等工作室正常自制，有 30% 的局 4 年都停在 2★。小作坊开局 20 局里只有 1～2 局到 3★，几乎没有成功体验。
- **打折后的点数没说明。** 中等评价的作品排第 1 只拿到打折后的点数，格子里没写打了折。玩家会以为说明里写的满额点数有错。升星记录里也不写打了几折，玩家看不出升星要靠评价。
- **提示里的叫法对不上。** 强行交片提示用的是工序名"画面"，质量那一行用的是维度名"美术"。
- **后期新番变少。** 第 30 年每季新番从 18 部降到 14 部，原因我没查。

*（此段删减了设计稿细节）*

## 开发者（2026-10-21 12:40）

去要求主会话调查，然后让主会话反映问题

<details><summary>AI 执行了 1 个操作</summary>

- `SendMessage`

</details>

### AI

已经把调查请求发给主会话（「StudioSim 项目进度和测试计划」）。请它查 4 件事：

1. **主线升星变慢，最优先。** 查清楚升星点数各从哪里来，评价打折曲线对中等评价的作品是不是扣得太重，这样是不是设计目标。另外要它核对我们俩比的是不是同一个基线，它说 new-mid-self 从 16 局降到 14 局，我测的是 20 局。
2. **打折后的点数没说明。** 问它打算在季度榜和升星记录里怎么写明打了几折。
3. **强行交片提示的叫法。** 一边写"画面"，一边写"美术"，叫法对不上；"按完成度打折"也容易让人以为是线性打折。请它给出实际的换算方式。
4. **后期新番变少。** 第 30 年每季新番从 18 部降到 14 部，请它查原因，并说明是不是有意的。

顺便请它补两个模拟：2015 年开局的同题材对照，以及会经营玩法"4 年内拿到霸权"的局数。

我要求它每条都写清楚原因和代码位置、是不是设计目标、打算怎么改，改完把提交号发回来，我再复测。它回复后，我把内容转给你。

*（此段删减了设计稿细节）*

### AI

主会话已经回复，内容如下：

1. **升星变慢**：原因是评价打折曲线太狠，中等评价的作品只能拿到一小半到一半多的点数。主会话确认这不是设计目标，已经把曲线放宽，评价越高拿得越多，到一定分数拿满（具体数值略）。它也承认上次报的基线有误，我这边是对的。
2. **打折没说明**：季度榜格子会写明加了多少点、按评价拿了几成，评级日志里也会写明评价分和拿了几成。
3. **强行交片提示的叫法**：维度名统一成"画面"。提示改成说明质量会比完成度低得多，不再写"按完成度打折"。
4. **后期新番变少**：上次的改动把中游工作室的收入也压低了，它们没法扩招。现在改成只压真正的烂片，第 30 年每季新番回到 17 部。

两个模拟缺口它也补上了。v0.27.14 已经推送（19d550a），我现在开始复测。

*（此段删减了设计稿细节）*

<details><summary>AI 执行了 4 个操作</summary>

- `Bash` Pull and create clean worktree at 19d550a
- `Bash` Run Unity check in clean worktree
- `Bash` Run tests, market, career and console sims on v0.27.14
- `Bash` Show v0.27.14 code diff for UI text and curves

</details>

### AI

The code changes match what the main session described. Two small things to note while the sims run:

- The chart cell and the log only mention the evaluation discount. Commissioned works get an extra cut on top, and that isn't shown anywhere.
- The displayed ratio truncates instead of rounding, so some evaluations show one 成 lower than the actual payout. The gap is small.

*（此段删减了设计稿细节）*

<details><summary>AI 执行了 1 个操作</summary>

- `Read` ~\AppData\Local\Temp\claude\D--worker\47a4c345-9b16-4bcc-a380-757e12c374d1\tasks\b1i3khuwy.output

</details>

### AI

The clean Unity build passed (version stamp `19d550a`, no -dirty). Still waiting on the simulations.

<details><summary>AI 执行了 7 个操作</summary>

- `Bash` Extract key v0.27.14 results
- `Grep` 美术
- `Grep` "美术"
- `Bash` Replace main build with clean build, remove worktree
- `Write` <设计文档>
- `Bash` Commit and push v0.27.14 report
- `SendMessage`

</details>

### AI

v0.27.14 复测完了，上次提的四个问题都修好了。报告是 `<设计文档>`，已推送（e388867），结果也发给了主会话。我没改代码。新包已经放到 `unity/Builds/StudioSim/`，版本号是 `19d550a`，不带 -dirty，可以直接玩。截图还是读不出来，所以界面上的文字只核对了代码。

- **升星**：每种玩法跑 20 局，看有几局能到 3★。中等工作室自制和小作坊开局，4 年内到 3★ 的局数都比 v0.27.13 回升了，但还没回到 v0.27.12 的水平。

  同题材比，认真做的 20 局全到 3★，省钱做的最多 1 局。
- **打折说明**：季度榜格子和升星记录里都写明了评价分和按评价拿了几成，读得懂。
- **强行交片提示**：现在写"配音（声音）还没开工，这一项质量是 0"，叫法也对上了。
- **业界**：第 30 年每季新番回到 17 部，倒闭、解散的次数在正常范围。
- **会经营**：20 局全拿到霸权，其中 18 局是 4 年内拿到的，达到了目标。

**剩下的小问题**
- **默认玩法还有两成局 4 年停在 2★。** 4 年攒下的点数只比 3★ 门槛多一点，余量很小。主会话决定先不调，所以试玩时可能会遇到。
- **承包作品的点数还要再额外打折，但格子和记录里都没写。** 承包作品排第 1 显示的点数和说明里的满额对不上。
- **成数显示往下取整。** 有时实际拿的比例比显示的高一成。点数本身是对的，只是文字偏低。

自动化测试这边没有卡住的问题了，剩下的要靠真人试玩。

*（此段删减了设计稿细节）*

## 开发者（2026-10-21 13:08）

问题在于时间，你说的到三星到底花了多少游戏内时间以及怎样的开局，如果一两年那么理应不到三星，如果你说拍了七八年偏宜片还没到三星就有些奇怪了

### AI

You're right. The earlier numbers didn't make the time span clear. Let me check what "第N年" actually means and how long each run lasts, then extend the run length to see.

<details><summary>AI 执行了 5 个操作</summary>

- `Bash` Check star-year formula and run length column
- `Bash` Run 14-work careers for key strategies
- `Edit` <设计文档>
- `Bash` Commit and push the time-based correction
- `SendMessage`

</details>

### AI

之前的结论需要更正：那些数据每局只做 6 部，只覆盖开局后大约 4 年。"0/20 到 3★"的意思其实是"4 年内没到 3★"，不是"一直到不了"。工具里写的"第 N 年"也比实际经过的年数多 1。

我改成每局做 14 部，20 个种子重跑了一遍，覆盖开局后大约 10 年。按开局后实际经过的时间看：

- 中等工作室认真做或默认自制：三年左右全部到 3★，之后几年内都到 4★。
- 中等工作室晚开局省钱做：五年多全部到 3★，但 10 年内只有少数局到 4★。
- 小作坊：四年多全部到 3★，到 4★ 的很少。
- 中等工作室 2003 年开局省钱做：最慢，将近八年才有大部分局到 3★，没有局到 4★。

结论有两条：

- 普通玩法一两年内到不了 3★，这和你说的"理应不到三星"一致。之前报的"两成局停在 2★"是观察时间太短造成的，我已经撤回。
- 你说的"拍七八年便宜片还没到三星"只出现在 2003 年开局省钱做这一种情况。晚开局省钱做 5 年多都能到 3★，只是之后很难再升。2003 年开局慢，是因为那时观众盘子小，评价很低的片在季度榜几乎拿不到点数，只能靠作品评价慢慢攒。这样算惩罚过重还是合理，我已经交给主会话判断。

更正已写进 `<设计文档>`（827b5d7），也发给了主会话。

*（此段删减了设计稿细节）*
