# 六个角色的网络

队友现在按自己的角色用对应的 AlphaDefect 网络（战斗、奖励、火堆、宝箱、事件、商店都是）。六个网络都接上了，都检查通过。

## 结果

无头引擎、纯 C#（和 mod 里同一条链：编码 → 补齐 → 整理输入 → ONNX → 取最高分），权重 fp16，R1 种子前 100 个，单人 A10。

| 角色 | 网络 | 观测格式 | 标准答案（3 局） | ONNX 选择和 PyTorch 相同 | 编码器逐字节相同 | 100 局通关 | 每个决策 | 模型大小 | 状态 |
|---|---|---|---|---|---|---|---|---|---|
| 储君 | `regent_student_e8` | 20 | 2,781 个决策 | 2,583/2,584 | 2,781/2,781 | **69** | 4.4 毫秒 | 38.3 MB | 已接入 |
| 静默猎手 | `silent_ema_v26428` | 23 | 2,930 | 2,719/2,722 | 2,930/2,930 | **69** | 5.6 毫秒 | 38.3 MB | 已接入 |
| 故障机器人 | `student_e_v165018` | 19 | 2,452 | 2,239/2,240 | 2,452/2,452 | **66** | 4.7 毫秒 | 38.3 MB | 已接入 |
| 亡灵契约师 | `necrobinder_raw_v25875` | 28 | 2,457 | 2,191/2,195 | 2,457/2,457 | **66** | 6.0 毫秒 | 38.6 MB | 已接入 |
| 铁甲战士 | `ironclad_ema_v24782` | 28 | 2,141 | 1,964/1,966 | 2,141/2,141 | **62** | 5.5 毫秒 | 38.7 MB | 已接入（之前就有，结果没变：改完以后重跑标准答案的 3 局，和以前一样 2 局每步相同、1 局在几乎打平处换了选择，胜负相同） |
| 愚者 | `fool_ema_v24181` | 27 | 1,795 | 1,600/1,601 | 1,795/1,795 | **23** | 6.3 毫秒 | 38.6 MB | 已接入，但很弱 |

- “ONNX 选择和 PyTorch 相同”数的是有两个以上选项的决策，用 fp16 权重的模型、C# 整理输入（`dev/PolicyCheck`）；每个角色的 C# 输入和 PyTorch 看到的完全一样。不同的那几个都是几乎打平的局面。
- “编码器逐字节相同”：打了补丁的编码器（按当前行动的玩家编码）重放标准答案，每一帧都和原版一样（`dev/encoder_check.py`）。
- 100 局里没有一局卡住或出错。每个角色的前 3 局和标准答案胜负、步数都相同，中间换过选择的地方都是分数完全相同的等价选项（比如两张一样的牌）。
- 每个决策的时间是编码加网络，无头引擎里测的，5 个进程同时跑。
- 愚者：网络是 v0.113.1 上练的，v0.114.0 大改了愚者的牌，通关率从上游的 62% 掉到 23%。照样装上（多 39 MB），但自动选队友时排最后，基本不会被选到，主要给强制选愚者和老大是愚者时“流口水”用；不想要可以从安装脚本里去掉。

所有老网络都是在旧版本游戏上练的：载入时新卡牌、新遗物的嵌入清零，内容先验按特征名对齐（上游 `load_net` 的做法）。

## 故障机器人和储君：两个版本选哪个

同 100 个种子、同样的设置，用 Python 贪心对打：

| 角色 | 版本 | 通关 | 只有它赢的种子 |
|---|---|---|---|
| 故障机器人 | `student_e_v165018`（蒸馏学生） | 66 | 13 |
| 故障机器人 | `defect_main_v165018`（蒸馏前的主线） | 69 | 16 |
| 储君 | `regent_student_e8`（蒸馏学生） | 69 | 15 |
| 储君 | `regent_ema_v54603`（蒸馏前的 EMA） | 67 | 13 |

两组的差别都在随机波动之内（各自只有十几个种子输赢不同，差 2–3 个）。

- 储君选 `regent_student_e8`：多赢 2 局，也是上游说的最好的储君网络。
- 故障机器人选 `student_e_v165018`，**和测出来的排名相反**：主线版多赢 3 局，但统计上分不出来；主线版用了“局外帧扩展注意力”（`macro_attend`），C# 的输入整理和导出补丁都不支持，要再移植一套。为了分不出来的 3 局不值得。上游也说蒸馏学生是最好的单个网络。主线版没有导出、也没在 C# 里跑过；以后想换，要先移植 `macro_attend`。

## 队友选哪个角色

队友固定两个（前担、后担）。

- 默认**随机**：从装了网络、**已经解锁**的角色里随机挑，两人尽量不同，尽量不和老大同角色。
- 选角色界面右上角有前担、后担两个小头像：左键换下一个角色，右键换上一个，开局就用显示的这两个。每次进选角色界面重新随机；老大换角色时，没手动点过的队友如果撞角色会自动换一个。
- `switches.txt` 里的 `teammate_chars`（见 [settings.md](settings.md)）写角色 ID 就强制用它们（不管解没解锁），这时界面上不显示头像。比如 `teammate_chars = ironclad` 回到以前的两个铁甲战士。
- 什么网络都没有时退回铁甲战士。没有网络的角色按简单规则出牌。

“本老大要流口水”现在老大是这六个角色中任何一个都能用。

注意：这些通关率都是**单人**测的。队友角色换成别的角色以后还没进游戏实测。

## 安装大小

`scripts\install_mod.ps1` 装全部六个模型（fp16 权重，每个约 38–39 MB，共 231 MB），加上 DLL、ONNX Runtime 和词表，mod 目录一共约 245 MB（按要装的文件算出来的，没有真的装进游戏）。缺哪个模型就跳过它并警告（那个角色的队友用简单规则），只有铁甲战士的必须有。

## 怎么重做

```powershell
$env:STS2_DOTNET = ".tools\dotnet\dotnet.exe"
.venv\Scripts\python.exe -I dev\golden_frames.py --ckpt upstream\AlphaDefect-Public\weights\files_v4\silent_ema_v26428.pt --character SILENT --extra '{"obs_format": 23, "loop_cut": true, "stall_turns": 20}' --runs 3 --out out\golden\silent
```

```powershell
.venv\Scripts\python.exe -I dev\export_onnx.py --ckpt upstream\AlphaDefect-Public\weights\files_v4\silent_ema_v26428.pt --golden out\golden\silent --out out\onnx\silent.onnx
```

```powershell
.venv\Scripts\python.exe -I dev\compress_onnx.py out\onnx\silent.onnx
```

```powershell
.venv\Scripts\python.exe -I dev\dump_golden.py out\golden\silent out\golden\silent.bin
```

```powershell
.tools\dotnet\dotnet.exe dev\PolicyCheck\bin\Release\net9.0\PolicyCheck.dll out\golden\silent.bin out\onnx\silent.fp16w.onnx
```

```powershell
.venv\Scripts\python.exe -I dev\encoder_check.py --dll upstream\AlphaDefect-Public\game-v0.114.0\engine\Sts2HeadlessP\bin\Release\net9.0\Sts2Headless.dll --golden out\golden\silent --character SILENT
```

```powershell
powershell -File dev\policy_run.ps1 -First 0 -Count 100 -NoBuild -Model out\onnx\silent.fp16w.onnx -Character SILENT -Format 23 -Out out\policy\silent_r1_100.jsonl
```

各角色的权重文件和格式：故障机器人 `files_v1\student_e_v165018.pt`、`DEFECT`、19；储君 `files_v2\regent_student_e8.pt`、`REGENT`、20；静默猎手 `files_v4\silent_ema_v26428.pt`、`SILENT`、23；愚者 `files_v5\fool_ema_v24181.pt`、`FOOL`、27；亡灵契约师 `files_v6\necrobinder_raw_v25875.pt`、`NECROBINDER`、28。

两个版本的强弱对比用 `dev\golden_frames.py --first 0 --runs 50 --results-only`（只记胜负，不存帧）。

同时开太多进程会把 16 GB 内存用光：每个导出约 2 GB，Python 对打和无头引擎各约 0.5–1 GB。
