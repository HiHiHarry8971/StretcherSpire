# 担架尖塔：安装说明

只支持 Windows，游戏版本 v0.114.0。下载约 235 MB。

## 装上

1. 在 Steam 创意工坊打开“担架尖塔 Stretcher Spire”，点**订阅**。Steam 会自己下载，以后有更新也自动下。最好在游戏关着的时候订阅：游戏运行中下好的 mod 要重开游戏才会加载。
2. 开游戏。从没用过 mod 的话，游戏会先弹一个 mod 提示，同意后**重开游戏**，mod 才会加载。
3. 在 **设置 → 模组（Mods）** 里确认“担架尖塔”是开着的。在这里开关 mod 都要重开游戏。
4. 新开一局**标准单人局**，就会多出两个队友。每日挑战、自定义模式、真人联机不加；读档也不加。

开了 mod 以后，游戏用另一套存档（`modded`），第一次会把原版存档复制过去，原版存档不受影响。

**手动装过的人**：如果游戏目录里有 `mods\StretcherSpire\`（用 `scripts\install_mod.ps1` 装的），先删掉它。两份都在时，游戏只加载版本号高的那份，一样高就用本地那份，容易搞不清跑的是哪个。

## 设置文件在哪

| 文件 | 位置 | 说明 |
|---|---|---|
| `switches.txt` | `%APPDATA%\SlayTheSpire2\StretcherSpire\switches.txt` | 玩法开关。默认没有这个文件，自己新建。改完重开游戏。所有开关见 [settings.md](settings.md) |
| `visuals.txt` | mod 文件夹里：`<Steam 库>\steamapps\workshop\content\2868840\<物品 ID>\visuals.txt` | 担架画面的位置、开关。改了下一场战斗生效。**mod 每次更新都会覆盖它**，改过的话自己留一份 |
| `spike.log` | `%APPDATA%\SlayTheSpire2\StretcherSpire\spike.log` | 日志。报 bug 时请附上 |

`%APPDATA%` 可以直接粘进资源管理器地址栏。`<物品 ID>` 是创意工坊网址里 `id=` 后面那串数字。

## 关掉

- **只关队友，保留 mod**：在 `switches.txt` 里写一行 `teammates = off`，重开游戏。之后新开的局就是普通单人局。
- **队友少说话**：`talk = quiet`，或者 `talk = off` 一句不说。
- **整个关掉**：在 **设置 → 模组（Mods）** 里把它关掉，重开游戏；或者在创意工坊取消订阅。
- **日志**：现在关不掉，每次启动往 `spike.log` 后面追加。嫌大可以随时删掉这个文件，下次启动会重新建。

没打完的担架局还留在存档里。关掉 mod 以后不要去读它（那一局有三名玩家，没有 mod 时会怎样没测过），先打完或放弃再关。
