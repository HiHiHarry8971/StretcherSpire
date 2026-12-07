# 0.0.6 测试说明：铁甲队友用网络打仗

这一版的变化：两个队友固定是**铁甲战士**（不管老大选谁），战斗里由 AlphaDefect 的铁甲战士网络出牌、用药水。其他角色的队友（目前不会出现）和网络出错时，退回原来的笨规则。战斗外照旧：跟老大投票、选择一律跳过。

## 安装

先把游戏关掉，然后在仓库目录运行：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\install_mod.ps1 -GameDir "D:\Games\Steam\steamapps\common\Slay the Spire 2"
```

mod 目录里应该多出三个文件：`ironclad.onnx`（73 MB）、`vocab.txt`、`aliases.txt`。

## 测什么

1. 开一局普通单人（不要每日挑战、自定义）。开局两个队友都是铁甲战士。
2. 打第一场仗：**等两个队友都出完牌再点结束回合**（老大一结束，所有人的回合都结束，这一点没变）。看队友出的牌像不像样：有没有先上易伤、该挡的时候挡、药水用得是不是太随便。
3. 尽量多打几场，最好打到第一幕 Boss。注意有没有卡住、队友一张牌都不出、或者一回合出很多次同一个动作。

## 看日志

日志：`%APPDATA%\SlayTheSpire2\StretcherSpire\spike.log`

正常的样子：

- `---- loaded (spike 0.0.6) ----`，然后 `onnx probe: OK`
- `teammates added: …（老大）| IRONCLAD#… | IRONCLAD#…`
- 第一个队友回合开始时一行 `policy: Ironclad network loaded in … ms (vocabulary … keys, … aliases)`（只出现一次，可能要一两秒，画面会顿一下）
- 之后每个决定一行，例如
  `#2 net → 出 BASH → … | top: 出 BASH → … 3.10, 出 STRIKE_IRONCLAD → … 1.20, 结束回合 0.50 | 6 candidates, 9.5 ms`
  依次是：选了什么、分数最高的三个选项、候选个数、这一步花的毫秒数（无头测试里约 10 毫秒，游戏里慢几倍也正常）
- 出牌后 `#2: BASH → Finished` 之类；用药水是 `uses …` 然后 `used`
- 选了“结束回合”的队友这回合就停手，然后 `done: N card(s) …`

有问题的样子（看到请把整段日志发回来）：

- `policy: loading FAILED`：文件没装上或载入失败，队友全部退回笨规则
- `net decision FAILED`：编码或网络出错，这个队友这回合剩下的用笨规则
- `safety cap reached`：一回合做了 30 个动作，可能在原地打转
- `still … after 8 s` / `still queued after 8 s`：牌或药水卡住了
- 游戏卡死、报错弹窗

## 没验证过的

- 网络只在**单人**局面里训练过；三个人一起打、敌人血更厚，它会怎么打不知道
- 三个铁甲战士同时上场游戏本身有没有问题（画面、站位、卡牌奖励）
- 队友用药水这条路（和出牌走同一个队列，但还没在游戏里跑过）
- 网络在游戏里每步要多久
- 打牌时要队友再选一次的牌（头槌、武装、燃烧契约这类）还是一律跳过，不是网络选的
- 队友不会把牌、药水用在别的玩家身上（网络没见过多人，这类选项先去掉了）
- 老大正在出牌的时候队友也在看局面做决定，两边同时动会不会出怪事
