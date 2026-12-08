# 发布到 Steam 创意工坊

## 怎么上传（v0.114.0 查到的）

- 游戏里**没有**上传按钮，只会读已订阅的物品。上传用 Mega Crit 官方的命令行工具 **sts2-mod-uploader**：<https://github.com/megacrit/sts2-mod-uploader>（Releases 里下 `ModUploader-win-x64.zip`，v0.2.0）。v0.107.1 的官方公告里给的就是它。工具启动时初始化 Steam API，所以 Steam 要开着并登录。
- 工具认一个“工作区”文件夹：
  - `content\`：上传的就是这个文件夹里的东西，也就是 mod 文件夹本身（`StretcherSpire.json`、DLL、网络……直接放在 `content\` 下面）。
  - `workshop.json`：`title`、`description`、`visibility`（`private` / `public` / `unlisted` / `friends_only`）、`changeNote`、`tags`、`dependencies`、`contentDescriptors`；写 `null` 或删掉某项 = 上传时不改它。
  - `image.png`：预览图，**必须小于 1 MB**。可选 `previews\` 放更多图，也是每张小于 1 MB。
  - `mod_id.txt`：第一次上传后工具写在工作区里，之后再上传就是更新同一个物品。**丢了它，下次上传就会新建一个物品。**
- 第一次往 Steam 创意工坊上传的账号，要先在网页上接受创意工坊协议（<https://steamcommunity.com/sharedfiles/workshoplegalagreement>），否则物品设不成可见。工具会在日志里提醒。
- 游戏怎么读：订阅的物品在 `steamapps\workshop\content\2868840\<物品 ID>\`，游戏往下递归找 `<id>.json` 清单，按清单里的 `has_dll` 加载 DLL。我们的 DLL 按自己所在文件夹找网络、`banter.txt`、`visuals.txt`，所以放在哪都一样。
- 大小：官方工具只写了图片的 1 MB 限制，没写内容大小上限。我们 234.5 MB，没试过，第一次用 `private` 上传就是在试。
- 同一个 id 本地 `mods\` 和工坊都有时，游戏只加载版本号高的；一样高就用本地的（工坊那份被关掉）。

## 发布前的检查

```powershell
powershell -ExecutionPolicy Bypass -File scripts\install_mod.ps1 -GameDir "D:\Games\Steam\steamapps\common\Slay the Spire 2"
```

```powershell
powershell -ExecutionPolicy Bypass -File scripts\package_workshop.ps1 -GameDir "D:\Games\Steam\steamapps\common\Slay the Spire 2"
```

`package_workshop.ps1` 从装好的 mod 文件夹复制到 `out\workshop\StretcherSpire\content\`，然后：

- 只允许白名单里的文件（DLL、清单、台词、画面设置、四张火堆图、六个网络、AlphaDefect 的词表、ONNX Runtime、三份许可声明）。多一个文件（`.pdb`、`.pck`、`sts2.dll`、`0Harmony`、`GodotSharp`、`.lib`、`deps.json`……）就报错停下；缺必需的也停下。
- 清单 id 必须是 `StretcherSpire`；清单、csproj、DLL 三处版本号必须一样（不一样说明装的不是这份代码的新构建）。清单里还有 “spike” 字样会警告。
- 复制预览图 `docs\art\workshop-preview.png` 为 `image.png`，检查小于 1 MB。
- `workshop.json` 只在第一次创建（`private`），以后不覆盖；`mod_id.txt` 从不碰。
- 打印每个文件的大小和总大小。

`out\` 不进 git。**`mod_id.txt` 里的物品 ID 第一次上传后抄到本文件最下面**，免得哪天 `out\` 被清掉。

## 今晚的顺序

1. 批文案：`docs/workshop-text.md`（标题、中英文描述、预览图上那句话），还有游戏里显示的 `StretcherSpire.json` 的 `name` / `description`（现在还写着 spike）。
2. 等另一边改完台词、升好版本号、提交。
3. 干净构建并装进游戏（上面第一条命令），开一局标准单人局，确认队友在、会说话、能打完第一场。
4. 运行 `package_workshop.ps1`，看清单：24 个文件左右、约 235 MB、没有报错。
5. 下载 ModUploader（官方链接见上），`out\workshop\StretcherSpire\workshop.json` 的 `description` **只放一句话**（例如“两个 AI 小弟抬着你爬塔。”）。完整描述别往 JSON 里贴：里面的引号和反斜杠会把 JSON 弄坏，到第 8 步在网页上贴。`visibility` 保持 `private`。
6. 上传：

   ```powershell
   .\ModUploader.exe upload -w "D:\Projects\AlphaLegacyDefect\out\workshop\StretcherSpire"
   ```

   出错看工具旁边的 `mod-uploader.log`。
7. 删掉本地那份：`scripts\install_mod.ps1 -GameDir "..." -Uninstall`。然后在 Steam 里订阅自己的物品，重开游戏，再开一局确认能跑（看 `spike.log` 开头的 `loaded` 一行）。
8. 在 Steam 网页上编辑物品：把批过的中文描述（BBCode）贴进描述框；英文那份用网页上的语言切换另存为英文描述（Steam 按玩家语言显示），不想分开就把中英文贴在同一个描述里。选标签，看预览图。然后把 `workshop.json` 里 `title`、`description` 改成 `null`，以后上传不会覆盖网页上的。
9. 老大推送 GitHub：描述里让人去 GitHub 看说明和源码，`docs/install.md` 这些要先推上去。没接受过创意工坊协议的话先接受（见上）。
10. 把可见性改成**公开**（网页上改，或者 `workshop.json` 里 `visibility` 改成 `public` 再上传一次）。
11. 把物品 ID 抄到下面；`docs/roadmap.md` 第 5 节“上创意工坊”打勾。

## 以后更新

改完 → 升版本号 → `install_mod.ps1` → `package_workshop.ps1` → 在 `workshop.json` 写 `changeNote` → 同一条 upload 命令。工具按 `mod_id.txt` 更新原物品。

## 物品 ID

3852942700（2026-12-08 第一次上传，0.1.0，先设私密）：https://steamcommunity.com/sharedfiles/filedetails/?id=3852942700
