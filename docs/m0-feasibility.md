# M0 可行性验证报告

日期：2026-12-07　游戏版本：v0.114.0（public-beta）　上游：AlphaDefect-Public @ `51b6ccb`
机器：Intel Core Ultra 9 275HX（24 核）、RTX 5070 Laptop 8GB、内存 15.4GB、Windows 11

## 结论

| 风险 | 结论 | 依据 |
|---|---|---|
| ① 本地接入 AI 队友 | **可行，路线比预想的好**：游戏自带“假多人”（一个进程、多个玩家），不需要多开游戏 | §2 |
| ② AlphaDefect 在 v0.114.0 上能跑 | **可行**：Windows 上编译、自检都通过；铁甲战士 A10 贪心 100 局通关 62 局（论文 67.9%，在误差范围内），0 局卡住；CPU 上每个决定约 15 ms | §1 |
| ③ 实时游戏桥接 | **可行，但还没写代码**：官方有 mod 加载器和 Harmony；AutoSlay 展示了在真实游戏里出牌、结束回合、用药水的接口；原生气泡有公开的创建接口 | §3 |

还没验证、要在 M1 前先做的一件事：写一个最小 mod，在真实游戏里开一局“老大 + 2 个假人”的假多人对局，确认界面、战斗回合和存档都正常。

## 1. AlphaDefect 基线（Windows，v0.114.0）

**搭建**（全部装在仓库目录里，见 `scripts/setup_windows.ps1`）：

- .NET 9 SDK 9.0.321（微软签名的安装脚本），CPU 版 PyTorch。
- 上游用 `git clone` 在 Windows 上检出失败：`data/training/stats_archive/` 下有一个文件名含冒号。改用固定提交的源码包，解压时跳过这一个文件（训练统计存档，引擎不用）。
- 上游在 Windows 上需要两处改动（`patches/upstream-windows-env.patch`，都在 `sts2env/env.py`）：
  1. dotnet 路径写死为 `~/.dotnet/dotnet`，加了环境变量 `STS2_DOTNET` 覆盖；
  2. 并行环境用 `select()` 监听引擎管道，Windows 不支持对管道 select，改成每个引擎一个读线程。

**编译和自检**：`game-v0.114.0/engine/Sts2Headless` 编译 0 错误、4 个警告（与上游报告一致）。`selfcheck` 通过：兼容层 184 处全部找到，词表外的键 0 个，6 个角色冒烟测试共 114 局、0 异常、0 卡住，用时 9 秒。

**贪心对局**：铁甲战士网络 `ironclad_ema_v24782.pt`（weights-v6，SHA-256 校验一致），A10，论文的 R1 种子前 100 个，8 个引擎并行，CPU 推理。

| 指标 | 结果 |
|---|---|
| 通关 | **62 / 100**（62%，95% 置信区间约 52%–71%） |
| 卡住 | 0 局 |
| 平均到达层数 | 45.4 |
| 输在哪一幕 | 第一幕 7 局，第二幕 5 局，第三幕 26 局 |
| 用时 | 569 秒（8 个引擎并行，约 5.7 秒一局） |

论文在 v0.113.1 上报告这个网络在 R1 上贪心通关 67.9%，落在我们的置信区间内。100 局分不出 6 个百分点的差别，所以结论是：**在 v0.114.0 和 Windows 上复现了上游的水平，没有发现退化**。要精确比较需要几百局以上，M0 不需要。

**CPU 推理耗时**（同一网络，一次只算一个决定，即队友在真实游戏里的用法；2 局共 1,486 次）：

| 线程数 | 平均 | 中位数 | 99% 分位 | 最慢 |
|---|---|---|---|---|
| 1 | 16.3 ms | 15.1 ms | 35.3 ms | 44.7 ms |
| 2 | 14.5 ms | 13.7 ms | 26.9 ms | 30.0 ms |

一局约 740 个决定。队友每个决定十几毫秒，比游戏动画短得多，**担架模式 M1 对 CPU 没有压力**。这是 PyTorch 的数字，只算网络前向，不含观测编码，并且是在空闲的 24 核机器上、没有游戏同时运行时测的；配置较低的电脑要在 mod 里实测。mod 里打算换成 ONNX Runtime，届时再测一次。

## 2. 联机：游戏自带假多人

以下来自本地反编译 `sts2.dll`（只用于研究，不提交、不分发）。

- `RunManager.IsSingleplayerOrFakeMultiplayer` 的判断是 `NetService.Type == NetGameType.Singleplayer`：一局里可以有多个玩家，而网络服务是单人的。这就是“假多人”。
- 宝箱的 `TreasureRoomRelicSynchronizer.VoteForDummyPlayers()` 在假多人且玩家多于一人时，替非本地玩家随机投票。也就是说，游戏已经考虑了“非本地玩家由程序代替”的情况。
- `RunManager.SetUpTest(RunState, INetGameService, …)` 和 `AbstractTestNetHost` 是官方测试用的入口。
- 另有 ENet 直连（`Transport.ENet.ENetHost/ENetClient`），可以作为备选：多开游戏实例在本机互连。但内存只有 15GB，多开 3 个实例会很紧，所以优先走假多人。

**对担架模式的意义**：一个游戏进程里有老大和 2 个 AI 队友；mod 替队友出牌、选牌、投票。

**宝箱猜拳的真实规则**（`RelicPickingResult.GenerateRelicFight`）：多人投同一件遗物时，每轮每人的出拳由 `_rng.NextItem(possibleMoves)` 产生，即游戏的随机数，玩家不能选。出拳不是两种不同的手势就算平局重来；输家淘汰，直到剩一人。随机数事先就定了，程序理论上能提前算出输赢，所以担架规则规定：小弟抢不抢，不看猜拳结果。

## 3. 实时桥接的零件

| 需要什么 | 游戏里有什么 |
|---|---|
| 加载我们的 mod | `MegaCrit.Sts2.Core.Modding.ModManager`，Harmony 补丁；创意工坊 mod 的清单格式（id、name、has_dll、dependencies、affects_gameplay）。社区框架 BaseLib、RitsuLib 可参考 |
| 替队友行动 | 官方自动测试框架 AutoSlay 用的接口：`CardCmd.AutoPlay(context, card, target)`、`PlayerCmd.EndTurn(player, …)`、药水 `EnqueueManualUse(target)`，以及每种房间和界面的处理器。注意：AutoSlay 是压力测试机器人，会给自己加无敌类的能力并随机出牌，我们只借用它调用的接口，不照搬它的逻辑 |
| 说话气泡 | `NSpeechBubbleVfx.Create(text, speaker, seconds, color)`，文字是游戏的富文本。原版怪物喊话用 `[jitter]`（抖动）、`[sine]`（波动）和颜色标签 `[gold]` `[red]` `[blue]` 等 |
| 禁用竞技模式 | 每日挑战 `DailyRun`、排行榜 `LeaderboardManager` 都能识别 |
| 把局面喂给网络 | AlphaDefect 的观测编码器（`Engine/Obs/`）直接读游戏对象，理论上可以在 mod 里复用同一套编码；需要在 M1 验证它在真实游戏进程里（而不是无头引擎里）能否工作 |

## 4. 下一步（M0.5 → M1）

1. **假多人 spike**：最小 mod，从主菜单开一局“老大 + 2 个假人”，打完第一场战斗。
2. **观测编码搬进 mod**：在真实游戏里编码一帧，与无头引擎同一局面的帧逐字节对比。
3. **队友出手**：用网络为一个假人选一个动作并执行，配一句气泡。
4. 以上都通过后进入 M1（担架模式 v1）。

## 5. 发布到创意工坊：要求和待查事项

AlphaDefect 的实机桥接 mod 没有公开（它的 NOTICE.md 列为不包含），它的方案是游戏内 mod 加外部 Python 进程，不能作为单个 mod 发布。我们的目标是**一个自包含的 mod**：

- 网络导出为 ONNX，在 mod 里用 ONNX Runtime 推理，不带 Python 和 PyTorch。
- 玩家侧体积目标：一个角色约 100 MB（mod 本体 + 一个网络 75 MB；半精度约 37 MB）。多个角色按需下载。开发环境的 .NET SDK（727 MB）和 PyTorch（679 MB）玩家不需要。
- 清单 `affects_gameplay: true`；不打包任何游戏文件；按 MIT 署名 AlphaDefect。
- 每日挑战、排行榜中禁用。

已有的参照：创意工坊上已有 50–60 MB 的 mod。

上架前要查清：Mega Crit 的 Content Policy 对 mod 的要求；创意工坊单个物品的大小上限；正式分支的版本（目前在测试分支 v0.114.0 上验证）。

## 附：复现

```powershell
powershell -ExecutionPolicy Bypass -File scripts\setup_windows.ps1 -GameDir "<你的游戏目录>"
powershell -ExecutionPolicy Bypass -File scripts\eval_ironclad.ps1 -Runs 100 -Envs 8
```
