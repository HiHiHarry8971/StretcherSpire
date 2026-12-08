# 创意工坊文案（老大 2026-12-08 批了）

> **老大 2026-12-08 批了。** 下面每一段都要老大点头才能贴出去。批之前不要动 Steam 页面。
> Steam 描述用 BBCode，不认 Markdown；下面代码块里的就是可以直接贴进 Steam 网页“描述”框的样子。
> 预览图：`docs/art/workshop-preview.png`（1024×1024，约 370 KB，只用了 mod 自己的火堆图；脚本 `docs/art/workshop-preview.py`）。图上那句“两个 AI 小弟，抬着你爬塔”老大 2026-12-08 批了。

## 标题

```
担架尖塔 Stretcher Spire
```

（游戏里模组列表显示的是 `StretcherSpire.json` 的 `name`，现在还是“担架尖塔 Stretcher Spire (spike)”，描述也还写着 “Spike build”。那个文件不归这份草稿管，发布前要另外改，也要老大批。）

## 中文描述

```
[i]你醒来时，躺在一副担架上。
前面那个在喊“老大威武”，后面那个在叹气。
塔很高。他们没说能把你抬到顶。[/i]

新开一局标准单人局，会多出两个 AI 队友，一前一后抬着你爬塔。他们叫你“老大”，自己出牌、喝药水、领奖励、逛商店、在火堆歇脚，偶尔“手滑”抢走你看中的遗物，一路上还会冒几句话。

[b]他们不一定能把你抬上去。[/b]队友用的是 AlphaDefect 开源的网络。测试里，它们自己打一局大约六成能通关（愚者的网络是旧版本练的，弱得多）；抬着一位老大会怎样，看你的造化。担架翻了，他们会说是担架的错。

[h2]说明[/h2]
[list]
[*]只在新开的[b]标准单人局[/b]生效。每日挑战、自定义模式、真人联机都不加队友。读档不加人。
[*]只支持 Windows。在游戏 v0.114.0 上测试。
[*]下载约 235 MB（六个角色的网络）。
[*]开关和设置：见 GitHub 上的说明（switches.txt / visuals.txt）。
[*]日志：%APPDATA%\SlayTheSpire2\StretcherSpire\spike.log，出问题请附上它。
[/list]

[h2]致敬 AlphaDefect[/h2]
没有 AlphaDefect，就没有这副担架。小弟们会打牌，全靠 AlphaDefect 的作者公开了代码和训练好的网络。喜欢的话，请去给他们点个星：
https://github.com/hmty-CHEN/AlphaDefect-Public

[h2]声明[/h2]
这是独立的非官方粉丝作品，与 Mega Crit 无关，也未获其认可。不含任何游戏文件。
队友的网络和观测编码器来自 AlphaDefect（MIT，作者 Qiyue Chen 等，arXiv:2611.31076），这不是他们的官方作品。用到的第三方许可见 mod 文件夹里的 THIRD_PARTY_NOTICES.txt。
源码（MIT）：https://github.com/HiHiHarry8971/StretcherSpire
```

## English description

```
[i]You wake up on a stretcher.
The one in front is shouting "Long live the Boss." The one behind is sighing.
The Spire is tall. Nobody said they could carry you to the top.[/i]

Start a new standard single-player run and two AI teammates join you, one at each end of the stretcher. They call you "Boss", play their own cards, drink potions, take rewards, shop, rest at campfires, now and then "accidentally" grab the relic you wanted, and chatter along the way.

[b]They may not get you up there.[/b] The teammates run AlphaDefect's open-source networks. In testing, playing a run on their own, they win roughly six times in ten (the Fool's network was trained on an older version and is much weaker). Carrying a Boss is another matter. If the stretcher tips over, they will blame the stretcher.

[h2]Notes[/h2]
[list]
[*]Only affects [b]new standard single-player runs[/b]. Daily, Custom and real multiplayer get no teammates. Loading a save adds nobody.
[*]Windows only. Tested on game version v0.114.0.
[*]About 235 MB download (one network per character).
[*]Switches and settings: see the GitHub page (switches.txt / visuals.txt).
[*]Log: %APPDATA%\SlayTheSpire2\StretcherSpire\spike.log. Please attach it to bug reports.
[*]Teammates speak Chinese for now.
[/list]

[h2]Thanks to AlphaDefect[/h2]
Without AlphaDefect there would be no stretcher. The teammates can play only because the AlphaDefect authors released their code and trained networks. If you enjoy this, please give their project a star:
https://github.com/hmty-CHEN/AlphaDefect-Public

[h2]Disclaimer[/h2]
An unofficial fan project, not affiliated with or endorsed by Mega Crit. Contains no game files.
The teammates' networks and observation encoder come from AlphaDefect (MIT, by Qiyue Chen et al., arXiv:2611.31076); this is not an official AlphaDefect release. Third-party licences: THIRD_PARTY_NOTICES.txt in the mod folder.
Source (MIT): https://github.com/HiHiHarry8971/StretcherSpire
```

## 待老大定的几处

- “大约六成”：出自 `docs/characters.md`，是队友**自己**在无头引擎里打 100 局（单人 A10）的通关数，五个角色 62–69 局，愚者 23 局。没有测过抬着真人老大的胜率，所以文案只说“测试里，它们自己打一局”。
- 英文版加了一句 “Teammates speak Chinese for now.”：台词现在只有中文。如果台词有英文了就删掉。
- Steam 标签：这份草稿没定，上传后在网页上选（官方工具说 “Tools & APIs” 只给工具类 mod 用，我们不选它）。
- 下载大小写的是 0.0.18 的 234.5 MB；最后打包时 `scripts/package_workshop.ps1` 会打印实际大小，有出入就改。
