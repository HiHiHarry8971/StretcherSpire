# 担架台词审批单 第二轮（已批，2026-12-08）

> **老大 2026-12-08 批了，附改法上面几条：**
> - 伤害、层数、格挡、回合数、一回合出牌数堆到离谱时，设一个夸张的最高档；超过它小弟就失语（只用“……”“（五体投地）”“无语。”）。同一场后面再出现，失语来得更快。
> - 精英不用定制。
> - 按数值触发的时机不要完全固定，门槛上下随机浮动约 20%。
> - 战斗外（地图、事件）的气泡照旧从左边头像面板冒出，但要保证地图打开时也看得见，必要时放到地图上面一层。
> - 今晚 23:00 发第一版创意工坊：难的先放着、列出来；新钩子都要 try/catch，只往 spike.log 记。

**怎么审：** 跟第一张审批单一样。每句前面一个方框，打勾 `[x]` = 批，不打勾 = 不要；想改就直接改文字，或在后面写“改：……”。一来一回的算一条，整条一起批或一起不要。

> 这一轮按老大看完 [banter-review.md](banter-review.md) 后提的意见写：前 4 节是老大点名要改的；第 5 节是照同样的思路（按大小分档、按具体对象定制、常说的多备几句、小弟替老大挨打）补的。全部是提案，一句都还没进 `banter.txt`。
> 前担 = 嗓门大的马屁精，可以用 `[jitter]` 喊；后担 = 话少、阴阳怪气，从不喊。每个气泡不超过 14 个字（标签不算）。

## 1. 优先 5 改定义：老大没挨打，小弟替老大挨了 `big_intent`

敌人回合结束时，这回合老大一滴血没掉、小弟掉了血（敌人的攻击落在小弟身上）。谁挨了打谁先说。每场 1 次。和 `bump`、`hurt` 撞车时只说这一句；`mate_hp_low` 照常另算。（还不确定能不能接：要在敌人回合结束时比较老大和小弟的血量，钩子待查）

- [ ] 前担：[jitter]打我！别碰老大！[/jitter] → 后担：它真听你的。
- [ ] 前担：小的皮厚，老大接着睡！
- [ ] 前担：这一下，小的替老大收了！
- [ ] 后担：这刀记老大账上，我先垫。
- [ ] 后担：挨打这活儿，归我们。
- [ ] 后担：老大一根汗毛没动。
- [ ] 后担：垫背是本职工作。

## 2. 下一格是 Boss，按 Boss 定制 `route_boss_near`

老大选的下一格是 Boss 时，按这一幕的 Boss 挑对应的一句（本幕 Boss 的 id 可以读 `s.Act.BossEncounter`，上游 `Header.cs` 就是这么读的）。每幕 1 次。没认出来的 Boss 用原来那句“前面那个大头像，不太友善。”

> **Boss 名单**（v0.114.0，来源：`upstream/AlphaDefect-Public/game-v0.114.0/engine/catalog/v0.114.0/catalog.json` 里四个 `ACT.*` 条目引用的 Boss 遭遇，和 `rust-engine/vendor/sts2-core/src/run_room_gen.rs` 的幕表对得上）。招式名取自同目录的 `vocab.txt`（`MOVE:怪物.招式`），能力和卡牌取自 catalog 里怪物条目的 `ref:`。代码里没有游戏内中文名，也看不出立绘长什么样，所以台词只拿招式和能力开玩笑。
>
> | 幕 | Boss 遭遇 id | 游戏内中文名 |
> |---|---|---|
> | 第一幕（OVERGROWTH） | CEREMONIAL_BEAST_BOSS、THE_KIN_BOSS、VANTOM_BOSS | 待查 |
> | 第一幕另一版（UNDERDOCKS） | LAGAVULIN_MATRIARCH_BOSS、SOUL_FYSH_BOSS、WATERFALL_GIANT_BOSS | 待查 |
> | 第二幕（HIVE） | KAISER_CRAB_BOSS、KNOWLEDGE_DEMON_BOSS、THE_INSATIABLE_BOSS | 待查 |
> | 第三幕（GLORY） | AEONGLASS_BOSS、QUEEN_BOSS、TEST_SUBJECT_BOSS | 待查 |
>
> 上游的中文报告里有几个叫法（仪式兽、拉加维林女族长、瀑布巨人／瀑布巨兽、帝王蟹／凯撒蟹、知识恶魔、贪噬者、永恒之镜／永世沙漏、女王、实验体），但互相对不上，不是游戏里的名字，所以台词里不用。`MOCK_BOSS_ENCOUNTER` 是测试用的，不算。

### CEREMONIAL_BEAST_BOSS
依据：招式 STAMP、PLOW（犁）、BEAST_CRY、STOMP、CRUSH、STUN；血掉到犁的数值以下会被打晕。

- [ ] 后担：前面那头会犁地，别挡道。

### THE_KIN_BOSS
依据：KIN_PRIEST（BEAM、ORB_OF_FRAILTY、ORB_OF_WEAKNESS、RITUAL）带几个 KIN_FOLLOWER（MINION，招式 POWER_DANCE、BOOMERANG、QUICK_SLASH）。

- [ ] 后担：前面一个祭司，带一群伴舞。

### VANTOM_BOSS
依据：招式 INK_BLOT、INKY_LANCE（墨水）、DISMEMBER（往牌堆塞[gold]伤口[/gold]）、PREPARE；能力 SLIPPERY（前几下打它只掉 1 血）。

- [ ] 后担：前面那位甩墨水，还滑手。

### LAGAVULIN_MATRIARCH_BOSS
依据：招式 SLEEP、SOUL_SIPHON、DISEMBOWEL、SLASH；能力 ASLEEP、PLATING。

- [ ] 后担：前面那位在睡，跟老大一样。

### SOUL_FYSH_BOSS
依据：招式 BECKON（往牌堆塞牌）、GAZE、SCREAM、FADE、DE_GAS；能力 INTANGIBLE。

- [ ] 后担：前面那条鱼，摸不着。

### WATERFALL_GIANT_BOSS
依据：招式 PRESSURIZE、PRESSURE_UP、ABOUT_TO_BLOW、EXPLODE、PRESSURE_GUN；能力 STEAM_ERUPTION。

- [ ] 后担：前面那位在憋气，会炸。 → 前担：[jitter]老大先炸了它！[/jitter]

### KAISER_CRAB_BOSS
依据：两只钳子 CRUSHER 和 ROCKET 一左一右（BACK_ATTACK_LEFT／RIGHT、SURROUNDED）；ROCKET 有 LASER、TARGETING_RETICLE。

- [ ] 后担：前面那只蟹，两边夹人。 → 前担：[jitter]螃蟹！老大今晚加餐！[/jitter]

### KNOWLEDGE_DEMON_BOSS
依据：招式 CURSE_OF_KNOWLEDGE、PONDER、KNOWLEDGE_OVERWHELMING、SLAP；会弹出选牌画面让玩家选。

- [ ] 后担：那位爱出题，老大别交白卷。

### THE_INSATIABLE_BOSS
依据：招式 SALIVATE（流口水）、LIQUIFY_GROUND（能力 SANDPIT）、LUNGING_BITE、THRASH。

- [ ] 后担：前面那位流口水，比老大还多。

### AEONGLASS_BOSS
依据：招式 EYE_LASERS、EBB、INCREASING_INTENSITY；能力 WITHERING_PRESENCE、ARTIFACT；512 血，十二个 Boss 里最多。

- [ ] 后担：前面那位，眼睛射激光。 → 前担：五百多血？老大慢慢砍！

### QUEEN_BOSS
依据：带着 TORCH_HEAD_AMALGAM；招式 PUPPET_STRINGS（能力 CHAINS_OF_BINDING）、YOU_ARE_MINE、OFF_WITH_YOUR_HEAD、EXECUTION、BURN_BRIGHT_FOR_ME。

- [ ] 后担：前面那位，要砍老大的头。 → 前担：[jitter]先砍小的！[/jitter]

### TEST_SUBJECT_BOSS
依据：招式 RESPAWN、PHASE3_LACERATE（至少三个阶段），会改血量上限、回血；能力 ADAPTABLE、ENRAGE、NEMESIS、PAINFUL_STABS。

- [ ] 后担：前面那位，倒了还会爬起来。 → 前担：会复活？跟小的们学的！

### 第三幕连打两个 Boss 的第二个
打完第一个 Boss、下一格是第二个 Boss 时，先说这句，代替上面的定制句。1 次。

- [ ] 后担：还有一个？担架加班了。

## 3. 一回合叠的格挡，分三档 `block_turn`

老大一回合累计的格挡到了哪一档就说哪一档：一档 ≥20，二档 ≥40，三档 ≥80。同一回合只说最高的那档；每档每场 1 次。一档沿用第一张审批单的两句（“老大这是铁桶阵！”“缩着也是一种美。”），这里只写二、三档。

### 二档（≥40）
- [ ] 前担：[jitter]城墙！老大砌了城墙！[/jitter]
- [ ] 后担：这么厚，敌人都看不见了。

### 三档（≥80）
- [ ] 前担：[jitter]老大本人就是一座塔！[/jitter]
- [ ] 后担：再叠，担架要压塌了。

## 4. 小弟自己残血，多几句备选 `mate_hp_low`

小弟自己掉到 25% 血以下时，残血的那个说，从他自己的几句里挑。每场 1 次。第一张审批单那句“我还行……大概。”留给后担。

- [ ] 前担：[jitter]小伤！不碍事！[/jitter]
- [ ] 前担：只剩一口气，也给老大喊！
- [ ] 前担：小的还能抬，老大别下来！
- [ ] 后担：血不多，手还稳。
- [ ] 后担：再挨一下，换老大抬我。
- [ ] 后担：没事，就是有点透风。

## 5. 照同样思路补的（老大没点名，是推的）

### 5.1 按大小分档

#### `combo` 二档
老大一回合打出 ≥10 张牌时（一档 ≥6 张是优先 10；≥15 张直接用已批的 `infinite`“转起来了”，不另写）。每场 1 次。（还不确定能不能接）

- [ ] 前担：[jitter]十连！老大手冒烟了！[/jitter] → 后担：这回合比我一辈子长。

#### `big_hit` 二档、三档
老大一下打出 ≥60（二档）、≥100（三档）伤害时，一档 ≥30 是第一张审批单的。每档每场 1 次。

- [ ] 前担：[jitter]这一下，山都得让路！[/jitter]
- [ ] 后担：数字太长，我数不过来。

#### `multi_kill`
老大一下打死 ≥2 个敌人时说第一句，≥3 个说第二句（召唤出来的小怪不算）。每场 1 次。（还不确定能不能接）

- [ ] 前担：[jitter]一石二鸟！[/jitter]
- [ ] 前担：[jitter]一锅端！老大威武！[/jitter] → 后担：排队倒，挺有纪律。

#### `hp_crit`（血量第三档）
老大剩 ≤5 血时（`hp_half` 是 50%，`hp_low` 是 25%，这是再往下一档）。每场 1 次。

- [ ] 前担：[jitter]一丝血！老大最帅的时候！[/jitter] → 后担：都别喘气，老大怕吹。

#### `long_fight` 二档
第 20 回合开始时（第 10 回合那句是第一张审批单的）。每场 1 次。

- [ ] 后担：老大，天都亮了。

### 5.2 按具体对象定制

#### `act_start` 按幕
进第二幕、第三幕第一格时，按幕挑一句，跟已批的通用句轮着用。每幕 1 次。（还不确定能不能接）

- [ ] 后担：这一幕，全是虫子。（第二幕 HIVE）
- [ ] 后担：楼顶风大，给老大盖好。（第三幕 GLORY）

#### 队友用的角色：补上另外三个
`party_start` 时按小弟自己的角色挑一句（故障机器人、亡灵契约师、储君已批）。1 次。

- [ ] 前担：铁甲在此，老大躺稳！（玩铁甲战士时）
- [ ] 后担：嘘，猎人干活不出声。（玩静默猎手时）
- [ ] 前担：哇、啾、叽！给老大奏一曲！（玩愚者时；哇、啾、叽是愚者的三种旋律）

> 第 2 节的 Boss 定制句，也可以在老大没经过 `route_boss_near`（比如直接进了 Boss 房）时挪到 `boss_start` 用，不用另写。精英一共 12 种，挨个定制太多，这轮先不写。

### 5.3 常说的多备几句

#### `potion` 再补
老大喝药水时（已接线）。

- [ ] 前担：一口闷！老大海量！
- [ ] 后担：喝完了，瓶子我扛。

#### `rest` 再补
老大在火堆休息时（已接线，现在只有 1 句）。

- [ ] 后担：老大睡吧，我数羊。
- [ ] 前担：一觉醒来，老大又精神了！

#### `smith` 再补
老大在火堆敲牌时（已接线，现在只有 1 句）。

- [ ] 前担：[gold]升级[/gold]！老大的牌在发光！
- [ ] 后担：敲了一宿，手都麻了。

#### `skip_card` 再补
老大跳过卡牌奖励时（已接线）。

- [ ] 后担：都不配进老大的卡组。

#### `kill` 再补
老大打死普通敌人时（已接线，现在 3 句）。

- [ ] 前担：老大点谁，谁就倒！
- [ ] 后担：又一个，记老大账上。

#### `boss_start` 再补
进 Boss 房时（已接线）。

- [ ] 前担：[jitter][gold]Boss[/gold]！全员护驾！[/jitter]
- [ ] 后担：大的来了，担架绑紧。

#### `victory` 再补
通关时（已接线）。里程碑。

- [ ] 前担：[jitter]登顶！担架没散！[/jitter] → 后担：上来了，腰也断了。

#### `defeat` 再补
失败时（已接线）。里程碑。

- [ ] 后担：塔太高，担架太短。 → 前担：下把老大一定躺赢！

### 5.4 小弟替老大挨打

#### `combat_clean` 变体
战斗结束，老大一滴血没掉、小弟掉了血时，用这句代替 `combat_clean` 的两句。每幕 1 次。（还不确定能不能接）

- [ ] 后担：老大没掉血，我掉了。

#### `mate_down` 变体
小弟倒下的那个回合老大没掉血时，倒下的小弟说这句代替 `mate_down`。每次（里程碑）。

- [ ] 倒下的小弟自己说：老大没事吧？那就好……

---

共 57 条
