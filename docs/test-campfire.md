# 测试：担架队营火（低机位 C 版）

**还没在游戏里跑过**，这次是 C 版第一次实测。设计稿见 [campfire-storyboard.md](campfire-storyboard.md)。

## 是什么
标准单人局（带两个 AI 队友），进休息处时：
- 背景四周压暗，只剩火堆一圈亮；火光把人影往上投到洞壁上（长影跟着火光轻轻抖）。
- **前担**（第一个队友）坐在左下，**后担**坐在右下：用的是游戏原版的休息坐姿，放大 1.6 倍、往下挪，脸朝火堆。
- **老大**在火堆后面：躺在 mod 自带的担架上（架在两个木箱上），身体是老大自己战斗形象**死亡动画的最后一帧**，上面盖着补丁被子，头下垫枕头；嘴边口水一滴滴掉进地上的木桶，头上飘 Z z Z。
- 担架、被子、枕头、桶是 mod 自己画的图（`assets/campfire_*.png`），**上面没有字**；没有新台词。
- 选「休息」后游戏会把火灭掉：火光没了，画面变冷色（蓝灰），老大照睡。
- 去掉了上一版的扇子。
- 失败时会自动恢复原版画面（日志里写原因）。

## 怎么测
1. 装 mod（`scripts/install_mod.ps1`，它现在也会复制 `assets` 文件夹），开一局标准单人，走到第一个休息处。
2. 截图看整体；四张选项卡、「继续」按钮能不能正常点，有没有被人或担架挡住。
3. 鼠标移到选项上：老大和小弟头上的想法气泡出现在哪、有没有挡住选项卡。
4. 选「休息」：火灭以后是不是变冷色、有没有哪块还亮着。
5. 另一个休息处试「敲牌」，看能不能正常选牌。
6. 想关掉：`visuals.txt` 里 `campfire = off`（下一个休息处生效）。

## 最没把握的几处（这次重点看）
- **老大的死亡最后一帧长什么样**：是平躺、趴着还是跪倒，被子能不能盖住。头的位置要靠 `campfire_body_x/y`、`campfire_head_x/y`、`campfire_body_rotation`、`campfire_body_flip` 对齐。
- **火堆的位置**：火的横坐标取四个座位的中间，纵坐标默认 850（从截图估的）。担架应该在火苗上方、不压着火。
- **小弟的朝向**：如果背对火堆，改 `campfire_mate_flip = on`。
- **小弟放大后会不会糊**、头上的气泡位置。
- **小弟会不会太亮、像贴上去的**：他们坐在画面最暗的角落，原版人物是满亮度的；默认用 `campfire_mate_tint = #e0c4a8` 压暗了一点，还亮就再调暗。
- 「继续」按钮在哪：它在火灭（选完）以后才出来。到时（约 1.5 秒后）会再检查一次，后担的点击区压到它就自动往左挪，日志写 `campfire [fire out]`。
- 火堆的横坐标是按四个座位的中间算的，预览图用的是截图里估的位置，两者不一定一致。

## 位置不对怎么调
`visuals.txt` 的「营火」一节（全部说明见 [settings.md](settings.md)），改完保存，下一个休息处生效：
- 担架整体：`campfire_offset_x/y`、`campfire_scale`
- 火堆位置：`campfire_fire_x/y`
- 老大身体：`campfire_body_scale`、`campfire_body_x/y`、`campfire_body_rotation`、`campfire_body_flip`
- 头（Zzz、口水、桶）：`campfire_head_x/y`；被子：`campfire_blanket_x/y`
- 小弟：`campfire_mate_scale`、`campfire_mate_dx`、`campfire_mate_y`、`campfire_mate_flip`
- 明暗：`campfire_darken`、`campfire_shadow_alpha`、`campfire_glow_radius`、各种 `_tint`

## 请发回来
1. 截图：刚进休息处、选项都显示着的画面。
2. 截图：鼠标停在一个选项上（气泡出来）。
3. 截图：休息之后（火灭了）的画面。
4. 截图：敲牌选牌界面（确认能点）。
5. 日志 `%APPDATA%\SlayTheSpire2\StretcherSpire\spike.log` 里所有 `campfire` 开头的行：
   - `campfire: scene built (C) ...`（或 `... failed ...` / `missing art ...`）
   - `campfire [built]`、`campfire [after 2s]`、`campfire [fire out]`：座位、选项卡、继续按钮、老大身体和两个小弟点击区的位置；压到 UI 会写 `OVER THE CARDS` / `OVER THE PROCEED BUTTON`
   - `campfire: background tree: ...`（背景里有哪些节点，用来找火堆）
