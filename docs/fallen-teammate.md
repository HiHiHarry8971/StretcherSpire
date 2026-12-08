# 队友（或老大）阵亡时游戏怎么处理

游戏 v0.114.0 多人模式，读反编译代码得出，没在游戏里验证。这里只记事实，不含新台词。

## 一句话

阵亡就是 HP 归零：尸体躺在原地（血条收起），本场战斗不能再行动、不会被打，也不能被队友复活；只要还有一人活着，战斗继续，打赢后死者以 **1 HP** 复活，之后一切照常；全员阵亡才算失败。


路径均相对 `.local/`，源码目录 `decomp/full/`。下文简写 `full/` = `decomp/full/`。

## 0. 基本定义
- `Creature.IsAlive => CurrentHp > 0`，`IsDead => !IsAlive`（`full/MegaCrit.Sts2.Core.Entities.Creatures/Creature.cs` 约 206-208 行）。阵亡就是 HP=0，没有单独的 Downed/Ghost 状态（搜索未见此类状态）。
- `RunState.IsGameOver` = `Players.Count > 0 && Players.All(p => p.Creature.IsDead)`（`full/MegaCrit.Sts2.Core.Runs/RunState.cs` 约 193 行）。

## 1. 战斗中
### 死亡流程
`CreatureCmd.KillWithoutCheckingWinCondition`（`full/MegaCrit.Sts2.Core.Commands/CreatureCmd.cs` 约 712-809 行）:
- 先执行 `Hook.BeforeDeath`、`Hook.ShouldDie`（死亡预防，例如 Fairy in a Bottle 一类）；未被阻止时调用 `creature.InvokeDiedEvent()`。
- 节点：`NCreature.StartDeathAnim(shouldRemoveFromCombat && creature.IsMonster)`。对玩家来说 `shouldRemove` 恒为 false，且 `RemoveCreatureNode` 只对怪物调用，所以**玩家尸体节点留在场上**，播放 Spine "Dead" 动画并停在最后一帧，不会淡出也不会移除。
  - `NCreature.StartDeathAnim`（`full/MegaCrit.Sts2.Core.Nodes.Combat/NCreature.cs` 约 1021 行）依次调用 `DisableInteractionForDeath()`（不可交互/不可被选为目标），播放 `SfxCmd.PlayDeath(Player)` 和 `Visuals.RemoveFormVfx()`，然后触发 "Dead"。
  - `NCreature.AnimDie`（约 1114 行）里的 `_stateDisplay.AnimateOutSimple()` 会**隐藏头顶血条/状态栏**；非单机（真·多人）时还会 `OrbManager.ClearOrbs()`。
  - 重新载入节点时，若 `Entity.IsDead`，直接跳到 "Dead" 动画末帧并调用 `DisableInteractionForDeath`（约 581-591 行）。
- 玩家专属处理（CreatureCmd.cs 约 778-794 行）：清空 `OrbQueue`；Osty 存活时连带杀死；`player.DeactivateHooks()`（遗物/能力不再响应钩子）；`CombatManager.HandlePlayerDeath`。
- 死者的能力由 `creature.RemoveAllPowersAfterDeath()` 全部移除。
- `CombatManager.HandlePlayerDeath`（`full/MegaCrit.Sts2.Core.Combat/CombatManager.cs` 约 1301 行）仅在还有队友存活时执行：`RemoveDeadPlayerCardsFromCombat` 把手牌、抽牌堆、弃牌堆、消耗堆、打出堆的牌全部移出战斗（如果正在结算卡牌或药水效果，就推迟到 `EndCardOrPotionEffect` 再移除）；`PlayerCmd.SetEnergy(0)` 和 `SetStars(0)` 把能量和星数清零。

### 回合与行动
- `CreatureCmd.Kill`（约 690-704 行）：死亡发生在玩家方回合时，对死者调用 `PlayerCmd.EndTurn(player, canBackOut:false)`，即自动结束回合且不能撤回。
- 回合开始（CombatManager.cs 约 824-835 行）：死者被 `SetReadyToEndTurn(player, canBackOut:false)` 直接标记为已准备结束回合；`SetupPlayerTurn`（约 904 行）、`RunAutoPrePlayPhase`（约 845 行）、`FlushPlayerHand`（约 1897 行）遇到死者都直接 return。因此死者**不抽牌、不回能量、不能出牌**。
- `AllPlayersReadyToEndTurn` 统计的是 `PlayersReadyToEndTurn.Count == Players.Count`。死者没有被排除在计数之外，而是被自动计为已准备，所以不会拖住全队。
- `CanUnEndTurn`（约 1036 行）：死者不能撤回结束回合。
- `CardModel.OnPlay` 流程中 `Owner.Creature.IsDead` 时提前 return（`full/MegaCrit.Sts2.Core.Models/CardModel.cs` 约 2050 及 2103-2135 行）。
- 药水：`NPotionPopup`（`full/MegaCrit.Sts2.Core.Nodes.Potions/NPotionPopup.cs` 212、470 行）在拥有者死亡时禁用"使用"和"丢弃"按钮；`PotionModel` 约 346 行也有拥有者死亡判断。
- `CardSelectCmd.FromCombatPile` 等（`full/MegaCrit.Sts2.Core.Commands/CardSelectCmd.cs` 277/531/592/659 行）：死者选牌时直接返回空。
- `NEndTurnButton.PlayerCanTakeAction`（`full/MegaCrit.Sts2.Core.Nodes.Combat/NEndTurnButton.cs` 约 443 行）对死者返回 false。

### 目标选择
- 怪物行动的目标是 `combatState.PlayerCreatures`，包括死者（`MonsterModel.cs` 约 449 行）。但 `AttackCommand` 每一击都会重新过滤 `GetPossibleTargets().Where(c => c.IsAlive)`（`full/MegaCrit.Sts2.Core.Commands.Builders/AttackCommand.cs` 约 600 行），所以**敌人攻击不会打到死者**，随机目标也只在存活者中挑选。
- 玩家方的选目标同样排除死者：`CardModel.IsValidTarget` 中 `!target.IsAlive` 返回 false（约 1934 行）；`NTargetManager`（513-525 行）排除死者；`NCardPlay` 第 373 行、`NPotionHolder` 第 492 行只考虑存活玩家。
- 目标类型为 `AnyAlly` 的卡，在存活玩家 ≤1 时不可打出，原因为 `UnplayableReason.NoLivingAllies`（CardModel.cs 约 1904 行）。

### 多人 UI
- 玩家面板 `NMultiplayerPlayerState`（`full/MegaCrit.Sts2.Core.Nodes.Multiplayer/NMultiplayerPlayerState.cs`）订阅 `Creature.Died` 事件，回调 `OnCreatureChanged` 只执行 `RefreshValues()`，也就是血条刷新到 0。**没有找到专门的死亡灰化或骷髅图标代码**（未确认 .tscn 场景或 NHealthBar 内部是否另有表现）。
- `FlavorSynchronizer`（`full/MegaCrit.Sts2.Core.Multiplayer.Game/FlavorSynchronizer.cs` 约 94 行）会同步 "dead"/"alive" 文本（用途未细查）。

### 战斗中复活
- **没有队友复活机制**：卡牌和药水都不能以死者为目标（见上）。搜索 Revive/Resurrect 只找到 `MockRevivePower`（测试用 mock）和 Osty 的复活（`OstyCmd`）。
- 底层支持：`Creature.HealInternal` 在由死转生时调用 `Player.ActivateHooks()` 并触发 `Revived` 事件（Creature.cs 约 494-503 行）；`CreatureCmd.Heal` 和 `SetCurrentHp` 在战斗中由死转生时调用 `NCreature.StartReviveAnim()`。玩家没有 "Revive" Spine trigger 时走 `AnimTempRevive`：透明度淡出，切到 Idle，再淡入。之后血条重新显示，交互恢复。`NCreatureStateDisplay` 和 `NPower` 也订阅了 `Revived`。

## 2. 战斗结束后
- 只有胜利路径会复活死者：`CombatManager.EndCombatInternal`（CombatManager.cs 约 1380-1409 行）对每个玩家调用 `Player.ReviveBeforeCombatEnd()`，执行时机在 `Hook.AfterCombatEnd` 之前。
- `Player.ReviveBeforeCombatEnd`（`full/MegaCrit.Sts2.Core.Entities.Players/Player.cs` 约 832 行）：`if (Creature.IsDead) await CreatureCmd.Heal(Creature, 1m);`，**复活后为 1 HP**（固定值，0+1）。注释说明必须在战斗结束前复活，否则死者的遗物不在 HookBus 上，AfterCombatEnd 时重置不了状态（例如 Centennial Puzzle、Captain's Wheel）。
- 复活后会走 Heal 的动画（StartReviveAnim），同时 `ActivateHooks` 重新挂上遗物和能力钩子。

## 3. 战斗外 / 后续节点
- 战斗胜利后死者已回到 1 HP，此后在地图、休息点、商店、事件、奖励中都按正常存活玩家处理。地图投票、休息点里**未找到任何 IsDead 分支**。
- 战斗外不能真正死亡：`KillWithoutCheckingWinCondition` 中，若不在战斗、多人且非 force，会记录 Error 日志并 `Heal(creature, 1)` 后返回（CreatureCmd.cs 约 719-724 行）。也就是说，多人模式下战斗外的致死效果只会让玩家停在 1 HP（日志称此情况 "should not occur"）。
- 防御性分支（正常流程下应该不会触发）：
  - `RewardsSet.Offer`（`full/MegaCrit.Sts2.Core.Rewards/RewardsSet.cs` 约 156 行）：死者直接 return，不发奖励。
  - `EventModel`（约 251 行）：死者进入事件时直接结束，显示 `GENERIC.youAreDead.description`，并记录 Error "should not appear"。
  - 商店：`NStandardMerchantRoom` 和 `NBlitzMerchantRoom` 的 `_Ready` 设置 `NMerchantButton.IsLocalPlayerDead`。死者点击商人时不会打开商店，而是播放 `MerchantDialogueSet.PlayerDeadLines` 台词（`full/MegaCrit.Sts2.Core.Nodes.Rooms/NMerchantButton.cs` 约 169-189 行）。`NFakeMerchant` 中同理。实际在什么情况下触发未确认。
  - `NOrbManager.OnCombatSetup`：只有存活玩家才生成充能球槽位。

## 4. 失败条件
- `CreatureCmd.Kill`（约 670-687 行）：**只有当所有玩家都死亡时**（`runState.Players.All(p => p.Creature.IsDead)`）才会调用 `CombatManager.LoseCombat()`（设置 PendingLoss，由 `ProcessPendingLoss` 结束战斗）。随后停止音乐、播放 game_over 音效，并执行 `RunManager.OnEnded(isVictory:false)` 和 `NRun.ShowGameOverScreen`。
- 只要还有一名玩家存活，战斗就继续。该玩家独自打完后，死者在 `EndCombatInternal` 中以 1 HP 复活，跑团继续。
- 战斗胜利条件 `IsCombatEnding` 只看敌方（不存在存活的主敌人即胜利），与死亡玩家数量无关。
- `HandlePlayerDeath` 和 `RemoveDeadPlayerCardsFromCombat` 在全员死亡时什么都不做（直接走失败流程）。
- 单人模式：唯一玩家死亡即为全员死亡，直接失败。

## 未确认项
- 多人玩家面板（NMultiplayerPlayerState / NHealthBar）以及顶栏在死亡时是否有额外视觉表现（例如灰化），C# 中未找到，可能在 .tscn 或 NHealthBar 内部。
- `SetReadyToBeginEnemyTurn` 要求 `PlayersReadyToBeginEnemyTurn.Count == Players.Count`，死者如何发送 ReadyToBeginEnemyTurnAction 未细查（推测由 EndTurn 自动流程代发）。
