# 担架尖塔：设置一览

两个设置文件，都是每行一个 `名字 = 值`，`#` 后面是注释，写错的行会在日志里记一句然后忽略。日志在 `%APPDATA%\SlayTheSpire2\StretcherSpire\spike.log`。

## switches.txt（玩法开关）

位置：`%APPDATA%\SlayTheSpire2\StretcherSpire\switches.txt`（和日志同一个目录，默认没有这个文件，要自己新建）。
游戏启动时读一次，改完要**重开游戏**。没写的项就是默认值。日志开头的 `switches: …` 一行列出实际生效的值。

| 名字 | 默认 | 作用 |
|---|---|---|
| `teammates` | on | 新开标准局时加队友。off：普通单人局，mod 别的什么都不做 |
| `teammates_count` | 2 | 新开标准局加几个队友：`2` = 前担和后担；`1` = 只有前担。只影响新开的局，读档还是存档里那么多人 |
| `teammate_chars` | auto | 新开标准局队友的角色。`auto`：按网络强弱挑（见 [characters.md](characters.md)），尽量不和老大同角色；也可以写角色 ID，逗号隔开，按前担、后担的顺序，例如 `silent, defect`；只写一个就两人都是它。可用：`ironclad`、`silent`、`defect`、`regent`、`necrobinder`、`fool` |
| `combat` | on | 队友在战斗里出手。off：队友从不出牌，老大一个人打 |
| `combat_net` | on | 战斗用队友各自角色的网络。off：退回最早的简单规则 |
| `combat_potions` | on | 网络可以在战斗里喝药水。off：只出牌 |
| `rewards` | on | 队友自己处理战斗奖励（金币、卡牌奖励、关掉奖励界面）。off：队友的奖励一直开着（0.0.6 的样子） |
| `other_rewards` | on | 队友用整套奖励界面：药水、遗物、先领哪个。off：只领金币和卡牌奖励（0.0.7） |
| `rest_site` | on | 队友在火堆用网络选休息还是敲牌。off：老大离开时队友的火堆直接关掉 |
| `smith` | on | 队友在火堆可以敲牌。off：从不选敲牌，休息等其他选项照常 |
| `treasure` | on | 宝箱：老大先投，队友用网络后投。off：游戏自带的随机投票 |
| `treasure_slip` | on | 后担偶尔“手滑”也投老大那件遗物。off：从不和老大抢。只有一个队友时不会发生 |
| `events` | on | 事件里队友自己选项（不共享的事件）、选牌。off：跳过 |
| `shop` | on | 队友在商店用网络买东西、删牌。off：什么都不买 |
| `tactics` | on | 担架玩法：战斗开始问老大“这仗怎么打”。off：不问，按 0.0.10 的打法 |
| `tactic` | remembered | 战术：`remembered` 用勾过“以后都这么打”的答案，没有就问；`ask` 忘掉记住的答案，每场都问；也可以直接定死：`first`（老大先请）、`kill`（小弟开路，老大补刀）、`drool`（本老大要流口水） |
| `talk` | normal | 队友说话多少：`quiet` 30%、`normal` 45%、`chatty` 60%、`off` 不说话 |

开关的值写 `on` / `off`；`teammates_count` 写 `1` / `2`；`teammate_chars` 写 `auto` 或角色 ID；`tactic`、`talk` 写上表里的词。

例子：

```
teammates_count = 1
talk = chatty
treasure_slip = off
```

### 什么时候 mod 不加队友

只有**新开的标准单人局**（角色选择界面单人开局）才加。每日挑战、自定义模式、Dread、Blitz、真人联机大厅都不加，日志里会写一行 `skip: …` 说明原因。读档不会再加人。

### 只有一个队友时

- 台词：需要后担开口的台词（包括“另一个”接话）不说；一来一回的台词，前担说完第一句，后担那句省掉。目前 `tactic_kill`、`defeat` 只有后担开头的台词，所以只有一个队友时这两处不说话。
- 宝箱“手滑”属于后担，不会发生。
- 画面：担架阵型要三个人才排，只有一个队友时保持原版站位；有人倒下躺担架不受影响。

## visuals.txt（画面）

位置：游戏目录 `mods\StretcherSpire\visuals.txt`（安装时自带一份，里面有中文注释）。
文件一改就生效：每场战斗开始、每回合开始时检查；站位类改动最稳妥是下一场战斗看。删掉某行就恢复默认值。

坐标单位是像素：x 越大越靠右（朝敌人），y 越大越靠下。角度单位是度，正数顺时针。

### 开关

| 名字 | 默认 | 作用 |
|---|---|---|
| `formation` | on | 担架阵型：老大躺担架，前担在前、后担在后抬着。off：原版站位 |
| `fallen_stretcher` | on | 有人倒下（队友或老大）就躺上担架，复活后撤掉 |
| `boss_lie` | on | 阵型里老大躺平。off：老大站在担架上 |
| `bearers_full_color` | on | 抬担架的两人不变暗（原版后排会变灰） |
| `front_pole_over_body` | on | 靠近镜头的那根杆子画在身体前面 |

### 阵型站位

| 名字 | 默认 | 作用 |
|---|---|---|
| `bearer_distance` | 0 | 老大到前担/后担的距离，0 = 按人物大小自动算 |
| `bearer_gap` | 0 | 在自动距离上再加多少（负数靠拢） |
| `formation_offset_x` | 0 | 整个担架队左右平移 |
| `formation_offset_y` | 0 | 整个担架队上下平移 |
| `left_margin` | 40 | 后担离屏幕左边至少留多少；放不下就往右挪，还不行就不排阵型 |

### 阵型里的老大

| 名字 | 默认 | 作用 |
|---|---|---|
| `boss_rotation` | -90 | 躺下的角度（-90 头朝后，90 头朝前） |
| `boss_offset_x` | 0 | 老大左右微调 |
| `boss_offset_y` | 0 | 老大上下微调 |
| `boss_lift` | 40 | 身体中心高出担架多少 |
| `carry_height` | 110 | 抬着的担架离地多高 |

### 倒下的人

| 名字 | 默认 | 作用 |
|---|---|---|
| `fallen_rotation` | 0 | 倒地姿势再转多少度 |
| `fallen_offset_x` | 0 | 左右微调 |
| `fallen_offset_y` | 0 | 上下微调 |
| `fallen_lift` | 0 | 身体再抬高多少 |
| `ground_height` | 16 | 地上的担架离地多高 |
| `fallen_delay` | 0.4 | 死亡动画放完后过几秒出现担架 |

### 担架样子

| 名字 | 默认 | 作用 |
|---|---|---|
| `cloth_length` | 0 | 帆布长度，0 = 按人物大小自动 |
| `cloth_depth` | 26 | 两根杆子上下错开多少（假透视） |
| `pole_width` | 8 | 杆子粗细 |
| `pole_extra` | 34 | 杆子比帆布（地上）或抬杆人中心（抬着）多伸出多少 |
| `stretcher_offset_x` | 0 | 担架左右微调 |
| `stretcher_offset_y` | 0 | 担架上下微调 |
| `stretcher_scale` | 1 | 担架缩放 |
| `shadow_height` | 16 | 地上影子的厚度 |

### 颜色

写 `#rrggbb` 或 `#rrggbbaa`（最后两位是透明度）。

| 名字 | 默认 | 作用 |
|---|---|---|
| `pole_color` | #6b4a2b | 杆子 |
| `pole_end_color` | #4d331f | 杆子两头 |
| `cloth_color` | #8c8066 | 帆布 |
| `cloth_edge_color` | #524738 | 帆布边 |
| `shadow_color` | #00000059 | 影子 |

### 营火（休息处）

低机位画面（[campfire-storyboard.md](campfire-storyboard.md) 的 C 版）。坐标是屏幕像素（1920×1080）；“担架单位”跟着 `campfire_scale` 缩放。

| 名字 | 默认 | 作用 |
|---|---|---|
| `campfire` | on | 担架队营火：两个小弟坐左下、右下，老大在火堆后面的担架上盖被子睡觉。off：原版火堆 |
| `campfire_drool` / `campfire_zzz` / `campfire_bucket` | on | 口水、Zzz、口水桶 |
| `campfire_shadows` | on | 人影被火光投到洞壁上（往上的长影） |
| `campfire_glow` | on | 火堆的暖光 |
| `campfire_darken` | 0.6 | 背景四周压暗多少（0 = 不压暗） |
| `campfire_fire_x` / `campfire_fire_y` | 0 / 850 | 火堆位置；x 为 0 时取四个座位的中间 |
| `campfire_scale` | 0.9 | 担架、被子、枕头、桶的大小 |
| `campfire_offset_x` / `campfire_offset_y` | 0 / -160 | 担架（中间的地面）相对火堆的位置；负数往上、往后 |
| `campfire_body_scale` | 0.75 | 老大身体大小 |
| `campfire_body_x` / `campfire_body_y` | -20 / 10 | 老大身体相对帆布的位置（担架单位） |
| `campfire_body_rotation` | 0 | 倒地姿势再转多少度 |
| `campfire_body_flip` | off | 身体左右翻转 |
| `campfire_head_x` / `campfire_head_y` | -235 / -18 | 头的位置：Zzz、口水从这里出来，桶在它正下方（担架单位） |
| `campfire_blanket_x` / `campfire_blanket_y` | 20 / 0 | 被子位置微调 |
| `campfire_boss_ui_x` / `campfire_boss_ui_y` | 40 / 60 | 老大的点击区和想法气泡相对头的位置 |
| `campfire_mate_scale` | 1.6 | 两个小弟放大多少倍 |
| `campfire_mate_dx` | 430 | 小弟离火堆左右多远 |
| `campfire_mate_y` | 1010 | 小弟脚下那条线 |
| `campfire_mate_flip` | off | 小弟背对火堆了就改成 on |
| `campfire_shadow_alpha` | 0.55 | 长影多黑 |
| `campfire_glow_radius` | 260 | 火光范围 |
| `campfire_tint` | #fff0db | 担架这一组的火光色调 |
| `campfire_mate_tint` | #e0c4a8 | 小弟的火光色调（压暗一点才融进夜色） |
| `campfire_out_tint` | #8c99bf | 火灭后的冷色调 |
| `campfire_glow_color` | #ff994059 | 火光颜色 |
| `drool_color` | #b3dbede6 | 口水颜色 |
| `zzz_color` | #ebe0cc | Zzz 颜色 |

## banter.txt（台词表）

在游戏目录 `mods\StretcherSpire\banter.txt`，格式写在文件开头。改完重开游戏生效。
