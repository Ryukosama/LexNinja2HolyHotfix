# 蕾忍2 × GensokyoSpire 非战斗扣血黑屏修复 / LexNinja2HolyHotfix

- 模组 ID：`LexNinja2HolyHotfix`
- 作者：Ryukosama
- 目标游戏版本：0.114.0
- 项目类型：原生 C# 模组（Harmony 运行时补丁，无 PCK）
- 当前阶段：v1.0.0，单人实机验证通过

## 目标

修复 LexNinja2（蕾忍2）与 GensokyoSpire（幻想乡尖塔）同时启用时，打完第 4 层「心像迷宫」BOSS、进入建筑师前永久黑屏的问题。

三者的关系（对外文案的核心结构）：

| 角色 | 来源 | 作用 |
|---|---|---|
| 崩点 | 蕾忍2 | 非战斗状态下被伤害钩子调用时读取 `CurrentCombatState`，空引用 |
| 场景 | GensokyoSpire 第 4 层心像迷宫 | 打完 BOSS 后换幕直接进入建筑师事件房，内部战斗状态已生成但 `CurrentCombatState` 仍为 null |
| 扳机 | 非战斗扣血（本局为每日挑战 `Terminal` 词条） | 进入建筑师时扣 1 点最大生命，派发 `Hook.AfterDamageGiven`，踩中蕾忍2 的空引用 |

触发链：

- `RunManager.EnterNextAct()` 在最后一幕执行 `FadeOut()` → `ClearScreens()` → `EnterRoom(new EventRoom(TheArchitect))` → `FadeIn()`。
- 建筑师是 `EventLayoutType.Combat` 事件，`EventRoom.EnterInternal` 会先 `GenerateInternalCombatStateIfNecessary()`，再 `Hook.AfterRoomEntered()`。
- 每日挑战词条 `Terminal.AfterRoomEntered` 在 `BaseRoom == room` 时对每名玩家 `CreatureCmd.LoseMaxHp(..., 1, null)`，`cardSource` 为 null。
- `CreatureCmd.Damage` 派发 `Hook.AfterDamageGiven`，进入 LexNinja2 的 `HolySingleton.AfterDamageGiven`。
- 该实现第一行 `CurrentCombatState.Players[0]`；非战斗时 `RunModel.CombatState` 为 null，抛 `NullReferenceException`。
- 异常打断换幕协程，`FadeIn()` 不再执行，画面停在黑屏。

## 已完成

- Harmony finalizer 补丁：只抑制 `HolySingleton.AfterDamageGiven` 的 `NullReferenceException`，返回 `Task.CompletedTask`。
- 反射定位目标（`AccessTools.TypeByName` + 参数个数兜底），不引用 LexNinja2 程序集。
- 支持本地 `mods` 先于创意工坊扫描的加载顺序：初始化时找不到 LexNinja2 就挂 `AppDomain.AssemblyLoad`，等其程序集加载后再补。
- 单人实机验证：出问题存档点「前进」后建筑师事件正常打开。
- GitHub 仓库与 v1.0.0 Release、Steam 创意工坊发布。

## 关键实现

| 文件 | 作用 |
|---|---|
| `LexNinja2HolyHotfix.cs` | 唯一源码：`HotfixEntry` 初始化、反射定位、finalizer |
| `LexNinja2HolyHotfix.json` | 模组清单；`has_pck: false`，`has_dll: true` |
| `LexNinja2HolyHotfix.csproj` | 构建工程；引用游戏目录下的 `sts2.dll`、`0Harmony.dll` |
| `README.md` | 面向玩家的说明 |
| `PROJECT.md` | 本文件：项目事实、证据与发布记录 |

补丁点：

- `LexNinja2.LexNinja2Code.Singleton.HolySingleton.AfterDamageGiven(PlayerChoiceContext, Creature, DamageResult, ValueProp, Creature, CardModel)` → finalizer。
- finalizer 只在 `__exception is NullReferenceException` 时把 `__result` 置为 `Task.CompletedTask` 并返回 null；其它异常原样返回。
- 方法签名变化时记录错误并停止等待，不反复重试。

证据依据：

- 游戏 0.114.0 反编译：`MegaCrit.Sts2.Core.Runs\RunManager.cs`（`EnterNextAct`）、`MegaCrit.Sts2.Core.Rooms\EventRoom.cs`（`EnterInternal`）、`MegaCrit.Sts2.Core.Models.Modifiers\Terminal.cs`。
- 0.114.0 实机日志：`Creating NCombatRoom with mode=VisualOnly encounter=THE_ARCHITECT_EVENT_ENCOUNTER` 后的 `NullReferenceException` 栈指向 `HolySingleton.AfterDamageGiven`，其上层为 `Terminal.AfterRoomEntered` → `CreatureCmd.LoseMaxHp` → `CreatureCmd.Damage` → `Hook.AfterDamageGiven`。
- 反编译 LexNinja2 v3.1.2：`HolySingleton.AfterDamageGiven` 的首行无条件解引用 `CurrentCombatState`。

## 验证记录

实机（游戏 0.114.0，LexNinja2 v3.1.2，GensokyoSpire v0.9.1，每日挑战存档）：

- 打补丁前：点「前进」后黑屏，日志报 `NullReferenceException`，100% 复现。
- 打补丁后：主菜单「继续游戏」→「前进」→ 建筑师事件正常打开。
- 日志：`[WARN] [LexNinja2HolyHotfix] 已拦截 LexNinja2 HolySingleton.AfterDamageGiven 的空引用…`，随后 `[INFO] [DanmakuSpire] [EventPatches] 事件房已打开：THE_ARCHITECT`。
- 进入事件时最大生命 146 → 145，确认 `Terminal` 扣血逻辑确实执行，异常被兜住而非跳过。
- 启动日志：`已为 LexNinja2.LexNinja2Code.Singleton.HolySingleton.AfterDamageGiven 挂上异常兜底补丁。`

构建：

- `dotnet build -c Release -p:Sts2Dir="<游戏目录>"` 通过，0 警告 0 错误。
- Release/创意工坊使用 0.114.0 实机验证过的 DLL；仓库源码与之一致。

未验证：

- 多人联机双客户端。
- LexNinja2 后续版本若改动该方法签名/实现。
- 其它模组在非战斗状态下触发同一钩子的场景。

## 已知问题

- 只处理这一个方法的 `NullReferenceException`；其它异常仍会冒泡。
- 若 LexNinja2 改了方法签名，补丁只记录错误、不生效（游戏不会崩溃）。
- 补丁在方法抛异常时才生效；LexNinja2 若改成不抛异常但行为不同，本补丁不介入。

## 项目专用约定

- 不新增卡牌、遗物、角色或事件，只挂一个 finalizer。
- 不修改 LexNinja2/GensokyoSpire 的文件，不写死它们的版本号到依赖里（避免阻止用户更新）。
- 不随仓库提交 DLL/PDB；二进制通过 GitHub Release 和创意工坊分发。

## 常见指代

- 项目简称：蕾忍2 建筑师黑屏修复 / LexNinja2HolyHotfix
- 可复用实现关键词：Harmony finalizer 兜底、非战斗状态钩子、`AppDomain.AssemblyLoad` 延迟打补丁、反射定位模组类型

## 证据入口

- 源码：`LexNinja2HolyHotfix.cs`
- 清单：`LexNinja2HolyHotfix.json`
- 构建：`LexNinja2HolyHotfix.csproj`
- 发布文案：本文件「Git / 发布」段

## Git

- 仓库：`https://github.com/Ryukosama/LexNinja2HolyHotfix`
- 分支：`main`；发布标签：`v1.0.0`
- 作者身份：`Ryukosama <Ryukosama@users.noreply.github.com>`
- 构建产物（DLL）通过 GitHub Release 发布，不进入源码提交。

## 发布

- GitHub Release：`https://github.com/Ryukosama/LexNinja2HolyHotfix/releases/tag/v1.0.0`
  - 资产：`LexNinja2HolyHotfix-v1.0.0.zip`、`LexNinja2HolyHotfix.dll`、`LexNinja2HolyHotfix.json`
- Steam 创意工坊：`3852742042` — `https://steamcommunity.com/sharedfiles/filedetails/?id=3852742042`
- 创意工坊状态：`visibility 0`（公开），2026-12-08 上传
- 创意工坊语言：简体中文；标签：QoL
- 创意工坊依赖：LexNinja2（`3747530622`）
- 更新时使用本地工作区 `Build\workshop\LexNinja2HolyHotfix\mod_id.txt`，或传 `-i 3852742042`
- 上传备注：`ModUploader workshop.json` 的 `dependencies` 必须写成数字数组（`[3747530622]`），写成字符串会报 “parsing the workshop config”。
- 2026-12-08：标题与说明更新为「蕾忍2 × GensokyoSpire 非战斗扣血黑屏修复」，写明非战斗扣血与两个模组的关系；Release 的 JSON/zip 同步替换，版本号保持 1.0.0（仅元数据变更）。
