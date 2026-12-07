# 担架尖塔 Stretcher Spire

> *你醒来时，躺在一副担架上。*
>
> *前面那个在喊“老大威武”，后面那个在叹气。*
>
> *塔很高。他们没说能把你抬到顶。*
>
> **[躺好]** 交给他们。
> **[流口水]** 效果同上。

《杀戮尖塔 2》的一个 mod，**还在做，现在还不能玩**。

开一局多人，两个 AI 队友一前一后抬着你爬塔。他们叫你“老大”，替你出牌、挑路，偶尔“手滑”抢走你看中的遗物。你什么都不用做，流口水就行。

**他们不一定能把你抬上去。** 队友用的是 [AlphaDefect](https://github.com/hmty-CHEN/AlphaDefect-Public) 开源的网络。在无头引擎的测试里，它玩铁甲战士打进阶 10，大约六成能通关；抬着一位老大爬多人局会怎样，还没人知道。剩下的那几成，担架会翻。翻了他们会说：

> *是担架的错，不是老大的错。*

> 这是一个独立的非官方项目，与 Mega Crit 无关，也未获其认可。它不是 AlphaDefect 原作者的官方续作，只是在他们开源的代码和网络之上继续做。
> 仓库里**没有任何游戏文件**，也没有反编译的游戏代码。要运行，你需要自己的正版《杀戮尖塔 2》。

## 进度

可行性验证（M0）做完了：队友的网络在新版本游戏上能跑，游戏本身支持一个进程里有多个玩家，说话气泡也找到了原版的接口。详见 [docs/m0-feasibility.md](docs/m0-feasibility.md)。

| 文档 | 内容 |
|---|---|
| [docs/danjia-voice.md](docs/danjia-voice.md) | 人设、台词库和气泡规范 |
| [docs/m0-feasibility.md](docs/m0-feasibility.md) | 可行性验证报告 |

## 给开发者：在 Windows 上跑通 AlphaDefect 基线

需要：正版游戏（public-beta 分支 v0.114.0）、Python 3.12、git。所有依赖都装在仓库目录里。

```powershell
powershell -ExecutionPolicy Bypass -File scripts\setup_windows.ps1 -GameDir "D:\Games\Steam\steamapps\common\Slay the Spire 2"
powershell -ExecutionPolicy Bypass -File scripts\eval_ironclad.ps1 -Runs 100 -Envs 8
```

`setup_windows.ps1` 会下载 .NET 9 SDK、CPU 版 PyTorch、固定版本的 AlphaDefect 源码和论文里的铁甲战士网络（校验 SHA-256），从你自己的游戏目录复制程序集，编译无头引擎并跑自检。上游在 Windows 上需要的两处改动在 [patches/](patches/)。

## 使用规则

- 可以在单人和多人联机中使用。
- 每日挑战、排行榜等竞技类模式中**禁用**。

## 致谢与许可

- 引擎、观测编码、训练系统和网络权重来自 AlphaDefect（Chen, Yu, Komiyama, Huang, 2026; [arXiv:2611.31076](https://arxiv.org/abs/2611.31076)），MIT 许可。详见 [NOTICE.md](NOTICE.md)。
- 本仓库自己的代码和文档以 [MIT 许可](LICENSE) 发布。
- Slay the Spire 2 是 Mega Crit 的游戏。

---

**English.** *You wake up on a stretcher. The one in front is cheering. The one behind is sighing. The Spire is tall, and nobody promised you the top.*

Stretcher Spire (担架尖塔) is a work-in-progress Slay the Spire 2 mod: two AI teammates carry you, the "boss", up the Spire in a co-op run while you drool. They use AlphaDefect's open networks (MIT), which clear about six runs in ten at Ascension 10 as the Ironclad in headless tests, so the stretcher does tip over sometimes. Unofficial and independent: not affiliated with or endorsed by Mega Crit, not an official continuation of AlphaDefect. No game files or decompiled game code are included; bring your own copy of the game.
