# 0.0.18 测试：台词库 v2

新加的台词都来自 [danjia-voice.md](danjia-voice.md) 的“台词库 v2（已批，2026-12-08）”，已抄进 `banter.txt`。代码在 `mod/StretcherSpire/BanterV2.cs`（新）和 `Banter.cs`。

规矩照旧：每句都要掷骰子（概率看 `talk`），每个小弟 8 秒冷却，最多一来一回。标“里程碑”的不掷骰子、不受冷却。想快点看到，`switches.txt` 里设 `talk = chatty`。

## 先看日志

`spike.log`（`%APPDATA%\SlayTheSpire2\StretcherSpire\`）：

1. 开头是 `---- loaded (spike 0.0.18) ----`。
2. `banter: N lines from …`：N 应该比 0.0.17 多 88 行，而且**没有** `banter: bad line`。
3. `patches applied:` 这一行里应该有这些新钩子：`AfterCardDrawn`、`AfterShuffle`、`AfterPowerAmountChanged`、`AfterCardGeneratedForCombat`、`AfterCurrentHpChanged`、`AfterActEntered`、`Heal`、`GainMaxHp`、`Add`、`AddPotionInternal`、`OnSelect`、`Proceed`、`Open`、`OnChestButtonReleased`。
4. **不能有** `patch … FAILED`。有的话把那一行发给我。
5. 每说一句，日志有 `banter [时机名] 前担/后担: 台词`。新钩子出错只会写 `banter … failed`，不影响游戏。

## 新接上的时机

次数：“每场”= 每场战斗，“每幕”= 每一幕，“每店”= 每次进店。

### 战斗里

| 时机 | 什么时候 | 次数 | 怎么试 |
|---|---|---|---|
| `laoda_down` 老大倒了 | 老大死了，小弟还活着 | 里程碑 | 故意让老大死 |
| `laoda_back` 老大醒了 | 赢了这场，老大被救回 1 血 | 里程碑；同时小弟复活时不说 `mate_back` | 接上一条，打赢 |
| `mate_down_last` | 倒下的是最后一个活着的小弟（代替 `mate_down`） | 里程碑 | 两个小弟都死 |
| 开场一句 | 第 1 回合、问完打法后约 2.5 秒；已经说过组队出发、打法、Boss、队友角色句就不说。顺序：精英房 `elite_start` → 敌人 ≥3 `crowd` → `formation`（每幕 1 次）→ 普通战斗 `monster_start`（每幕 ≤2 次） | 每场 1 次 | 进精英、进多怪的战斗 |
| `long_fight` | 第 10 回合开始 | 每场 1 次 | 拖到第 10 回合 |
| `combo` 连招 | 老大一回合打出第 6 张牌 | 每场 1 次 | 一回合出 6 张 |
| `overkill` | 老大一下打出的溢出伤害 ≥15 | 每场 1 次 | 用大伤害打残血怪 |
| `big_hit` | 老大一下打出 ≥30（含被格挡的） | 每场 1 次 | |
| `big_draw` | 老大一回合额外抽了 5 张（回合开始的正常抽牌不算） | 每场 1 次 | 抽牌流 |
| `shuffle` | 老大的抽牌堆空了重新洗牌 | 每场 1 次 | 打到洗牌 |
| `kill_elite` | 精英房里老大斩杀，一半机会代替 `kill` | 照常 | |
| `boss_kill` | Boss 战打赢、最后一个死的敌人是老大打死的 | 每次 | 那一下不说 `kill` |
| `boss_half` | Boss 房里血最多的敌人第一次掉到一半以下（换阶段没接） | 每场 1 次 | |
| `block_wasted` | 结束回合时，这回合格挡 ≥15，而且所有敌人都不打算攻击 | 每场 1 次 | 先于 `block` |
| `debuff_vuln` / `debuff_weak` | 老大中了易伤／虚弱，各说各的那句 | 两句合计每场 1 次 | |
| `status_card` | 老大的牌堆被塞进状态牌（不是老大自己的牌塞的） | 每场 1 次 | 伤口、晕眩 |
| `hp_half` / `hp_low` | 老大掉到 50% 以下／25% 以下；残血优先，这一下就不说“护驾” | 各每场 1 次 | |
| `bump` | 小弟一下掉了 ≥15 血，受伤的那个自己说 | 每场 1 次 | |
| `combat_clean` | 打赢时老大这场一滴血没掉（Boss 战不说） | 每幕 1 次 | |
| `idle_long` | 已经说过 `idle` 后，老大的回合 60 秒不动 | 每场 1 次 | 放着不动 1 分钟 |
| `hurt`、`boss_start`、`kill` 等 | 只是多了几句 | | |

### 奖励

| 时机 | 什么时候 | 次数 |
|---|---|---|
| `relic` / `relic_rare` | 老大拿遗物奖励；稀有遗物说 `relic_rare` | 每次 |
| `mate_relic` | 小弟拿遗物奖励，按座位说 | 每次 |
| `card_rare` / `card` | 老大从卡牌奖励拿了稀有牌／普通牌（普通牌概率减半） | 每次 |
| `heavy_deck` | 拿牌后老大的卡组 ≥30 张（只在卡牌奖励时检查） | 每局 1 次 |
| `gold` | 老大拿金币奖励 | 每幕 1 次 |
| `potion_full` | 老大药水栏满了还去点药水 | 每幕 1 次 |
| `max_hp_up` | 老大血量上限增加 | 每幕 1 次 |

### 战斗外

| 时机 | 什么时候 | 次数 |
|---|---|---|
| `route_unknown` / `route_shop` / `route_rest` / `route_treasure` | 地图上老大选了 ? 格／商店／火堆／宝箱 | 各每幕 1 次 |
| `route_elite_again` | 这一幕已经进过精英房，又选精英（代替 `elite_pick`） | 每幕 1 次 |
| `map_idle` | 地图打开（点顶栏地图按钮的不算）60 秒老大没选路 | 每幕 1 次 |
| `act_start` / `act_final` | 进第 2 幕说 `act_start`；进最后一幕说 `act_final` | 每幕／每局 1 次 |
| `event_enter` | 进事件 | 每幕 1 次 |
| `event_hp_cost` | 事件里老大掉血 | 每次 |
| `event_heal` | 事件里老大回血 | 每次 |
| `event_curse` / `curse` | 老大卡组进了诅咒：事件里说 `event_curse`（每次），别处说 `curse`（每幕 1 次） | |
| `event_nothing` | 按“继续”离开事件，老大的牌、遗物、钱、药水、血都没多 | 每幕 1 次 |
| `shop_broke` / `shop_enter` | 进商店：买不起任何东西说 `shop_broke`，否则 `shop_enter`。日志 `banter shop: 老大 has … gold, cheapest …` | 每次 |
| `shop_buy` | 老大买东西（删牌照旧说 `shop_remove`） | 每店 1 次 |
| `shop_hoard` / `shop_leave_none` | 按“继续”离开商店：钱 ≥300 说 `shop_hoard`，否则什么都没买说 `shop_leave_none` | 各每幕 1 次 |
| `treasure_enter` | 进宝箱房，和“等老大”二选一 | 每次 |
| `treasure_open` | 老大点开宝箱 | 每次 |
| 手滑接话 | 后担手滑后，前担接“后担！手给我收回去！” | 跟着手滑 |
| `rest_enter` | 进火堆 | 每次 |
| 营火 `campfire_snore` / `campfire_drool` / `campfire_fire_out` | 营火画面搭好后约 5 秒打呼噜、约 14 秒口水桶（要开着 Zzz／口水桶）；火灭时说 `campfire_fire_out` | 每次进火堆 |
| `rest` | 多了后担“老大流口水的样子，像极了智慧。” | |

**战斗外的气泡**照旧从左边玩家面板旁冒出（位置这次没改）。下面这些都在战斗外：全部 `route_*`、`map_idle`、`act_start`、`act_final`、`event_*`、`shop_*`、`treasure_enter`、`treasure_open`、手滑接话，以及战斗外发生的 `curse`、`max_hp_up`、`potion_full`。其中 `map_idle`、`act_*`、`shop_hoard`、`shop_leave_none`、`event_nothing` 说的时候地图已经打开，**可能看不到**；看日志有没有 `banter [时机名]` 或 `no place to show`。

## 没接的（台词已在 `banter.txt`，不会说）

- `relic_cursed`：要手写一张“带坏处的遗物”表。
- `event_gamble`、`event_gamble_lose`：要手写一张“哪些事件选项是赌博”的表。
- `shop_pricey`：鼠标停在商品上的钩子没查。
- `lethal_intent`：三人局里敌人打谁不好算，和 `big_intent` 一起再定。
- `swap_talk`：和 `formation` 只用一个，用的是 `formation`。
- `boss_half` 的“换阶段”：没接，只接了半血。

## 没在游戏里验证的

- 这次全部没进游戏试过，只编译通过。最要紧的是上面第 4 条：没有 `FAILED`。
- `event_hp_cost` 只看“事件房里、不在战斗中、老大掉血”，不分是不是老大自己选的。
- `boss_half` 用“Boss 房里最大血量最高的敌人”当 Boss。
- 诅咒在开局（比如进阶加的诅咒）也可能触发 `curse`。
- 「老大躺着也能赢。」原文没写是谁说的，`banter.txt` 里先给了前担。
- `event_nothing` 只数牌、遗物、钱、药水、血；只升级或变化牌的事件也会被当成“什么也没得到”。
- 每幕开头的先古之民如果算事件房，也可能说 `event_enter`。
- 营火的火灭和休息、敲牌是同一刻，`campfire_fire_out` 和 `rest`／`smith` 抢同一个 1 秒窗口，可能总是其中一个说不上。
- 战斗外（事件里）老大掉血现在只说 `event_hp_cost`，不再说“护驾”。
