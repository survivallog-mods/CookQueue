# 烹饪队列 CookQueue — 设计文档

> 本文档随源码存放在 mod 自己的文件夹内；每次迭代改动必须同步更新本文档。
> 权威设计（含全部反汇编取证与方案取舍）：`../docs/superpowers/specs/2026-12-06-cook-queue-design.md`
> 实现计划：`../docs/superpowers/plans/2026-12-08-cook-queue.md`
> 决策记录：`../docs/adr/0001-ingredients-stay-in-place-with-ledger.md`（入队不搬食材、原地记账、轮到再取）、`../docs/adr/0002-drive-stove-via-vanilla-instance-notify.md`（直接给灶台发官方通知，不经界面层）
> 交互原型（界面与文案照它）：`../design-proto/cook-queue-panel.html`

## 1. 功能定位

烹饪任务排队后台执行：菜谱书点「排队」入队，入队不搬食材、只记账，轮到哪份才取哪份；关界面继续做，
队列直接给灶台发官方通知，成品自动进队长背包（背包满则暂停，不掉地上）。燃料不足、停电、缺食材、
台面被占用时挂起，恢复后自动继续；每个灶台一条队列、队列内串行。官方前台烹饪（填装、开始、停止、
领取）零改动，与队列并行；只支持普通模式的灶台，不自动加燃料。
红线：不改存档、不改游戏文件、不在官方回调和 Reducer 里改数据；队列和账本只在内存，读档即清空。

## 2. 机制链

- 派发（spec §5.4）=0.5 秒节流轮询。前置条件：灶台还在、`CookingComponent.State == Idle`（硬条件，灶台收到开火通知不查忙闲）、台面为空、供热正常、记账食材还在。步骤：`ItemManager.OnCookingQuickMoveSilent` 搬上台面并核验 → `Furniture.ValidateClientRecipeIds` 复核（防黑暗料理）→ `EventDispatcherTools.NotifyInstance<CookingStartData>` 发官方开火通知（时长 = 菜谱 `CookTime` / 灶台 `SpeedRate`）→ 通知同步返回后读灶台，`State == Running` 且 `MatchedRecipeId == RecipeId` 才算成功。
- 完成收尾（spec §5.5）=帧级检测在制灶台 `State` 回到 `Idle`，只认本队列派发的那一份。有待领成品时先 `ItemManager.CanMoveAllInto` 判背包，放得下才调官方 `Furniture.DoCookingProductPickup`，放不下整队挂起「背包已满」、成品留台面不掉地；食材缺了 = 被人取走，剩余本份食材退回背包并挂起；一件不少 = 玩家手动停止，走 §5.6。收尾 `Left--`，大于 0 回 Queued，等于 0 出队。
- 取消与手动停止（spec §5.6）=面板取消：排队中 / 挂起的直接出队，食材没动过；正在做的二次确认 → 发官方 `CookingStop` 通知 → 等回 `Idle` → 台面本份食材退回背包 → 出队。玩家在官方界面点「停止」：这一份取消，这个灶台的队列暂停并写明原因，面板点「继续」或关掉它的烹饪界面时恢复。
- 挂起与恢复（spec §5.7）=整队暂停（燃料不足 / 停电 / 背包已满 / 台面被占用）条件解除自动继续；单任务挂起标红、不挡其它任务，每轮先试重新选料；「灶台不认这组食材」「判成黑暗料理」不自动重试，「灶台已拆除」只能取消。轮询顺序：在制收尾 → 恢复挂起 → 检查整队暂停 → 派发。
- 与官方界面并行（spec §5.8）=官方前台烹饪零改动，队列只在灶台空闲且台面空时派发；玩家手动用掉记账食材不拦截，那一份重选、选不齐挂起。打开烹饪界面会暂停世界，所以只在两个时刻补发官方 `ResumeBattleLogic`：界面从关变开且队列在制；队列在界面开着时刚开火。

## 3. 模块

| 文件 | 职责 |
|---|---|
| CookQueuePlugin.cs | 入口：cfg、Ticker 注册（制作队列同款模式）；`QueueTicker` 是帧循环宿主，`Update` 目前只调临时的 `SelfTestHarness.Tick()` |
| QueueState.cs | 数据模型与快照：任务、灶台队列、灶台即时状态、记账并集、`SnapshotJson`（§4）；纯托管对象，不碰游戏对象 |
| SelfTestHarness.cs | 临时点检入口，Task 8 整个文件删掉（§5） |

## 4. 数据模型（QueueState.cs）

纯托管对象，只在会话内存里，不进存档、不碰游戏对象。

| 类型 | 字段 | 说明 |
|---|---|---|
| `enum TaskStatus` | `Queued = 0`、`Cooking = 1`、`Blocked = 2`、`Done = 3` | 快照里写 queued / cooking / blocked；`Done` 的任务当场出队，正常不进快照，真出现时写 done |
| `CookTask` | `TaskId`、`RecipeId`、`DishName`、`IconId`、`Left`、`Total`、`Status`、`BlockedReason`、`ReserveGroups` | 一条任务 = 菜谱 × 份数。`ReserveGroups` 每份一组，组内是这一份记账的食材实例 id（spec §5.1） |
| `StoveQueue` | `FurnitureId`、`Tasks`、`PauseReason`、`Done`、`Allowed` | 每个灶台一条。`PauseReason` 空 = 没整队暂停；`Done` 是这个灶台上队列做完的份数，只增不减；`Allowed` 是这个灶台上可以排队的菜谱 id |
| `StoveView` | `Heat`、`HeatPct`、`Phase`、`Cooking`、`Progress`、`Supported` | 灶台即时状态，由运行器填，只用于快照 |
| `QueueState` | `Stoves`（灶台 id → `StoveQueue`）、`ReservedItemIds`（所有灶台、所有任务记账的并集） | 全局状态 |

集合操作：

- `Stove(id)`：没有就建；`Find(id)`：没有返回 null。
- `Add(stove, task)`：分配自增 `TaskId`。
- `Remove(furnitureId, taskId)`：出队，内部会调 `SyncReservedIds()`；任务或灶台不存在返回 false。
- `SyncReservedIds()`：所有灶台、所有任务、所有组求并集。任务增删或 `ReserveGroups` 变动后必调。
- `ClearAll()`：清 `Stoves` 和 `ReservedItemIds`，自增 id 归 1（读档、切档时调）。
- 灶台最后一条任务出队后，空队列留在 `Stoves` 里，`Done` 和 `Allowed` 不丢。

调用约定：

- `ReserveGroups` 按入队顺序排，一组一份；`Cooking` 的任务不改它，出锅收尾时才移走第一组。所以排队中任务的第一组 = 下一份要用的食材，在制任务的第一组 = 台面上这一份的食材。
- 食材一直在原处，记账只记实例 id；物品跨容器移动 id 不变，账不会错。

快照 JSON：`string SnapshotJson(long furnitureId, in StoveView view, Func<long, string> itemName)`。手写拼接，不用序列化库；中文原样，只转义引号和反斜杠。

```json
{"stove":{"heat":"fuel","heatPct":80,"phase":"cooking","cooking":"香煎鱼","progress":45},
 "supported":true,"pause":"","resume":false,"reserved":3,"done":7,"allowed":[7101,7102],
 "tasks":[{"id":1,"name":"香煎鱼","icon":7101,"left":2,"total":3,"status":"queued","reason":"","inged":["鱼","盐"]}]}
```

| 字段 | 取值 |
|---|---|
| `stove.heat` / `heatPct` / `phase` / `cooking` / `progress` | 照抄 `view.Heat` / `HeatPct` / `Phase` / `Cooking` / `Progress` |
| `supported` | 照抄 `view.Supported`；false = 这个灶台不是普通模式，页面撤掉全部注入 |
| `pause` | `stove.PauseReason`，没暂停是空串 |
| `resume` | `PauseReason` 等于「手动停止」才是 true |
| `reserved` | `ReservedItemIds` 里 `itemName` 不为空的件数；`itemName` 对已经不存在的物品返回 null，不计入 |
| `done` | `stove.Done` |
| `allowed` | `stove.Allowed` |
| `tasks[]` | `stove.Tasks` 逐条：`id`、`name`（`DishName`）、`icon`、`left`、`total`、`status`（queued / cooking / blocked）、`reason`、`inged`（第一组每件物品的名字 `itemName(instanceId)`，物品没了写空串，没有组是 `[]`） |

灶台在 `Stoves` 里不存在时：`pause` 空串、`resume` false、`done` 0、`allowed` 和 `tasks` 空数组，`stove` 和 `supported` 照抄 `view`。

## 5. 临时点检入口（开发期，Task 8 删）

- 配置 `[Dev] SelfTestRecipe`（int，默认 0）：0 = 关；非 0 时烹饪界面第一次处于激活状态后跑一遍点检。`Enabled=false` 时这个键照样绑定，但没有帧循环，什么都不会发生。
- `SelfTestHarness.Tick()` 由 `QueueTicker.Update` 每帧调用：配置为 0 直接返回；0.5 秒节流（`Time.unscaledTime`）；每个进程只触发一次。触发条件 = `BaseSingleton<ReduxUISystem>.IsInstanceCreated` 且 `Instance.IsUIActive(WebUI_Cooking 的类型)`。
- Task 2 的步骤：建 3 条假任务（cooking / queued / blocked，菜名带中文、引号、反斜杠）挂到假灶台 id -1 上，调一次 `SnapshotJson`，打一行 `[CookQueue.SelfTest] 快照: {...}`，再把假灶台从 `Stoves` 里删掉。只打日志，不改任何游戏状态。
