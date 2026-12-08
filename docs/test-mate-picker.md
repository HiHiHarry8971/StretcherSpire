# 测试：选队友

1. 关掉游戏，`scripts/install_mod.ps1 -GameDir "D:\Games\Steam\steamapps\common\Slay the Spire 2"` 装好 mod，`switches.txt` 里不要写 `teammate_chars`。
2. 单人 → 选角色界面：右上角应该有两个小头像，下面写着“前担”“后担”和角色名。看位置是否挡住别的东西、字体是否正常。
3. 左键点头像：换下一个角色（只在已解锁、有网络的角色里转）；右键换上一个。
4. 换老大的角色：没点过的队友如果和老大同角色，会自动换掉；点过的不动。
5. 退出再进选角色界面：两个队友重新随机。
6. 开局：队友应该是界面上显示的角色。日志 `%APPDATA%\SlayTheSpire2\StretcherSpire\spike.log` 里有：
   - `teammate picker: rolled ...`（进界面时随机）、`teammate picker: 前担 -> ...`（点头像）
   - `teammate characters: X, Y (character select, 老大 plays Z)`
7. 多人大厅（主持/加入）里不应该出现头像；每日挑战、自定义局不加队友（和以前一样）。
8. `switches.txt` 写 `teammate_chars = silent` 后重开游戏：界面不显示头像，开局两个队友都是静默猎手，日志写 `(teammate_chars)`。
9. 出错时日志会有 `teammate picker: ... failed`，这时开局照常，队友随机。
