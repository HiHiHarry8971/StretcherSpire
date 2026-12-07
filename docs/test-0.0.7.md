# 0.0.7 测试说明：队友在战斗外自己做决定

这一版的变化：铁甲队友在战斗外也用网络做决定（以前一律跳过）：

- **卡牌奖励**：每场仗打完，队友领自己的金币，再从自己的卡牌奖励里挑一张或跳过（不会重抽）。
- **火堆**：进火堆约 1 秒后，队友各自选休息或敲牌（敲哪张也是网络选），选完就离开自己的火堆。
- **宝箱**：队友不再抢在老大前面随机投票；老大投完，队友再投。队友不投老大投的那件（可以投别的或跳过）。“手滑”抢老大那件还没做。

事件、商店照旧：跟老大投票，选择跳过。

## 安装

先把游戏关掉，然后在仓库目录运行：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\install_mod.ps1 -GameDir "D:\Games\Steam\steamapps\common\Slay the Spire 2"
```

## 测什么

1. 开一局普通单人，打完第一场仗。领完自己的奖励后，看日志里队友是不是拿了牌或跳过，金币涨没涨。
2. 打几场以后看队友的牌组（多人界面上点队友头像）：牌数应该在涨。
3. 进火堆：等一两秒，看队友有没有休息（掉血的话血会回）或敲牌；然后老大自己选、离开，**确认能离开**。也试一次老大一进火堆就马上选、马上走。
4. 开宝箱：老大先挑，看队友是不是在老大挑完以后才投，最后遗物怎么分。

## 看日志

日志：`%APPDATA%\SlayTheSpire2\StretcherSpire\spike.log`，开头应是 `---- loaded (spike 0.0.7) ----`。

每个决定一行，格式和战斗一样：选了什么、分数最高的三个、候选个数、毫秒数，例如

- `#2 card reward: net → 拿 POMMEL_STRIKE | top: … | 4 candidates, 12.0 ms`，之后 `choice … answered by its decision`、`#2 card reward: taken`（跳过是 `skipped`），最后 `#2 rewards done: deck 11 cards, gold 120`
- `#2 rest site: net → HEAL | top: …`，然后 `#2 rest site: HEAL → done, HP 70/80`
- 敲牌时多一行 `#2 smith: net → 选 BASH | top: …`
- `#2 treasure: net → …`，然后 `#2 treasure: votes … (老大: …)`
- 末尾带 `(top choice … not available to teammates)`：网络最想要的是队友不能做的（比如战斗外喝药、重抽、老大那件遗物），改选了次好的

有问题的样子（请把整段日志发回来）：

- `net decision FAILED, skip`：编码或网络出错，这次跳过
- `… failed, skipped` / `rest site choice failed` / `treasure vote failed`
- 火堆或宝箱房间走不了、游戏卡死

## 没验证过的

- **整个 0.0.7 没在游戏里跑过**，只编译通过。
- 无头检查证明了：卡牌奖励和火堆的候选生成器在单人时和上游逐字节一致（3 局 2,141 个局面全部相同，含 49 个卡牌奖励、30 个火堆）。**没证明**的：游戏里给队友喂进编码器的界面状态（同组奖励、没领的药水和遗物）、敲牌选牌的候选（照上游手写，没进无头检查）、宝箱（标准答案里没有宝箱局面）。
- 网络只在单人里训练过：三张遗物任选、看不到老大投了什么，这些它都没见过。
- 队友没领的药水、遗物奖励一直挂着不领（和以前一样）。
- 火堆里游戏给远程玩家播的动画、提示在假多人里是什么样。
