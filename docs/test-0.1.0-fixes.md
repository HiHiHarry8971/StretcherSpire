# 0.1.0 修正：怎么复测

日志：`%APPDATA%\SlayTheSpire2\StretcherSpire\spike.log`，看最后一次 `---- loaded (spike 0.1.0) ----` 之后。

1. **战斗打法只记一幕**
   - 0. 启动后，日志里的 `patches applied:` 要有 `TreasureRoomRelicSynchronizer.GetPlayerVote`，并且没有 `init failed` 或 `FAILED`。
   - 第一次弹出打法问题时，旧的 `tactic.txt` 会被删掉（日志 `tactic: old tactic.txt deleted`）。`switches.txt` 写了 `tactic = first|kill|drool` 时不会删。
   - 第一幕第一场选“老大先请”并勾“以后都这么打”，本幕后面的战斗不再问（日志 `tactic: First (remembered for this act)`）。
   - 进第二幕的第一场会再问，标题是「老大，第二幕了，这仗怎么打？」；第三幕是「老大，最后一幕，这仗怎么打？」。日志写 `remembered answer dropped (new run or new act)`。
   - 结束或放弃这一局再开新局，第一场会再问。保存退出再继续也会再问一次。
   - `switches.txt` 写 `tactic = first`（或 `kill`、`drool`）：每场都不问，直接按它打。写 `tactic = ask`：每场都问，勾了也不记。
   - 标题在 `Tactics.cs` 的 `Titles` 里（提案，待老大批）。
2. **`route_unknown`（? 格）**：台词表里本来就是前担说「问号！老大的运气来了！」，后担接「上次的问号是个坑。」，日志里也是前担说的，说话的人没改。改的是频率：
   - 现在约 35% 的概率（talk=normal），每幕最多一次。
   - 保存退出再继续也算同一幕。上次一幕说了两次，就是因为中间重新载入过。
   - 复测：一幕里连选几个 ?，最多出一次。
3. **营火口水桶**：时间不变，还是营火后约 14 秒（常常已经到下一页）。
   - 本幕第 1 到 3 个营火不说，日志 `banter campfire_drool: rest site N of this act, silent before the 4th`。
   - 第 4 个起，后担说「老大的口水，接满第四桶了。」（数字跟着变；提案，待老大批）。
4. **同族（第一幕 Boss THE_KIN_BOSS）的专属台词**：这句是地图上选 Boss 格时后担说的「前面一个祭司，带一群伴舞。」。
   - 上次没出来，是因为 4 秒前后担刚说过口水桶，还在 8 秒冷却里，而且这句还要掷 45% 的概率。
   - 现在 `route_boss_*` 不掷概率、不等冷却，每幕一次。
   - 复测：选 Boss 格，日志 `banter route_boss: boss …` 后面紧跟一个气泡。
5. **宝箱**：开箱后，小弟的手不会先出现在遗物上。老大投票后，两个小弟才投、才显示。
   - 日志 `#2 treasure: votes …`。
   - 后担手滑、猜拳照旧。宝箱不会卡住：游戏自己的随机票还在，只是先不显示。
6. **`idle`（发呆约 25 秒，±20%）**：以前到点只掷一次 45%，没中或者小弟在冷却，这回合就不再说了。现在没中会再等 8 秒重掷，每回合最多 3 次，每场还是最多说一次。
   - 复测：老大的回合里放着不动 50 秒左右，应该能看到 `banter [idle]`。三次都没中时，日志写 `banter idle: 3 rolls this turn, no line`。
   - 注意：老大出牌、喝药水都会让发呆重新计时。
