# 0.0.19 测试：台词库 v3、失语、门槛浮动、地图上的气泡

新台词来自 [danjia-voice.md](danjia-voice.md) 的“台词库 v3（已批，2026-12-08）”，已抄进 `banter.txt`。代码在 `mod/StretcherSpire/BanterV3.cs`（新）、`BanterV2.cs`、`Banter.cs`。这次没进游戏试过，只编译通过（0 错误）。

规矩照旧：每句掷骰子（看 `talk`），每个小弟 8 秒冷却。想快点看到，`switches.txt` 里写 `talk = chatty`。

## 先看日志

`spike.log`（`%APPDATA%\SlayTheSpire2\StretcherSpire\`）：

1. 开头是 `---- loaded (spike 0.0.19) ----`，没有 `banter: bad line`，没有 `patch … FAILED`。
2. 每场战斗开始有一行 `banter thresholds: block …; cards …; hit …; rounds …`：这场实际用的门槛（每场随机浮动 ±20%）。
3. 每句气泡后面括号里写了从哪冒出来：`body`（小弟身上）、`rest site`、`panel`、`panel, map open`、`left edge`（找不到面板时的左边固定位置）。

## 数字和档位（括号里是基准值，实际 ±20%）

| 什么 | 一档 | 二档 | 三档 | 最高档（失语） |
|---|---|---|---|---|
| 一回合格挡 | `block`（20） | `block_turn_2`（40） | `block_turn_3`（80） | 150 |
| 一回合出牌 | `combo`（6） | `combo_2`（10） | `infinite`（12） | 25 |
| 老大一下的伤害 | `big_hit`（30） | `big_hit_2`（60） | `big_hit_3`（100） | 250 |
| 回合数 | `long_fight`（10） | `long_fight_2`（20） | | 30，之后每约 5 回合再一次 |
| 层数 | | | | 99（老大给敌人上的能力，或老大身上的 debuff） |

**失语**：第一次过最高档时不说那一档的话，小弟说“……”。同一场后面再离谱，门槛降到最高档的一半（回合数：从约 20 回合起），说“（五体投地）”或“无语。”。日志有 `banter absurd 什么 = 多少`。

其他浮动的门槛：`overkill` 15、`bump` 15、`block_wasted` 15、`big_draw` 5、发呆 25 秒／60 秒、`map_idle` 60 秒（每次开地图重掷）、`shop_hoard` 300 金币和 `heavy_deck` 30 张（每局掷一次）、老大血量 50%／25%／5 血、小弟残血 25%。`crowd`（3 个敌人）没浮动。

## 新接上的时机

| 时机 | 什么时候 | 怎么试 |
|---|---|---|
| `big_intent` | 敌人回合结束：这回合老大没掉血、小弟掉了血；掉得多的小弟先说。每场 1 次 | 老大叠满格挡，敌人打小弟 |
| `bump` | 敌人回合里的 `bump` 改到敌人回合结束才说；说了 `big_intent` 就不说 | |
| `mate_hp_low` | 小弟掉到约 25% 血以下，残血的那位说。每场 1 次 | |
| `route_boss_*` | 地图上老大选了 Boss 格。按本幕 Boss 挑一句，没认出来说“前面那个大头像，不太友善。”；双 Boss 的第二个说“还有一个？担架加班了。”。每幕 1 次。日志 `banter route_boss: boss …` | |
| `block_turn_2` / `_3` | 结束回合时格挡到二档、三档 | |
| `combo_2`、`big_hit_2`、`big_hit_3`、`long_fight_2` | 见上表，每档每场 1 次 | |
| `hp_crit` | 老大剩约 5 血，先于残血、半血。每场 1 次 | |
| `multi_kill` | 老大一张牌打死 ≥2 个敌人（召唤的小怪不算），≥3 个换一锅端那句。每场 1 次 | |
| `act_start_HIVE` / `act_start_GLORY` | 进第二幕／第三幕，一半机会代替通用那句（第三幕和 `act_final` 轮着） | |
| `char_IRONCLAD` / `char_SILENT` / `char_FOOL` | 组队出发时小弟玩铁甲／静默／愚者 | |
| `combat_clean_mate` | 打赢时老大没掉血、小弟掉了，代替 `combat_clean` | |
| `mate_down_safe` | 小弟倒下那回合老大没掉血，代替 `mate_down` | |
| 补的句子 | `potion` `rest` `smith` `skip_card` `kill` `boss_start` `victory` `defeat` 多了几句 | |

## 地图上的气泡

地图打开时，气泡不再从战斗房、营火里小弟身上冒（那时它们在地图后面），改成从左边头像面板冒出，放在最上面一层（地图上面）。面板找不到时放在屏幕左边固定位置。**没进游戏验证过**：开着地图时看 `map_idle`、`act_*`、`route_*` 能不能看到，日志括号里应该是 `panel, map open`。
`shop_hoard`、`shop_leave_none`、`event_nothing` 是按“继续”那一下说的，地图还没打开，日志括号里是 `panel`（和 0.0.18 一样，气泡本来就在最上面一层，地图滑出来也盖不住它）；只有面板找不到时才是新的 `left edge`。

## 没做的

- 进 Boss 房时用 Boss 定制句（`boss_start`）：没做，只在地图上选 Boss 格时说。
- `crowd` 的敌人数没加浮动（3 太小，浮动会变成 2）。
- `multi_kill` 可能被同一下的 `kill` 抢掉（前担刚说完在冷却）。
- 第一张单子上还没接的照旧：`relic_cursed`、`event_gamble*`、`shop_pricey`、`lethal_intent`、`swap_talk`。
