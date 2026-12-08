# 蕾忍2 建筑师黑屏修复

修复 **蕾忍2（LexNinja2）** 与 **GensokyoSpire（幻想乡尖塔）** 一起使用时，打完第 4 层「心像迷宫」BOSS、进入建筑师之前卡在全黑画面无法继续的问题。

- 游戏版本：0.114.0（构建与验证版本）
- 相关模组：LexNinja2 v3.1.2、GensokyoSpire v0.9.1
- 类型：Harmony 运行时补丁，不修改蕾忍2、GensokyoSpire 或任何其它模组的文件

## 现象

打完第 4 层 BOSS（本局为 `GENSOKYOSPIRE-KOISHI_BOSS`）后点击「前进」，画面淡出到全黑后不再恢复，只能结束进程。读档重进、再点一次「前进」仍会黑屏，100% 复现。

## 原因

不是游戏本体或存档损坏，而是蕾忍2 的 `HolySingleton.AfterDamageGiven` 在非战斗状态下空引用。

这个方法第一行无条件读取 `CurrentCombatState.Players[0]`，但 `CurrentCombatState` 只在战斗中才有值（游戏源码注释：*Only set when we are in combat*）。只要非战斗状态下的扣血 / 扣最大生命走到这个钩子，就会抛 `NullReferenceException`。

第 4 层心像迷宫打完后，换幕直接进入建筑师事件房。建筑师是 `EventLayoutType.Combat` 的事件，内部战斗状态已经生成，但 `CurrentCombatState` 仍为 null；本局是每日挑战，带 `Terminal` 词条，它会在进入房间时扣 1 点最大生命，正好派发了伤害钩子：

```text
RunManager.EnterNextAct()
 ├─ FadeOut()                     ← 画面变黑
 ├─ ClearScreens()               ← 旧房间 UI 清空
 ├─ EnterRoom(建筑师事件房)
 │    └─ Terminal.AfterRoomEntered() → LoseMaxHp → Hook.AfterDamageGiven
 │         └─ LexNinja2 HolySingleton.AfterDamageGiven → NullReferenceException
 └─ FadeIn()                     ← 永远执行不到
```

异常打断了换幕协程，`FadeIn()` 永远等不到，所以画面永久停在黑幕上。

> 只有非战斗扣血真的发生时才会走到这条路。普通对局里没有这类词条或效果就不会触发；但如果日志里出现同一条 `NullReferenceException`，本补丁同样能兜住。

## 这个补丁做了什么

给 `HolySingleton.AfterDamageGiven` 挂一个 Harmony **finalizer**：

- 只吞掉该方法抛出的 `NullReferenceException`，其它异常原样抛出；
- 被吞掉时返回 `Task.CompletedTask`。该场景下原实现本来也会直接 `return Task.CompletedTask`，所以不改变任何正常逻辑；
- 正常战斗（伤害来自打出的卡牌）时该方法不会抛异常，finalizer 原样放行，原有战斗效果和音效不变；
- 通过反射定位目标类型和方法，不依赖蕾忍2 的编译期引用，也不修改创意工坊里的任何文件；
- 蕾忍2 以后自己修好判空后，本补丁会变成空操作（finalizer 不再触发），可以安全删除。

## 安装

1. 需要《杀戮尖塔 2》0.114.0，并已安装、启用 LexNinja2。
2. 把整个 `LexNinja2HolyHotfix` 文件夹放到：

   ```text
   <游戏目录>\mods\LexNinja2HolyHotfix\
       LexNinja2HolyHotfix.json
       LexNinja2HolyHotfix.dll
   ```

3. 启动游戏，在模组列表中启用「蕾忍2 建筑师黑屏修复」。

卸载：删除该文件夹即可。本模组没有硬依赖，不装 GensokyoSpire 也能加载；但没有第 4 层心像迷宫时不会遇到这个黑屏。

## 验证

用出问题的那份存档实测：主菜单「继续游戏」→ 点「前进」→ 建筑师事件正常打开，不再黑屏。日志关键行：

```text
[WARN] [LexNinja2HolyHotfix] 已拦截 LexNinja2 HolySingleton.AfterDamageGiven 的空引用（…）。换幕流程继续。
[INFO] [DanmakuSpire] [EventPatches] 事件房已打开：THE_ARCHITECT
```

进入事件时最大生命从 146 变成 145，正好是 `Terminal` 词条扣的 1 点，说明触发崩溃的那段流程确实执行了，只是异常被兜住。

## 构建

需要 .NET 9 SDK 和游戏目录：

```powershell
dotnet build LexNinja2HolyHotfix.csproj -c Release -p:Sts2Dir="<游戏目录>"
```

产物：`bin\Release\net9.0\LexNinja2HolyHotfix.dll`。Release 页和创意工坊提供的是 0.114.0 实机验证过的构建。

## 已知限制

- 只兜住这一个方法的空引用。蕾忍2 如果改了方法名或签名，本模组会在日志里报错并停止适配，不会崩游戏。
- 只在该方法**抛出异常**时生效；如果蕾忍2 未来改成不抛异常但行为不同，本补丁不会介入。
- 不修复其它模组的同类问题，也不改变其它换幕行为。
- 只在单人模式实测，多人联机未做双客户端验证。

## 源码与反馈

- GitHub：https://github.com/Ryukosama/LexNinja2HolyHotfix
- 创意工坊：https://steamcommunity.com/sharedfiles/filedetails/?id=3852742042
- 遇到问题请在 GitHub Issues 或创意工坊留言，并附上 `godot.log` 里相关的报错行。
