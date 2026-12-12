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
- 取消与手动停止（spec §5.6）=面板取消：排队中 / 挂起的直接出队，食材没动过；正在做的二次确认 → 发官方 `CookingStop` 通知 → 等回 `Idle` → 台面本份食材退回背包 → 出队。玩家在官方界面点「取消烹饪」（队列这一锅在页面上显示的就是这个按钮，§7.7）：这一份取消，这个灶台的队列暂停并写明原因，面板点「继续」或关掉它的烹饪界面时恢复。
- 挂起与恢复（spec §5.7）=整队暂停（燃料不足 / 停电 / 背包已满 / 台面被占用）条件解除自动继续；单任务挂起标红、不挡其它任务，每 2 秒最多试一次重新选料；「灶台不认这组食材」「判成黑暗料理」「食材搬不上台面」不自动重试；灶台找不到是整队暂停「灶台不可用」，不是任务挂起。轮询顺序（§7.1）：帧级完成检测 → 每 0.5 秒，每个灶台依次是 待领重试 → 恢复挂起 → 前置条件（含整队暂停）→ 派发。
- 与官方界面并行（spec §5.8）=官方前台烹饪零改动，队列只在灶台空闲且台面空时派发；玩家手动用掉记账食材不拦截，那一份重选、选不齐挂起。打开烹饪界面会暂停世界，所以只在两个时刻补发官方 `ResumeBattleLogic`：界面从关变开且队列在制；队列在界面开着时刚开火。

## 3. 模块

| 文件 | 职责 |
|---|---|
| CookQueuePlugin.cs | 入口：cfg、Ticker 注册（制作队列同款模式）；`QueueTicker` 是帧循环宿主，`Update` 每帧依次调 `StoveRunner.FastPoll()`、`CookQueueUi.FastPoll()`，再调临时的 `SelfTestHarness.Tick()` |
| QueueState.cs | 数据模型与快照：任务、灶台队列、灶台即时状态、记账并集、`SnapshotJson`（§4）；整队暂停「手动停止」的常量 `PauseManual` 也只在这里定义一次；纯托管对象，不碰游戏对象 |
| IngredientPicker.cs | 选料器（§5）：菜谱规则、分组、失败分类、失败诊断（`Explain`，顺带数灶台台面），`StoveAllows` / `NeedCount` / `AllowedRecipes` / `ItemName`；分组是不碰游戏对象的纯函数 |
| IngredientPool.cs | 取料池（§5.1、§5.2）：取料池的容器清单（界面开着就现读页签并留作快照，`StorageOwners` / `ClearTabs`）、产出托管候选表；游戏单例从这里取 |
| StoveOps.cs | 灶台接口（§6）：找灶台、读台面和供热、算时长，搬运 / 校验 / 开火 / 停止 / 领取 / 退回；只调官方接口并核验结果，不做队列逻辑、不打日志 |
| StoveRunner.cs | 运行器（§7）：帧轮询的串行状态机，每个灶台一条队列；派发、收尾（被打断时打一行诊断）、手动停止、暂停与挂起、界面开关沿；世界重建时连取料池的页签快照一起清；在制表、待领表在这里，`Enqueue` / `Cancel` / `Resume` 原样转调 `QueueCommands` |
| QueueCommands.cs | 命令层（§7.2）：`Enqueue` / `Cancel` / `Resume` 的实现，占用次数（`Claimed`）、菜名、「缺：X」的拼接、入队失败日志；不直接碰运行器的两张表，只经 `StoveRunner` 开的几个 internal 方法 |
| CookingUiSync.cs | 官方界面的状态同步（§7.7）：队列派发成功后告诉烹饪界面「在烹饪」，队列自己停掉在做的那一份后清回去；只调官方的 `Ac_Cooking_UIAction.SendAction` |
| CookQueueUi.cs | 界面通道（§8）：发现 WebView、注入脚本、探活、取命令、推快照、给当前灶台填 `Allowed`；不含队列逻辑 |
| cookqueue.core.js | 页面脚本的核心（§8）：页面协议、状态、找页面和绑定、挂载与撤除的骨架、两个页面函数的包装、命令队列、定时拍 |
| cookqueue.rows.js | 页面脚本的菜谱行部分（§8）：行和变体容器的标记、「排队」按钮 |
| cookqueue.panel.js | 页面脚本的面板部分（§8）：胶囊、队列面板、取消、继续、成品窗的第二道防线 |
| SelfTestHarness.cs | 临时点检入口，Task 8 整个文件删掉（§9） |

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

快照 JSON：`string SnapshotJson(long furnitureId, in StoveView view, Func<long, string> itemName)`。手写拼接，不用序列化库；中文原样，转义引号、反斜杠和所有小于 0x20 的控制字符（写成 `\u00xx`），菜名或原因里带换行、制表符时整份快照不会因为页面 `JSON.parse` 失败被丢掉。

```json
{"stove":{"heat":"fuel","heatPct":80,"phase":"cooking","cooking":"香煎鱼","progress":45},
 "stoveId":"1234567890","supported":true,"pause":"","resume":false,"reserved":3,"done":7,"allowed":[7101,7102],
 "tasks":[{"id":1,"name":"香煎鱼","icon":7101,"left":2,"total":3,"status":"queued","reason":"","inged":["鱼","盐"]}]}
```

| 字段 | 取值 |
|---|---|
| `stove.heat` / `heatPct` / `phase` / `cooking` / `progress` | 照抄 `view.Heat` / `HeatPct` / `Phase` / `Cooking` / `Progress` |
| `stoveId` | 传进来的 `furnitureId`，写成字符串；页面只按它认灶台（§8.4） |
| `supported` | 照抄 `view.Supported`；false = 这个灶台不是普通模式，页面撤掉全部注入 |
| `pause` | `stove.PauseReason`，没暂停是空串 |
| `resume` | `PauseReason` 等于「手动停止」（`QueueState.PauseManual`）才是 true |
| `reserved` | `ReservedItemIds` 里 `itemName` 不为空的件数；`itemName` 对已经不存在的物品返回 null，不计入 |
| `done` | `stove.Done` |
| `allowed` | `stove.Allowed` |
| `tasks[]` | `stove.Tasks` 逐条：`id`、`name`（`DishName`）、`icon`、`left`、`total`、`status`（queued / cooking / blocked）、`reason`、`inged`（第一组每件物品的名字 `itemName(instanceId)`，物品没了写空串，没有组是 `[]`） |

灶台在 `Stoves` 里不存在时：`pause` 空串、`resume` false、`done` 0、`allowed` 和 `tasks` 空数组，`stove`、`stoveId` 和 `supported` 照抄传进来的参数。

## 5. 选料器（IngredientPicker.cs、IngredientPool.cs）

按官方填装的口径，从取料池（§5.1）里给一份菜谱挑出具体用哪几件。只挑选：不搬东西、不登记账本、不改任何游戏状态，记账由调用方做。
调用方把每个实例已经被别的任务占用的次数（`claimed`）传进来，只在占用没超量的食材里选。

| 成员（`IngredientPicker`，都是静态方法） | 说明 |
|---|---|
| `enum PickFail` | `None = 0`、`Shortage`、`BigStack`，见 §5.4 |
| `Pick(recipeId, portions, claimed, out fail, out missingText)` | `claimed`：实例 id → 已被别的任务占用的次数，`Pick` 只读不改，没传按空算。成功返回 `portions` 组，每组是该份要用的实例 id，顺序照菜谱需求；多次使用的食材同一个 id 可以出现在好几份的组里，同一份里最多出现一次（§5.3）。失败返回空表并给 `fail`、`missingText` |
| `StoveAllows(recipeId, cookCfg)` | 菜谱 id 是 100（黑暗料理）恒为 false；否则 `cookCfg.AllowedRecipes` 含该 id，且 `NeedCount(recipeId) <= cookCfg.MaxFoodCount`；`cookCfg` 或名单为空是 false |
| `NeedCount(recipeId)` | `SpecificItems.Count + TagCombo.Count`；菜谱查不到是 0 |
| `AllowedRecipes(cookCfg)` | 遍历 `ConfigManager._Config_CookingRecipe_Dict`，留下 `StoveAllows` 为真的，按 id 升序返回 `int[]` |
| `CollectOwners()` | 取料池的容器清单，转调 `IngredientPool.StorageOwners()` |
| `ItemName(instanceId)` | 物品的本地化名（为空退回原名）；物品或配置查不到返回 null |
| `Explain(recipeId, claimed, stoveId)` | 失败诊断（§5.4），入队失败时拼「每个需求各因为什么排除了几件」，顺带数 `stoveId` 这台灶台的台面 |

### 5.1 取料池（IngredientPool.StorageOwners）

取料池就是烹饪界面左栏上没上锁的页签：队长背包在前，后面是页签快照里除背包以外的容器，顺序照页签。官方填装也是从这些页签补料（固定菜谱：`Reducer_Web_Cooking.TryPlanRecipeFill` 0x2B88A50 → `GetExactFillOwners` 0x2B76120 → `SelectUnlockedItemsByConfigId` 0x2B846C0，范围是台面、当前页签、其余没锁的页签），所以填装能用的食材，队列就能用。

页签快照是托管 `List<long>`，每次有人要取料池清单（`StorageOwners()`：入队选料、重选、派发前核对记账食材、入队失败日志）时按下面的规则更新：

- 现读：烹饪界面开着（`ReduxUISystem.IsUIActive`）就读 `State_Web_Cooking.BagTabs` 每一项的 `OwnerId.Value`，`Locked.Value` 为真的跳过，`OwnerId` 为 0 的跳过，重复的只留一个，读到的整个换掉快照。所以入队命令一进来读到的就是当下的页签，不存在「快照比界面晚半秒」。
- 空读不覆盖：界面开着时页签至少有背包一条，读不到状态对象、页签列表是空的都不是合法状态，这时保留上一次的快照。
- 没开界面：用上一次的快照，不去读。没有快照（这个会话里烹饪界面从没打开过，或者世界重建清掉之后）就只有队长背包。
- 保留：界面关掉后快照不清。队列只可能从界面入队，关着界面时还要靠它判断记账的食材还在不在取料池里（§7.3）。
- 清掉：世界重建（`StoveRunner.Reset`）时调 `ClearTabs()`，家具实例 id 可能已经变了。
- 读界面状态、读页签任何一步抛异常：按「界面没开」算、沿用快照，打一条 `[CookQueue.Pool] 取料池读界面状态异常` / `取料池读页签异常` 告警；同一条告警文本只打一次，换了才再打。

队长背包 id 每次现取（`ActionDispatcher.GetLeadingRoleAgentId()`），取不到（0）就不加。每次返回新表，调用方改不到快照。

页签从哪来、为什么不会有灶台台面（2026-12-12 反汇编核实，gamekb `2026-12-05_27111138`）：

- 原生页签由 `Reducer_Web_Cooking.RA_Open`（0x2B7AF50）建：先背包一条（`BagOwnerId`，不上锁），然后 `Ac_Cooking_Open.FridgeBags` 里每个冰箱一条，`Locked` 取自 `Ac_Cooking_Open.FridgeLocked`。界面上增删页签的只有它和 `RA_ClearUI`（清空）；`RA_RefreshBag`（0x2B7D150）、`ApplySwitchBag`（0x2B71470）只读，`RA_ReorderTab` 只改顺序。
- 冰箱清单出自 `AE_OpenCookingPanel.Run`（0x31F0D40）：遍历 `AgentManager.GetFurnituresWithBag(主图 id, true, false, false)`，只收 `Config_Furniture.IsElectrical`、`ElectricalType == 1`、`ColdRate > 0` 三条都成立的（0x31F15A5–0x31F15BF）；`Locked` = 玩家烹饪等级 < 2（0x31F14CE，常量 `CookingFridgeInfo.UnlockCookingLevel`），锁的是「在烹饪界面里用冰箱」这件事，不是物品锁。这份清单经 `LogicAdapter.OnBtOpenCooking`（0x2A91940）、`Reducer_Data_Item.RA_GetCookingBagList`（0x2AEC8CB 处转交 `Ac_Cooking_Open.SendAction`）到 `RA_Open`，中间的字段转交没有逐条反汇编。表快照里 13 件 `CookFurnitureID > 0` 的灶台类家具 `ColdRate` 都是 0，进不了清单。
- CabinetEverywhere 注入的柜子页签出自它的 `TabInjector.PollCooking`：只注入 `CabinetCatalog.HomeInstances`，运行时门槛跳过包 id 在它自己的非储物名单里的家具（5001–5006、5011、5017 等），`Locked` 一律写 false。那 13 件灶台类家具的 `BagId` 全在这份名单里。
- 所以页签里不会有任何灶台的台面，取料池也就不含台面，这一层不再另做灶台判定。以后 CabinetEverywhere 改了名单、或者别的 mod 往页签里加灶台，这里要跟着补。

原来的做法（自己枚举家具，再套两份从别的 mod 抄来的排除名单）已经删掉：名单和页签对不上，就会出现「填装能、排队不能」。

### 5.2 候选表与准入（IngredientPool.Collect）

逐个容器读物品（`ItemManager.GetItemDataList(owner)`），取料池里的每一件都进候选表，带两个标志，选料和诊断再按标志挑：

| `IngredientCandidate` | 说明 |
|---|---|
| `Cookable` | 官方 `IsCookableIngredient` 的配置三项：`Category == 1`、`CanCook`、`CutProductId <= 0`（大件要先切割）；配置查不到是 false |
| `Locked` | `ItemData.Locked`；只对 `Cookable` 的读 |
| `Id`、`TimeLeft`、`Count`、`UseTimes`、`Tier` | 只对 `Cookable` 且没锁的读，其余是 0 |
| `ConfigId`、`SubCategory` | 每件都读 |

准入 = `Cookable` 且没锁（`IngredientPicker.Admitted`）。只有通过准入的参与选料和余量计算，没通过的留在表里只给失败诊断计数（§5.4）。

**不看保质期**（2026-12-12 作者裁定）：已经变质的食材（`OriginalTimeLeft > 0` 且 `TimeLeft <= 0`）照样能选，保质期只决定先用谁（§5.3）。官方填装不看这一条，队列原先自己加的「变质不选」已删。

`ItemCount` 不在这一步过滤：`ItemCount == 1` 的可以被选中，`ItemCount > 1` 的只用来判 `BigStack`（§5.4）。被别的任务占用多少（`claimed`）也不在这一步过滤：余量在分组时算。

物品的静态属性（`Category`、`CanCook`、`CutProductId`、`SubCategory`、档位）按 configId 缓存在托管字典里，重选频繁时不反复查表。
产出的候选表是托管结构 `IngredientCandidate`，顺序就是取料池的顺序。游戏对象只在取料池这一层出现，Il2Cpp 的列表和字典不长期持有。

### 5.3 固定菜谱与标签菜谱（IngredientPicker.Group）

分组是不碰游戏对象的纯函数：输入候选表、菜谱的 `SpecificItems` 和 `TagCombo`、菜谱 `Tier`、份数、`claimed`，输出分组。一份一份、一个需求一个需求地取，取走一件就把它的余量减一。

- **容量**：一件食材的容量 = `max(1, ItemData.UseTimes)`。盐、酱油、冷冻肉这类一个实例有多次用量，官方下锅时会从它身上拆出一次的用量（§6.3），所以同一个实例可以供好几份。某个需求能选它，当且仅当 `claimed` 里记的占用次数加上本次 `Pick` 已经占用它的次数，小于它的容量。单次用量的食材容量是 1，等价于「被占过就不能再用」；余量不够而选不出来算 `Shortage`。
- **同一份里最多用一次**：同一个实例在同一份里只出现一次，可以出现在不同份的组里。所以 `[盐, 盐]` 这样的菜谱一份要用两件不同的盐，重复标签同理。
- **固定菜谱**（`SpecificItems` 非空）：每一项取 1 件 `ItemConfigId` 相等的实例，不看档位。
- **标签菜谱**（`TagCombo` 非空）：每一项取 1 件 `SubCategory` 等于该标签的实例，同一个标签出现几次就取几件不同的。档位 = `(int)CookingTierResolver.ResolveIngredientTier(cfg)`，NA = 0、High = 1、Mid = 2、Low = 3。
  - 菜谱 `Tier` 不是 0：只取档位编号 ≥ `Tier` 的，也就是同档，再逐级往下（2 档菜谱是 Mid 用完用 Low）；编号更小的高档不取，NA 也不要。对齐官方「先同档，再更低档，不取更高档」。
  - 菜谱 `Tier` 是 0：不限档。

同类候选的先后，先比较的优先；候选必须是还有余量的实例，先后规则本身没变：

1. 标签菜谱且 `Tier` 不是 0：档位编号小的优先。
2. 剩余保质期（`TimeLeft`）大于 0 的排在 `TimeLeft <= 0` 的前面（先用还来得及用的；不放坏的和已经变质的都排在后面）；都大于 0 时剩余小的优先。
3. 前两条都分不出：按候选表顺序，也就是先背包、再按页签顺序。

固定菜谱只用后两条。

### 5.4 失败分类

| `fail` | 条件 |
|---|---|
| `None` | 每一份的每个需求都取到了 |
| `BigStack` | 有需求取不到，且其中至少一个需求在池里有着对的东西，只是都是 `ItemCount > 1` 的堆（对标签需求，这堆的档位还要合规） |
| `Shortage` | 其它取不到的情况，包括余量不够（容量被别的任务或本次的前几份用完）。菜谱查不到、或菜谱一个需求都没有（比如 100 黑暗料理），也按 `Shortage` 返回空表，不给空组 |

`missingText`：固定需求写食材名，顿号连接，同名只写一次，先缺的排前面；标签需求写「符合标签的食材」。

100 黑暗料理不可排队：它不是一道菜，虽然表快照里各普通灶台的 `AllowedRecipes` 都含它、需求件数是 0。`StoveAllows` 对它恒为 false，`AllowedRecipes` 的结果里也不带它；`Pick` 对它返回 `Shortage`。

**失败诊断**（`IngredientPicker.Explain(recipeId, claimed, stoveId)`）：只在入队失败时由 `QueueCommands.Enqueue` 调（§7.2），重选、派发路径不调。它重新读一遍候选表，对菜谱的每个需求按出现顺序各判一次「这一份能不能取到」：能取到的需求不写，取到的那件记为已用（同一个需求出现两次时第二次要另一件）；取不到的写需求名（固定需求写食材名，标签需求写「符合标签的食材(<SubCategory>)」），后面跟池里匹配这个需求的物品各因为什么被排除，只写件数非零的。一件只归第一条命中的原因：

| 顺序 | 文案 | 条件 |
|---|---|---|
| 1 | 配置上不可烹饪 | `Cookable` 为假 |
| 2 | 已锁定 | `Locked` |
| 3 | 档位不符 | 标签需求、菜谱 `Tier != 0`、物品档位编号小于菜谱 `Tier` |
| 4 | 堆叠数不为 1 | `Count != 1` |
| 5 | 已被队列占用 | 前四条都没命中，但 `max(1, UseTimes)` 减去 `claimed` 里它的占用次数不大于 0 |

档位排在堆叠前面，是为了和选料器的 `BigStack` 判定对齐：那一侧「整堆的候选」只算档位合规的，所以全是更高档的整堆时飘字是「食材不足」而不是「整堆」；诊断要是先归到堆叠，会让人以为拆了堆就行。

池里一件匹配的都没有时写「取料池里没有」；有匹配但可用件被同一份里前面的需求用掉了，写「可用的数量不够这份菜的需求」。菜谱在配置表里查不到时一个需求都没有，返回空串，不抛。

**台面提示**：每个取不到的需求后面，如果 `stoveId` 这台灶台的台面上（`ItemManager.GetItemDataList(stoveId)`）有同种的食材，再接「（灶台台面上有 N 件）」。同种指固定需求 `ConfigId` 相同、标签需求 `SubCategory` 相同且 `Cookable`；成品、调料以外的非食材不算。台面不是取料池，这一句只用来解释「官方填装能用、排队说没有」：玩家先用官方「填装」把食材放上了台面，再点「排队」，食材已经不在页签里了。上锁的页签、页签外的柜子里有多少不统计（要扫全部容器）。

## 6. 灶台接口（StoveOps.cs）

把驱动一个灶台要用的官方接口包成一个个动作，运行器只调这一层。只做「调官方接口 + 核验结果」：不判断该不该开火、不管理任务状态、不打日志，结果都通过返回值交给调用方。世界单例复用 `IngredientPool` 的 `AM()` / `IM()` / `CM()`，世界实例自己取（`BaseSingleton<BattleLogicWorld>`，没建好或取不到按 null 算）。

| 方法（都是静态方法） | 做什么 | 靠哪些官方接口 |
|---|---|---|
| `FindStove(furnitureId)` | 按家具实例 id 找灶台；找不到、世界还没建好、读取抛异常都返回 null | `AgentManager.GetAgent(long)`，结果 `TryCast<Furniture>()` |
| `Comp(f)` | 取烹饪组件 | `AgentTools.GetAgentComponent<CookingComponent>(f)` |
| `CookCfg(c)` | 取灶台的烹饪配置 | `CookingComponent.GetCookFurnitureConfig()` |
| `Bench(f)` | 台面上的物品，逐个拷进托管 `List<ItemData>`，不留 Il2Cpp 列表引用；元素是 Il2Cpp 对象，调用方不要长期持有 | `ItemManager.GetItemDataList(f.InstanceId)`（台面的主人就是灶台家具实例） |
| `HeatOk(c, cfg, out pauseReason)` | 供热检查。燃料型（`CookType == 1`）没有燃料槽 → false、「燃料不足」；电力型（`CookType == 2`）且停电 → false、「停电」；其余 true、空串 | `CookingComponent.GetFuelSlots()`、`PowerManager.IsPowerOff()` |
| `FuelPercent(c)` | 燃料型取第一个燃料槽的 `(int)((1 - BurnProgress) * 100)`，没有燃料槽给 0；其它给 100 | `GetFuelSlots()`、`CookingFuelSlot.BurnProgress`、`GetCookFurnitureConfig().CookType` |
| `CookDuration(recipeId, cfg)` | `recipe.CookTime / (cfg.SpeedRate > 0 ? cfg.SpeedRate : 1f)`，和官方界面层 `CalcCookDuration` 给单锅算时长的算法一致。时长是调用方算好传给灶台的，灶台自己不查 `CookTime` | `ConfigManager.Get_Config_CookingRecipe(int)`、`Config_CookingRecipe.CookTime`、`Config_FurnitureCook.SpeedRate` |
| `MoveToBench(furnId, ids, origOwner, out benchIds)` | 逐件搬上台面。`benchIds` 是实际上了台面的实例 id，顺序和 `ids` 对应；全部到位返回 true（§6.1） | `ItemManager.OnCookingQuickMoveSilent(itemId, from, to)`（**私有**，interop 直调） |
| `MoveBack(furnId, ids, origOwner)` | 把 `ids` 里还在台面上的搬回原容器（§6.1） | `ItemManager.TryQuickMoveItems(ids, from, to, silent: true)` |
| `Validate(f, recipeId, cfg)` | 用灶台自己的校验复核这组食材认不认这个菜谱（防黑暗料理）。调用方式和灶台收到开火通知时做的复核是同一次调用 | `Furniture.ValidateClientRecipeIds(recipeIds, workbenchItems, cookConfig)`（**私有**，interop 直调） |
| `Start(f, recipeId, cookDuration, out dark)` | 发官方开火通知并核对结果（§6.2） | `CookingStartData`、`EventDispatcherTools.NotifyInstance<CookingStartData>(f.InstanceId, EnumNotify_Cooking.CookingStart, data)` |
| `Stop(f)` | 发官方停止通知。灶台没在烧是空操作；在烧时结算已烧的燃料再停火。同步完成 | `EventDispatcherTools.NotifyInstance(f.InstanceId, EnumNotify_Cooking.CookingStop)` |
| `CanCollect(f)` | 队长背包放不放得下台面上的全部物品 | `ItemManager.CanMoveAllInto(f.InstanceId, ActionDispatcher.GetLeadingRoleAgentId())` |
| `Collect(f)` | 官方领取：只有 `HasPendingProduct` 为 true 才动手，把台面上的物品放进队长背包，放不下的掉在家具脚下。调用前必须先问 `CanCollect` | `Furniture.DoCookingProductPickup()` |
| `ReturnToBag(f, items)` | 逐件退回队长背包，返回成功件数 | `ItemManager.TryReturnCookingIngredientToBag(item, 背包 id, item.OrigBagPos)`、`ActionDispatcher.GetLeadingRoleAgentId()` |

interop 直达的非公开成员：`ItemManager.OnCookingQuickMoveSilent`（私有）、`Furniture.ValidateClientRecipeIds`（私有）、`BattleLogicWorld.IsPause` / `_ItemManager` / `_AgentManager` / `_PowerManager`（internal）。其余都是公开成员。通知枚举值、`CookingStartData` 的字段形状和这两个私有方法要登记到 `moddeps.json`（Task 8）。

### 6.1 搬上台面与退回

- `origOwner`（实例 id → 搬之前的容器 id）由 `MoveToBench` 填，`MoveBack` 靠它决定每件退到哪里。键是实际上台面的实例 id（可能不是记账的那个 id，见 §6.3），值是这件食材原来的容器。调用方每次派发传一个新字典，并在 `MoveToBench` 之后继续留着它，退回时用。
- `MoveToBench` 逐件记下当前容器，调官方的烹饪搬运路径搬过去。每搬一件，对比搬运前台面的 id 快照：台面上新出现的那一件同配置的物品，就是这件食材真正上了台面的实例，可能是它自己，也可能是官方预拆分出来的新实例（§6.3）。新出现的实例都记进 `origOwner`，同配置的那一件按顺序记进 `benchIds`。
- 搬完后台面没有多出同配置的物品才算这一件没搬成：立刻停下，把这次搬上台面的全部实例调 `MoveBack` 退回，返回 false。这时 `benchIds` 里是失败之前已经上台面的那几件，都已经退回；放不回原容器的，由调用方对还留在台面上的调 `ReturnToBag` 兜底。
- `benchIds` 是调用方判断「台面上属于这一份的食材」的依据。`MoveBack`、`ReturnToBag` 收的都是实际台面 id，不是记账 id。
- `MoveBack` 只处理 `ids` 里此刻还在台面上的实例，按原容器分组调 `TryQuickMoveItems`，搬完逐件核对有没有离开台面。全部离开返回 true；放不回原容器的留在台面，返回 false，由调用方对还留在台面上的调 `ReturnToBag` 兜底。
- `MoveToBench`、`MoveBack` 靠核对物品位置判断结果，不看官方调用的返回值；`ReturnToBag` 按官方返回值计成功件数。`OnCookingQuickMoveSilent`、`TryQuickMoveItems`、`TryReturnCookingIngredientToBag` 抛异常按这一件没搬成处理，读不到的实例（已经不存在）按这件没搬成处理；这三个方法的异常不抛给调用方。

### 6.2 校验与开火

- `Validate`：送只含 `recipeId` 的 `List<int>`，结果里有 `recipeId` 才算通过。抛异常按不通过处理，因为调用方是靠这个返回值决定要不要退回台面食材的。
- `Start`：`RecipeIds` 是只含 `recipeId` 的新 `List<int>`，`CookDuration` 用传入值，发开火通知。通知是同步的，返回后读灶台：`MatchedRecipeId == 100`（黑暗料理）时 `dark` 为 true；`State == Running` 且不是黑暗料理才返回 true。通知链上抛异常不往上抛，照样读灶台实际状态，`dark` 以实际状态为准。
- 只能给空闲的灶台发 `Start`，这一层不拦：灶台收到开火通知不检查忙闲（ADR-0002），往正在做的灶台再发一次会冲掉在做的锅。
- `Comp`、`CookCfg`、`HeatOk`、`FuelPercent`、`CookDuration`、`Stop`、`CanCollect`、`Collect` 不做异常保护，异常原样抛给调用方。

### 6.3 官方预拆分：能用多次的食材

官方搬运路径（`CookingQuickMoveCore`）在搬之前会调 `SplitItem`：食材堆叠上限是 1、不是无限使用、最大使用次数大于 1、剩余使用次数大于 1（`ItemData.UseTimes > 1`）时，从原实例拆出一个只用一次的新实例，新实例搬上台面，原实例少一次使用次数、留在原处。2026-12-05 的表快照里，可烹饪食材 140 种有 57 种是这样（精制碘盐、酿造酱油、白砂糖、生态香米、冷冻肉类和蔬菜等），固定菜谱 410 条里 274 条至少用到一种。

所以这类食材上台面的 id 和记账的 id 不是一个。`MoveToBench` 以台面实际多出的物品为准，接受拆出来的新实例：`benchIds` 记新实例，`origOwner` 以新实例为键，退回时新实例回到原容器。记账的那件一直在原处，账不用改；它还剩几次使用次数、能再供几份，由选料器和账本那边处理，这一层不管。

并堆不产生新实例（两件同配置的可堆叠食材，第二件并进第一件），按「台面没有多出同配置的物品」算没搬成。当前表里可烹饪食材的堆叠上限都是 1，不会遇到。

## 7. 运行器（StoveRunner.cs）

帧轮询的串行状态机，每个灶台一条队列、队列内串行，不同灶台互不影响。只做队列逻辑：什么时候派发、怎么收尾、什么时候暂停。调用官方接口一律走 §6 的 `StoveOps`；运行器自己只读几样 `StoveOps` 没有包的状态（灶台的 `State`、`HasPendingProduct`、`GetCookingProgress()`，物品的 `InstanceId`、`OwnerId`，`ItemManager.GetItemData`），以及界面状态、世界实例和飘字。

对外入口（都是静态方法）。`Enqueue` / `Cancel` / `Resume` 在 `StoveRunner` 上只是转调，实现和辅助函数（`Claimed`、`DishName`、`Lack`）在 `QueueCommands.cs`；在制表、待领表留在 `StoveRunner`，`QueueCommands` 只经它开的几个 internal 方法按任务查、按任务移除：

| 方法 | 说明 |
|---|---|
| `Enqueue(furnitureId, recipeId, out msg)` | 入队 1 份，见 §7.2。成功、失败的文案都由 `msg` 交给调用方去飘，运行器自己不发 |
| `Cancel(furnitureId, taskId, out msg)` | 取消，见 §7.2。文案同样交给调用方 |
| `Resume(furnitureId)` | 这个灶台的暂停原因是「手动停止」才清掉并返回 true |
| `StoveView(furnitureId, out view)` | 灶台即时状态，见 §7.6；灶台找不到（或没有烹饪组件、烹饪配置）返回 false |
| `FastPoll()` | 帧入口，`QueueTicker.Update` 每帧调 |

运行器自己的两张表（只在内存，世界重建时和队列一起清空）：

- 在制表：灶台 id → 任务 + 实际台面 id `benchIds`（`MoveToBench` 给的那一份）+ 每件派发时的名字 `Names`（打断诊断用，§7.3）。每个灶台最多一条。
- 待领表：灶台 id → 做完了、成品还没领走的任务。

### 7.1 轮询顺序

`FastPoll` 每帧做三件事：

1. **世界重建检测**：`BattleLogicWorld` 实例和上次记下的不是同一个（新实例非空）→ 清空队列、账本、在制表、待领表、取料池的页签快照，打一行 `世界重建：队列清空`。世界为空（主菜单）时什么都不做、也不清，等新实例出现再清。
2. **完成检测**（帧级，不等节流）：对在制表里的每个灶台读 `State`，回到 `Idle` 的按 §7.3 处理。某一台读状态抛异常只跳过它，并让完成检测歇 0.5 秒，不逐帧刷日志。
3. **0.5 秒节流进 `Poll`**：先看界面开关沿（§7.5），再对每个有任务的灶台依次走 ①–⑤。一个灶台这一轮抛异常只打断它自己，打一条告警，下一轮重来。

每个灶台每一轮的顺序：

- ① 在待领表里 → 先重试领取（§7.3 第 1 路），领不领得动本轮都到此为止。
- ② 暂停原因是「手动停止」→ 本轮到此为止。
- ③ 恢复挂起的任务（§7.4）。
- ④ 前置条件（§7.3）。
- ⑤ 派发：取第一条 `Queued` 的任务（跳过 `Blocked` 的），派发成功或失败本轮都到此为止。

### 7.2 入队、取消、继续

**入队** `Enqueue`：

- 灶台找不到、没有烹饪组件、不是普通模式（`CookMode != 0`）、`StoveAllows` 不通过 → 返回 false，「这个灶台做不了这道菜」。先过 `StoveAllows` 是因为 `Pick` 对无效菜谱只给 `Shortage` 加空的 `missingText`。
- `Pick(recipeId, 1, claimed)`。`claimed` 是所有灶台上其它任务的占用次数：遍历每条任务的 `ReserveGroups`，同一个实例 id 每出现一次算占一次（多次使用的食材可以供好几份）。按全部灶台算，不按本灶台算：账本是全局的，同一个实例不能被两个灶台的队列各记一次。
- 选不出来：`BigStack` → 「有食材是整堆的，先拆堆再排队」；`Shortage` → 「食材不足，无法加入」，`missingText` 非空时再接「（缺：X）」。两种失败都写一行日志（`[CookQueue.Runner]`），成功时不写：

  ```
  入队失败 白米饭(4072)，灶台 0x1000023A6：食材不足，无法加入（缺：生态香米）；取料池 12 个容器；生态香米：已被队列占用 1 件、堆叠数不为 1 3 件
  入队失败 炖菜(5001)，灶台 0x1000023A6：食材不足，无法加入（缺：符合标签的食材）；取料池 12 个容器；符合标签的食材(11)：取料池里没有（灶台台面上有 2 件）
  ```

  冒号后是给玩家的那句文案（整堆时也带上「缺：X」），然后是取料池的容器数，最后是失败诊断（§5.4，含台面提示）。灶台名单外的菜谱被 `StoveAllows` 拒绝时不写这行日志。
- 选出来了：这个灶台上有同菜谱的 `Queued` 任务就加 1 份、追加一组；否则新建任务（菜名取 `RecipeName_Local`，为空用 `RecipeName`；`IconId` = 菜谱 id，和 §4 的快照示例一致）。`SyncReservedIds()`，返回 true，「已加入烹饪队列：X（食材已记账，还在原处）」。食材不搬。

**取消** `Cancel`：

- `Queued` / `Blocked`：直接出队，「已取消，食材没动过」。
- `Cooking`：发停止通知 → 在制表里记的实际台面 id 中、还在台面上的食材退回背包 → 出队。全部退回是「已停火，食材退回背包」，有剩是「已停火，有食材留在灶台台面（背包放不下）」。台面上不是这一份的东西（玩家后来加的）不碰。
- 不返回空的 `msg`。任务不存在 → false，「任务不存在」。这一份已经出锅、在待领表里等领取，灶台还在 → false，「这一份刚出锅，领取后才能取消」（这时停火是无操作，出队会让成品没人领）；同一灶台上待领的是另一份时，本条照常取消。灶台已经找不到了但任务还在 → 直接出队，true，「已取消，食材没动过」。
- 正在做或待领的那一份，灶台已经找不到 → 丢掉在制 / 待领记录、出队，true，「已取消（灶台已不在）」。灶台回来后那一锅的成品不会被队列代领：在制的成品留在台面，待领的也留在台面，玩家用官方方式自己领。
- 取消只丢被取消的任务自己持有的记录（在制表或待领表里记的正是它）。同一灶台上另一条任务的在制 / 待领记录不动：A 在制或待领时取消排队中、挂起的 B，A 照常出锅、领取。
- 取消过程（找灶台、停火、退回）任何一步抛异常 → false，「取消失败，请稍后再试」，打一条告警；队列、在制记录、账本都不动，稍后可以再取消。
- 出队后这个灶台一个任务都不剩 → 清掉自动原因的暂停（燃料不足、停电、背包已满、台面有物品、灶台不可用），打一行 `暂停解除：…`；「手动停止」保留，等玩家点「继续」或关界面。做完最后一份出队时同理。

**继续** `Resume`：`PauseReason` 是「手动停止」才清掉、返回 true。面板的「继续」按钮和界面关闭沿（§7.5）都走这里。「手动停止」这个值只有一处定义：`QueueState.PauseManual`；`Resume`、运行器、快照的 `resume` 标志都引用它。

### 7.3 派发与收尾

**前置条件**（④，不满足就等待或暂停，原因写进面板）：

| 条件 | 不满足时 |
|---|---|
| 灶台还在、有烹饪组件和烹饪配置 | 整队暂停「灶台不可用」，本轮到此为止。任务不挂起；灶台回来（找得到且有烹饪配置）就清掉这个暂停、自动继续。灶台确实被拆了就一直停着，玩家可以取消任务 |
| 这个灶台上不是队列自己在制的那一锅 | 只同步供热暂停（§7.4），等下一轮 |
| `CookingComponent.State == Idle`（硬条件，往在做的灶台再发开火通知会冲掉那一锅） | 等下一轮，不写原因（玩家在前台用这个灶台） |
| 台面是空的 | 整队暂停「台面有物品」，队列不碰台面上的东西 |
| `HeatOk` 成立 | 整队暂停，原因用它给的「燃料不足」或「停电」 |

灶台找得到就先清掉「灶台不可用」。「灶台不可用」的判定只有一处（`StoveRunner.StoveUsable`）：找不到家具、没有烹饪组件、没有烹饪配置，任一条成立就算；前置条件、待领领取、取消三处都用它。条件都通过时，上一轮留下的「燃料不足」「停电」「台面有物品」如果已经解除就清掉，打一行 `暂停解除：…`，然后往下派发。

**派发流程**（⑤）：

1. 第一组里有实例找不到（`ItemManager.GetItemData` 为 null），或者还在但已经不在取料池的容器里（被玩家填到了某个灶台台面、放进了页签上没有的容器，或者它所在柜子的页签被收起来、上了锁）→ 用 `Pick(recipeId, Left, claimed)` 重选全部剩余份数。选不齐 → 挂起「食材不足（缺：X）」，本轮结束。
2. `MoveToBench` 返回 false → 挂起「食材搬不上台面」（不自动重试，见 §7.4）。
3. `Validate` 返回 false → 挂起「灶台不认这组食材」。
4. `Start` 返回 false：`HeatOk` 说是停电 → 这个灶台暂停「停电」，任务留在 `Queued`，来电后自己继续；判成黑暗料理 → 挂起「灶台把这道菜判成了黑暗料理」；其余 → 挂起「灶台拒绝开火」。
5. 成功：任务转 `Cooking`，灶台、任务、`benchIds` 记进在制表，打一行 `派发 #id 菜名 第 n/m 份：上台面 …`；此时烹饪界面开着且世界是暂停的 → `OnResume()`；界面开着且显示的就是这个灶台 → 向官方界面发「在烹饪」和「恢复」两条同步（§7.7）。

整个流程包在 try/catch 里，任何一步抛异常都按走到的那一步给挂起原因。所有失败分支（包括抛异常）都走同一个回退：灶台不是 `Idle`（黑暗料理那一锅、抛异常前已经开起来的锅）先发停止通知 → `MoveBack` 按原容器退回 → 还留在台面上的全部 `ReturnToBag` 兜底。兜底不按 `benchIds` 也不按记账 id 过滤：派发前台面是空的，这时台面上的东西都是这一份的，而搬到一半抛出时 `benchIds` 可能还不完整。

**收尾三路**（完成检测发现灶台回到 `Idle`）：

1. `HasPendingProduct` 为 true（正常出锅）：灶台进待领表，任务保持 `Cooking`，交给下一轮的 ①。`CanCollect` 成立就 `Collect` 然后收尾，并解除「背包已满」；不成立就暂停「背包已满」，成品留在台面，不调领取（官方领取在背包放不下时会丢在家具脚下）。`CanCollect` / `Collect` 抛异常按这一轮没领成处理：待领记录不丢，打一条告警，下一轮再试。① 里灶台找不到也不丢待领记录，暂停「灶台不可用」，等它回来再领；灶台被彻底拆掉时玩家可以取消它（§7.2）。
2. 没有待领成品，属于这一份的食材一件不少（用在制表的 `benchIds` 对台面，不用记账 id：多次使用的食材上台面的是官方拆出来的新实例）：玩家在官方界面点了停止。这些食材退回背包，灶台暂停「手动停止」，然后收尾；这一份没做完，不计 `Done`。这一路只飘一条，按退回的结果选：全部退回是「这一份已停止，食材退回背包」，有剩是「这一份已停止，有食材留在灶台台面（背包放不下）」；不再另发「队列已暂停：手动停止」（面板的暂停条会写原因和「继续」按钮）。
3. 没有待领成品，食材缺了：烹饪中有人从台面取走了食材，官方已经自动停火。台面上剩下的本份食材退回背包，任务挂起「烹饪被打断：食材被取走」，份数不减，等之后重选重做。这一路多打一行诊断，把「食材去哪了」写进日志，后面只接在这一行上，不另起一行：

   ```
   打断 #4：台面剩 0/1 件，退回背包 0 件；台面现有 无；本份食材下落 生态香米=在背包
   打断 #5：台面剩 0/2 件，退回背包 0 件；台面现有 鲈鱼×1、精制碘盐×1；本份食材下落 鱼=已不存在、盐=在 0x100002A21
   ```

   「台面现有」逐件写台面上此刻的东西（名字×数量，空写「无」）；「本份食材下落」按上台面顺序逐件写在制表里的实际台面 id 此刻在哪：`=在背包`、`=在 0x<容器 id>`、`=已不存在`，读的时候抛异常写 `=读不到（…）`。名字取物品此刻的名字（物品已经变成别的东西就写变出来的那个），物品不在了用派发时记下的名字。看见 `=在背包` 多半是被官方「填装」退回去的（玩家在队列这一锅煮着的时候点了别的菜谱填装），`=在 0x…` 是被别的东西搬走了，`=已不存在` 是被消耗或删掉了。手动停止那一路食材都在，不打这行。

收尾 = 灶台出在制表 / 待领表、`ReserveGroups` 移走第一组、`Left--`、`Done++`（手动停止的那一份不计）、`SyncReservedIds()`；`Left` 为 0 出队，否则任务回 `Queued`。

灶台找不到时不收尾，也不丢在制记录：完成检测只处理找得到、且 `State` 回到 `Idle` 的灶台，其余等它回来。回来以后空闲且有待领成品就走第 1 路，还在做就继续等；期间整队暂停「灶台不可用」，灶台回来后清掉。玩家排队后离开家园地图时灶台可能拿不到，所以不把「找不到」当成「被拆了」。

读状态和收尾都包在逐台的 try/catch 里，一台抛异常只影响它自己，并让完成检测歇 0.5 秒。收尾先把要读的（成品标记、台面）读完，再改记录：读的时候抛异常，在制记录还在，下一趟重来，不会出现「任务是 `Cooking` 却没有在制记录」。

只认自己做的：队列只处理在制表里有的灶台。玩家手动做的、读档前留下的出锅和成品都不收。

### 7.4 暂停与挂起

整队暂停（`StoveQueue.PauseReason`，整条队列不动）：

| 原因 | 什么时候进 | 怎么解除 |
|---|---|---|
| 燃料不足 / 停电 | 派发前 `HeatOk` 不成立；在制途中灶台自己转成 `Paused`（燃料烧完、停电）时也同步成整队暂停 | 每轮检查，条件解除自动清掉 |
| 台面有物品 | 派发前台面不空 | 台面清空后自动清掉 |
| 背包已满 | 出锅了但 `CanCollect` 不成立 | 领取成功后清掉 |
| 灶台不可用 | 前置条件里找不到灶台，或者灶台没有烹饪组件、烹饪配置（被拆了，或者玩家离家时家具没加载）；在制、待领的那一锅找不到灶台时也是它 | 灶台回来自动清掉；确实被拆了就一直停着，玩家可以取消任务 |
| 手动停止 | 玩家在官方界面停掉了队列这一锅 | 面板「继续」（`Resume`），或关掉这个灶台的烹饪界面 |

五种自动原因除了条件解除时清掉，灶台上一个任务都不剩时也清掉；「手动停止」不会。

单任务挂起（`CookTask.Status = Blocked`，标红，不挡后面的任务）：

| 原因 | 恢复 |
|---|---|
| 食材不足（缺：X）/ 烹饪被打断：食材被取走 | 自动重试，但同一个挂起任务每 2 秒最多试一次重选：`Pick(recipeId, Left, claimed)` 选得齐就换掉分组、回 `Queued`、打一行 `挂起恢复：…`，选不齐原地不动。派发时刚重选失败的那一次也算一次，所以要等 2 秒；被打断挂起后的第一次重选在下一轮，不等 |
| 灶台不认这组食材 / 灶台把这道菜判成了黑暗料理 / 灶台拒绝开火 / 食材搬不上台面 | 不自动重试，等玩家取消 |

后四种不重试：「不认」「黑暗料理」同一组食材再送一次结果一样；「搬不上台面」是持续性的，重选一次食材也还是搬不上去，来回翻只会重复飘字；「拒绝开火」是停电以外的拒绝，原因不明。灶台找不到不在这里：它是整队暂停，不是任务挂起。

暂停和挂起的飘字、日志只在状态变化时发：灶台从不暂停变成暂停（或换了暂停原因）发一次「队列已暂停：X」，任务从不挂起变成挂起（或换了挂起原因）发一次「有任务挂起：X」，各配一行日志；已经是同一原因的暂停或挂起就什么都不做。手动停止那一路是例外：它不另发暂停飘字，只发按结果选的那一条（§7.3）。日志前缀 `[CookQueue.Runner]`，关键流转各一行：入队、入队失败、派发、出锅、收尾、取消、手动停止、进入暂停、暂停解除、挂起、挂起恢复、世界重建、补发 `OnResume`。

### 7.5 界面开关沿与世界暂停

`Poll` 开头看烹饪界面（`ReduxUISystem.IsUIActive(WebUI_Cooking 的类型)`，0.5 秒看一次）：

- 从关变开：有队列在制且 `BattleLogicWorld.Instance.IsPause` 为 true → `OnResume()`，打一行日志。
- 开着的时候：记下 `State_Web_Cooking.CurrentFurnitureId`。
- 从开变关：对这个灶台调 `Resume`（解除「手动停止」）。
- 派发成功时界面开着且世界是暂停的 → `OnResume()`（§7.3 第 5 步）。

只在这两个时刻补发，平时不碰世界的暂停状态。

### 7.6 灶台即时状态

`StoveView` 填 `StoveView`：`Phase` = 在制表里有这个灶台且 `State` 不是 `Idle` → `cooking`；待领表里有 → `done`；否则 `idle`。`Cooking` = 在制任务的菜名，`Progress` = `(int)(GetCookingProgress() * 100)`。`Heat`：`CookType == 1` 是 `fuel`，`HeatPct` = `FuelPercent`；否则 `power`、100。`Supported` = `CookMode == 0`。

### 7.7 官方界面的烹饪状态（CookingUiSync.cs）

官方烹饪界面的「在烹饪」标记（`State_Web_Cooking.IsCooking`）只有两处会置真：玩家在页面上点「开始烹饪」，以及打开界面时的同步（`AE_OpenCookingPanel.Run` 发 `Ac_Cooking_UIAction`，`Action` 是 4）。队列在界面已经开着的时候开的那一锅不在其中，页面照旧显示「开始烹饪」，官方「烹饪中不许填装」的保护（`RA_RecipeClick`）也不生效——玩家这时点官方「填装」，台面上不属于那道菜的物品会被退回，队列这一锅就被打断。

所以队列做两处同步，都是直接调官方的 `Ac_Cooking_UIAction.SendAction`，和打开界面时那条同步是同一个动作。发送、判断界面、接异常都在一个私有的 `Send` 里：界面没开、或者开着的是别的灶台时都不发（官方的 `RA_UIAction` 本来也只认 `CurrentFurnitureId` 等于动作里那台灶台的动作），所以关着界面时不会有暂停、恢复的通知发出去。

- **派发成功**，界面开着且显示的就是这个灶台：连发两条。
  - `Action` 是 4，带上灶台组件此刻的进度、时长和供热类型（和 `AE_OpenCookingPanel.Run` 读的是同样的三个值）。页面如实显示「取消烹饪」和进度，填装由官方自己的保护拦住。这个动作在官方那边只改界面状态，外加发一条「恢复世界」（`ResumeBattleLogic`），和玩家点「开始烹饪」时发的是同一条。这条通知有两个处理方：`BattleLogicWorld.OnResume()` 恢复世界，`ProficiencyManager.OnGameResumed()` 把排队的熟练度弹窗弹出来。后者和玩家在官方页面点「开始烹饪」完全一样，运行器在这一刻本来也会补发恢复，不算本 mod 新带来的副作用。
  - `Action` 是 2，进度和时长用同样的值，类型是 0，和官方暂停后恢复时发的那条一样（`Cooking_PausedState.Update`）。它只改页面状态（清「暂停」标记、写进度和时长），不发世界暂停或恢复。非发不可的原因：页面的「暂停」标记只有三处会清——这条同步、玩家点「开始烹饪」、关界面；`Action` 是 0 的那条、`Action` 是 4 的这条和 `RA_StopCook` 都不碰它。队列这一锅煮着时燃料烧完或停电（`Cooking_PausedState.Enter` 发 `Action` 是 1），随后在队列面板取消这一份，标记就残留下来：同一次打开的页面里，之后队列派的每一锅都按「暂停」显示，按钮、遮罩、保护都对，只有进度条不动。页面平时收到这条同步不起作用。
- 运行器在派发成功处先照旧补发 `OnResume`（§7.3），再调这里的同步。补发留在 `StoveRunner` 里，这个类只管发送。
- **队列自己停掉正在做的那一份**（面板上的取消）：`Action` 是 0，进度、时长、类型都是 0，和逻辑层「食材被取走」时发的那条一样。停火通知本身不带界面同步（`Furniture.OnCookingStop` 不发这条通知），不补这一条页面会一直显示在烹饪。官方对「停火」的口径是暂停世界（页面上的「取消烹饪」也暂停），所以这一条之后世界会暂停；队列接着派发下一份时恢复，关界面时官方也会恢复。

其余几种结束不用补：出锅（`Furniture.OnCookingComplete` 发 `Action` 是 3）、食材被取走（`CancelCookingByIngredientLost` 发 `Action` 是 0）、暂停和恢复（`Cooking_PausedState` 发 `Action` 是 1、2）逻辑层自己会同步，页面回到空闲。玩家点页面上的「取消烹饪」停掉队列这一锅时 `RA_StopCook` 自己清标记，运行器按「手动停止」处理（§7.3）。

发动作抛异常只打一条 `[CookQueue.Runner] 界面同步异常`，不影响派发和取消。页面脚本不读页面的 `State.isCooking`，成品窗的两道防线照旧按快照判断。

## 8. 界面（CookQueueUi.cs、cookqueue.core.js、cookqueue.rows.js、cookqueue.panel.js）

`CookQueueUi` 只做通道：发现 WebView、注入脚本、探活、取命令、推快照，不含队列逻辑。页面脚本拆成三个内嵌资源，由通道按顺序拼成一个 bootstrap，注入 Root 主文档执行，只做 DOM，不碰游戏对象：

| 文件 | 职责 |
|---|---|
| `cookqueue.core.js` | 页面协议（`ui` / `drain` / `setData`）、状态、找页面和绑定、挂载与撤除的骨架、两个页面函数的包装、命令队列、250 毫秒的定时拍 |
| `cookqueue.rows.js` | 菜谱行的标记和「排队」按钮 |
| `cookqueue.panel.js` | 胶囊、队列面板、取消、继续、成品窗的第二道防线 |

三个文件都是 IIFE，共用 Root 窗口上的 `window.__CK__`。core 建好 `CK` 和一张部件表 `CK.parts`，rows 和 panel 各往里登记一个部件（`css`、`mount`、`clean`，以及用得到的 `refresh` / `sync` / `tick`）。core 挂载时按登记顺序调每个部件的 `mount`，撤除时调 `clean`；样式是一条 `#cq-style`，有余量时第一条是加宽规则，其余是各部件的 `css`。

拼接规则：每个文件去掉尾部的分号和空白，用逗号首尾相接，再放进注入表达式。三个 IIFE 不加逗号直接贴在一起会被解析成函数调用。

界面和文案照原型，视觉 token 取自官方烹饪页。日志前缀 `[CookQueue.Ui]`：脚本首次注入成功、命令处理异常、内嵌资源读不到，以及通道各步的异常（同一步同一条消息只打一次）。

### 8.1 注入位置

- 烹饪页是 Root 文档里 `#iframe-container` 下的 `iframe#Cooking`（Root 给 iframe 的 id 取页面名，制作队列的 `ToolTable` 同一个约定）。页面和 Root 同源，脚本直接访问它的 `contentDocument` / `contentWindow`。「界面可见」= 这个 iframe 存在、没被 Root 用 `display:none` 收起、页面脚本已经跑完（窗口上有全局 `State`）。
- **先等快照，再挂界面。** 接上一个文档（新文档，或者界面从不可见变回可见）时不拿上一份快照挂任何东西：绑定之后只往命令队列放一条 `{"op":"refresh"}`，等这个灶台的新快照到了才挂。界面不可见（iframe 被移走，或者被 Root 收起）时立刻把注入的全部撤掉。所以换灶台、换到火锅或口粮压制机的页面时，上一个灶台的样式、胶囊、面板、「排队」按钮和两个包装都不会在新页面上出现，新页面也不会被强制重绘，右栏保持官方宽度；代价是重开界面时队列那一套晚半秒左右出现。不靠缓存的快照，是因为新灶台的那一份要等 C# 下一轮才到。
- 只往页面里加自己的元素和一条样式，官方的「填装」「就绪」「开始烹饪」「停止」原样不动：
  - 样式 `#cq-style`：有余量时第一条是加宽规则 `.cooking-system:not(.hotpot-view) .right-panel { width: Npx; }`（官方 290；火锅视图官方 340，本 mod 不碰），其余是注入元素的样式。N 是声明宽度，和官方的 290 同口径（内容盒，不含内边距和边框）。
  - **加宽不越过官方整页适配的上限，并留出余量。** 官方的整页适配（`createViewportFit`）发现 `.cooking-system` 比 `innerWidth − 48` 宽就把整页缩小。本 mod 的加宽如果刚好把页面推到这个上限附近，官方适配和 CabinetEverywhere 的壳宽同步会互相触发，每来一条背包消息缩放就在两个值之间翻一次（宽度正好比上限宽 1 像素时才会翻）。所以 `N = 290 + min(100, 余量)`，余量 = `innerWidth` − 48 − 官方原状下 `.cooking-system` 的宽度 − 12。12 是安全余量，盖住滚动条和 CabinetEverywhere 壳宽 1 像素级的抖动。余量不大于 0 就不加宽，保持官方宽度，页面和没装本 mod 时一样。余量最多 100，所以 N 的上限是 390。
  - 官方原宽在没有加宽规则的状态下量，量法和官方适配同口径：先把 `body.style.zoom` 清掉，量完还原，不动别的样式。量的时机有三个：挂载时算一次；窗口 `resize` 时再算一次；定时拍每 250 毫秒核对页面的实际宽度还是不是算宽度时的那一个，不是就重算（背包列数、页签切换、CabinetEverywhere 的壳宽变了都不派 `resize`，只在 `resize` 时重算的话，挂载时算出来的数会过期，页面变宽之后原来的翻动会从这条路回来）。
  - 宽度确实变了才改样式、才派一次 `resize`，让官方的整页适配重新量；自己派出去的那一次不会再触发重算。撤除时加宽规则在，才派一次 `resize`。不包 `_fit`，除了右栏宽度这个数，别的样式不动。
  - 胶囊 `#cq-capsule`：一个按钮，挂在 `#recipePanelTitle` 末尾，点它开关队列面板。里面的徽章数是任务数，不是份数。
  - 面板 `#cq-panel`：挂在 `#cookingSystem` 里，绝对定位在左侧垂直居中，宽 274，盖住左栏背包区，不挡中间的操作台和右栏菜谱书。默认收起，开合状态在会话内记住。层级 `z-index: 160`：背包格子里的物品运行时是 10、悬停 100（官方样式表里写的是悬停 150），面板必须盖在它们上面，否则物品会浮在面板上、抢走点击；160 低于官方的操作台遮罩 200、引导层 300、成品窗 1000、提示 2000。原型的 5 只是静态示意图的取值，没有物品可比。冰箱引导（60）会被打开的面板盖住，收起面板就露出来。任务列表比面板高时出滚动条，样式照官方菜谱列表（`.recipe-list`）：4 像素宽、滑块两成白、圆角 2 像素，不是浏览器默认的浅色滚动条。
  - 「排队」按钮 `.cq-enq`：加在菜谱行的行尾，排在官方的「填装 / 就绪」标签之后；白色描边，和金色的「填装」区分开。
- `supported` 为 false（火锅、口粮压制机这类非普通模式的灶台）时不挂任何东西：没有样式、胶囊、面板、「排队」按钮，两个页面函数也不包，不主动重绘。已经挂着的那一份（换灶台后快照说 `supported` 为 false）把样式、胶囊、面板和全部「排队」按钮撤掉，两个页面函数换回原函数，行上的标记删掉，加宽规则在的话再派发一次 `resize`，页面上不留任何注入痕迹。
- 用到的页面全局和函数（不写官方的状态）。其中两个页面函数被包了一层，包装里原函数照调，撤掉时换回原函数：

| 页面上的东西 | 用途 |
|---|---|
| `renderRecipeListFromData(recipes)`（包一层） | 官方每画完一次列表，给行和变体容器打上菜谱标记 |
| `showCookingModal(products)`（包一层） | 队列占着灶台时不让官方成品窗弹出来 |
| `State.lastRecipes` | 没有标记的行按下标对应：`recipeId`、`name`、`craftLocked`、`variantCount`、`variantsJson` |
| `State.workbenchName` | 灶台状态条里的灶台名（「柴火灶 · 燃料」） |
| `#recipeList`、`.book-item`、`.book-nm`、`.recipe-variants`、`.variant-row`、`.variant-cost` | 挂「排队」的落点和核对用的文字 |
| `#recipePanelTitle`、`#cookingSystem` | 胶囊、面板的落点 |
| `#modalOverlay`、`closeModal()` | 官方成品窗（第二道防线，以及接上文档时关掉收起期间留下的那一个） |
| `.cooking-system` 的宽度 | 算加宽余量用的官方原宽 |
| `innerWidth` 减 48 | 官方整页适配的上限，照官方页面里写死的边距 48 |
| `document.body.style.zoom` | 算余量时先清掉再量、量完还原；别的时候不碰 |
| 窗口 `resize` 事件 | 宽度变了派一次，让官方整页适配重新量；自己也监听它，窗口变化时重算宽度 |

### 8.2 页面协议（js ↔ C#）

| 方向 | C# 执行的脚本 | 回调拿到 |
|---|---|---|
| 注入 | `(window.__CK__\|\|(<三个脚本按序拼接>),window.__CK__?'CK_OK':'CK_BAD')` | `CK_OK` = 脚本在；脚本已经在时括号里不执行 |
| 探活 | `window.__CK__?__CK__.ui():0` | `2` = 烹饪界面可见，`1` = 脚本在但界面没开，其它 = 脚本丢了 |
| 取命令 | `window.__CK__&&__CK__.drain()` | JSON 数组 `[{"op":"enqueue","recipeId":7101}]`、`[{"op":"cancel","id":3}]`、`[{"op":"resume"}]`、`[{"op":"refresh"}]`；没有命令是空串 |
| 推数据 | `window.__CK__&&__CK__.setData(<快照 JSON>)` | 不看返回值 |

- `refresh` 是页面接上一个文档后发的，意思是「给我这个灶台的当前快照」。C# 对它不做别的处理（`Handle` 里直接返回），只要取到过命令就回推一次，所以不依赖 C# 有没有看到界面从不可见变回可见。
- 命令发给当前打开的灶台（`State_Web_Cooking.CurrentFurnitureId`，取不到时退回上一个可见的灶台）。`enqueue` / `cancel` 调 `StoveRunner.Enqueue` / `Cancel`，返回的 `msg` 不论成败都飘；`resume` 调 `StoveRunner.Resume`，成功时飘「队列继续。」。一批命令处理完立刻回推一次快照。
- 回调里不碰游戏数据：`drain` 的回调只把返回的原文塞进 `ConcurrentQueue<string>`，`CookQueueUi.FastPoll` 每帧先看这个队列，有就在主线程（`QueueTicker.Update` 里）解析、执行、回推，比回调晚不超过一帧。这是套件规则 9（回调内禁止改游戏数据）和 spec §6「回调里不改数据」的要求；制作队列模板是在回调里直接执行，这里没有照搬这一点。
- 解析不用序列化库：按 `"op"` 切段，逐段取 `op` 和整数。个别 Vuplex 版本会给字符串返回值再套一层 JSON 编码，解析前先把 `\"` 还原成 `"`，两种格式都读得了。一段抛异常只跳过这一段，打一条告警。

### 8.3 通道纪律（照制作队列 `QueueUi.cs`）

- WebView = `ReduxUISystem.Instance.GetWebUILayer().canvasWebViewPrefab.WebView`。`ExecuteJavaScript` 一律用带回调的重载（单参重载在本机 Vuplex 组合下会静默丢弃）。
- 脚本活着（探针回 `2` 或 `1`）时每轮只发探针；探针回别的才重发全文，全文最多每秒重发一次。拼接必须去掉每个脚本尾部的分号：拼进括号里带分号是语法错误，脚本不会执行。脚本重新注入成功时清空签名，强制补推。
- 0.5 秒一轮：`QueueTicker.Update` 每帧调 `CookQueueUi.FastPoll()`（自己节流，排在 `StoveRunner.FastPoll()` 之后，读到的是本轮最新的队列状态），帧首先执行队列里的命令，每轮再依次取命令、探活、界面可见才推快照。
- 异常不把脚本判死：只有探针回 `2` / `1` 以外的值才算脚本丢了。推送单独包了一层，`SnapshotJson` 这类抛异常只打一条告警（同一步同一条消息不重复打），下一轮照常探活、照常重试，不会变成每 2 秒重发一次全文。取命令、探活、注入、整个轮询抛异常同样只打一条告警；轮询抛异常后歇 2 秒再试。
- 快照签名 = 灶台 id、`supported`、燃料百分比、`phase`、进度整数、`pause`、`done`、每个任务的 `id:status:left`；变了才推，界面不可见不推。探针从不可见变回可见时清空签名，补推一次关闭期间漏掉的更新；页面接上时发来的 `refresh` 再兜一次。签名在推送成功之后才记下：推送抛异常时签名清空，下一轮界面可见就拿同一个签名再推，直到推成功，处理完命令后的那次强制回推失败了也一样补发；成功之后不再重复推。`SnapshotJson` 抛异常时签名不变，签名变了的普通推送下一轮照常再推。
- 界面每换到一个灶台，给这个灶台的 `StoveQueue.Allowed` 填 `IngredientPicker.AllowedRecipes(灶台配置)`（灶台经 `StoveRunner.StoveUsable` 找，找不到下一轮再试）。这个灶台在 `Stoves` 里的条目不见了也重填：读档、切档会清空 `Stoves`，家具实例 id 可能不变。
- `StoveRunner.StoveView` 返回 false 或抛异常（灶台找不到）时不崩、不停推：`stove` 按能取到的填（取不到全是空），`supported` 沿用这个灶台上一次读到的值（从没读到过算 false），面板的灶台状态条显示「灶台不可用」。这样灶台暂时找不到时队列还看得见、任务还能取消；它本来就不是普通模式的灶台时照旧撤掉注入。
- 推送不校验送达，和制作队列一样。

### 8.4 挂载与渲染纪律（页面脚本）

- 定时拍每 250 毫秒一次：看烹饪页在不在、换没换文档，挂着的时候核对页面的实际宽度还是不是算加宽宽度时的那一个（不是就重算，§8.1），再按登记顺序叫每个部件的 `tick`（面板的那一个管灶台名、按钮等待超时、取消确认超时、成品窗的第二道）。快照到达时页面在就立刻挂，不等下一拍。
- 接上文档时发一条 `refresh`，并记下「在等第一份快照」。第一份快照到了判两件事，任一成立就开 2 秒的「见窗就关」窗口：一是快照里的灶台，它的 `done` 比脚本上一次见到这个灶台时的大，说明这个界面没开着的那段时间里出锅的是队列那一锅（手动做菜和手动停止的那一份都不计 `done`）；二是快照显示队列正占着灶台（在做或者成品待领），它覆盖的是「出锅发生在重新接上之后、第一份快照之前」。窗口里页面上已经显示的成品窗是队列的，立刻关掉；之后才弹出来的那一个也关（它多数会被第一道直接拦住，不会出现）。收起之后重新显示，最多闪一下。
- 不在接上的那一刻凭「关之前队列在做」去关窗：手动停止后关界面，队列会自动继续并在收着时做完，那时「关之前在做」是假的，靠比 `done` 才认得出来。守住的边界：队列空闲、玩家手动做菜，关界面后出锅再打开，成品窗照常留着（`done` 没变，队列也没占着灶台）；每个灶台只和自己上一次见到的 `done` 比，不同灶台之间不比——是哪台灶台只看快照里的 `stoveId`，不读页面自己的身份，所以快照和记录一定属于同一台灶台，官方换身份的数据包先到后到都不影响；同一个文档收起后换给别的灶台，第一份快照两件事都不判（文档不是新的、灶台也换了，页面上留着的成品窗可能是上一个灶台的），只有新文档或者同一个灶台才判；`supported` 为 false 的页面不碰（窗口只在挂上面板之后才起作用，没挂的文档上定时拍不碰成品窗）。
- 页面结构和预期不符（比如 `#recipePanelTitle`、`#cookingSystem` 找不到）：`setData`、挂载过程、按钮和定时拍的回调都包了 try/catch，一出错就撤掉半截的注入、`console.error` 一条、这个文档不再注入；不逐份快照抛未捕获的异常，也不重复报。
- 「排队」按钮的重挂用 `MutationObserver` 监听 `#recipeList` 的直接子节点变化（官方每次重绘都是清空再重建）。回调在官方重绘之后、下一次绘制之前跑，按钮不闪也不重复。不开 `subtree`。
- 某一行是哪个菜谱，以标记为准。页面的 `renderRecipeListFromData` 是顶层函数，页面里都按全局名字调它，所以包了一层：先调原函数，它一返回就给第 i 个 `.book-item` 打上 `recipes[i].recipeId`，给每个 `.recipe-variants` 容器打上它所属那条的 `recipeId`，并把这次的 `recipes` 留一份查 `variantsJson`。原函数返回的那一刻 DOM 顺序和参数一定一致：别的 mod 要重排得等 `MutationObserver`，那是这一轮脚本跑完以后的事；之后节点被挪走，标记跟着节点走。标记是节点上的一个 JS 属性（`__cqId`），不写 HTML 属性。CabinetEverywhere 的 `CookingFx` 排序标签只挪 DOM、不改 `State.lastRecipes`，靠下标或菜名都会错位。标记和查表的那一份一起建、一起删，不会出现标记还在却查不到。
- 挂载时，如果 `State.lastRecipes` 非空而列表里的行还没有标记，就主动调一次官方的 `renderRecipeListFromData(State.lastRecipes)`，让标记从界面出现起就在。每次挂载只调一次，之后的快照不再调；撤掉再挂会再调一次。展开状态由官方的 `expandedRecipeGroups` 保管，这次重绘不会把展开的合并条目收起；它会照常带出别的 mod 的重排。
- 没有标记的行才按下标对应 `State.lastRecipes[i]`，并按菜名和是否锁定核对；核对不上就按菜名找唯一的一条，对不上或有歧义不放按钮。变体容器有标记时，第 k 个 `.variant-row` 就是 `JSON.parse(r.variantsJson)[k]`（`r` 取容器标记的那条）；没有标记时才靠「紧跟在哪一行后面」加食材文字核对。
- 放「排队」的条件：普通行 = 已解锁、不是合并条目（`variantCount > 1` 才是，和 `variantsJson` 是不是空的无关）、`recipeId` 在快照的 `allowed` 里；变体行 = 没有 `LockText`、`RecipeId` 在 `allowed` 里。不看够不够料：不够料的也放，点了由 C# 飘「食材不足」。折叠的合并条目本身不放。按钮的点击一律 `stopPropagation`，不触发官方行自己的「填装」。
- 面板渲染分两路。结构签名 = 任务数组、供热类型和百分比、`phase`、在做的菜、`pause`、`resume`、`reserved`、正在确认取消的任务 id。没变只更新进度文本和进度条（「正在做：X N%」「烹饪中 N%」），不动列表；变了才整块重画。列表顺序照原型：烹饪中在前，挂起次之，排队中在后。
- 点了之后到快照回来之前，被点的那个控件禁用（同一个菜谱的「排队」、那一行的取消键、「继续」各记一笔），防止连点重复入队。要等通道 `drain` 过一次之后的下一份快照才解除（防止比命令先到的快照把它提前放开）；3 秒等不到也解除，不会卡在禁用态。
- 取消：排队中和挂起的点一次就发；烹饪中的第一次点只把这一行变成确认态（「再点一次确认停火（已烧的燃料不退）」），3 秒内再点才发，超时恢复。确认态在只更新进度的那一路上保留；命令发出后确认条立刻收起，取消被拒时不会留着。
- 成品窗分两道。第一道在弹出之前拦住：页面的 `showCookingModal` 是顶层函数，官方在结果消息里 `setTimeout(350)` 之后按全局名字调它，所以包一层——快照显示这个灶台上有队列的一份正在做（某个任务 `status` 是 cooking）、`phase` 是 `done`，或者 `done` 变大后的 3 秒之内，就不调原函数；其余原样调。判断用的是最近一份快照，在包装被调用的那一刻算。官方的成品窗只对当前打开的这个灶台弹，同一口锅就是队列这一锅，别的灶台的提示不走这里；弹窗之前的 `triggerEnhancedSuccessBurst()`（操作台上的成功动效）照常。
- `done` 的基准分两条。页面一直开着时，每份快照和这个文档的上一份比，灶台换了就重新起算。重新接上文档后的第一份快照，和这个灶台上一次见到的 `done` 比：脚本给每个灶台记一份最近见到的 `done`，灶台只按快照里的 `stoveId` 认，换了灶台各用各的，不会拿上一个灶台的 `done` 来比，换到 `done` 更大的灶台时手动做菜的提示照常弹。记录跟着最近一份快照走：`done` 比记录小（读档、切档后归 0）就把记录压到新值，不开窗口，之后从新值往上涨才算出锅。快照里没有 `stoveId` 时身份算未知，不比 `done`、不留记录，只剩「快照显示队列正占着灶台」那一条和页面一直开着时的比较。脚本不读页面操作台的身份（`pot.getOwnerId()`），页面没有 `pot`、或者取它抛异常，都不影响以上各条。
- 第二道兜底：`done` 比上一次大之后的 2 秒内，每 250 毫秒看一次 `#modalOverlay`，显示着就调页面的 `closeModal()`；`done` 变化的那份快照到达时也立刻看一次。窗口之外任何快照都不碰成品窗。
- 灶台名：页面给 `State.workbenchName` 可能晚于第一份快照，脚本每拍核对这个名字，变了重画状态条。

## 9. 临时点检入口（开发期，Task 8 删）

- 配置 `[Dev] SelfTestRecipe`（int，默认 0）：0 = 关；非 0 时烹饪界面第一次处于激活状态后跑一遍点检，这个值同时是点检用的菜谱 id（见下面 Task 3、Task 4、Task 5 的步骤）。`Enabled=false` 时这个键照样绑定，但没有帧循环，什么都不会发生。
- `SelfTestHarness.Tick()` 由 `QueueTicker.Update` 每帧调用：配置为 0 直接返回；0.5 秒节流（`Time.unscaledTime`）；触发部分每个进程只做一次，开火成功后的出锅跟进不受这个闸门限制（Task 4 的步骤）。触发条件 = `BaseSingleton<ReduxUISystem>.IsInstanceCreated` 且 `Instance.IsUIActive(WebUI_Cooking 的类型)`；`IsUIActive` 包了 try/catch，抛异常当作界面没开。`WebUI_Cooking` 的 `Il2CppSystem.Type` 放在静态只读字段里，只取一次。
- Task 2 的步骤：建 3 条假任务（cooking / queued / blocked，菜名带中文、引号、反斜杠）挂到假灶台 id -1 上，调一次 `SnapshotJson`，打一行 `[CookQueue.SelfTest] 快照: {...}`。
- Task 3 的步骤（接在快照那一行之后、删假灶台之前）：选两个菜谱各跑一次 `Pick(recipeId, 2, 空的 claimed, …)`。第一个：`SelfTestRecipe` 的值是 `_Config_CookingRecipe_Dict` 里存在的菜谱 id 时就用它，否则退回 id 最小的 `SpecificItems` 非空的菜谱；哪一个先打一行 `[CookQueue.SelfTest] 点检菜谱 <菜谱名>(<id>)：<原因>` 说明用的是哪个、为什么，原因是「按 SelfTestRecipe 指定」或「非有效菜谱 id（SelfTestRecipe=<值>），退回 id 最小的固定菜谱」。第二个固定是 id 最小的 `TagCombo` 非空的菜谱。每个菜谱打一行 `[CookQueue.SelfTest] 选料 <菜谱名>(<id>)：`，成功时写每一组里每件食材的名字、所在 owner id（十六进制）、`TimeLeft`、档位；失败时写 `fail` 和 `missingText`。另打一行 `[CookQueue.SelfTest] 取料池 <数量> 个容器 0x…`（界面开着时现读页签，§5.1；自检触发时界面已经开着，这一行就是全量）。这几步各自包了 try/catch，某一步抛异常只打一条 `[CookQueue.SelfTest] <步骤> 点检异常: …` 告警，不挡后面的步骤。
- Task 4 的步骤（接在取料池那一行之后）：对当前打开的灶台，用「点检菜谱」真的做一道菜。灶台 id 取烹饪界面状态 `State_Web_Cooking.CurrentFurnitureId`（`ReduxUISystem.GetStateByUI(WebUI_Cooking 的类型)`，模板 `QueueUi.ToolTableState()` 同款写法，取不到按 0 算）。每一步打一行 `[CookQueue.SelfTest] 灶台 …`：
  - 前置：灶台找得到、`CookingComponent.State == Idle`、台面是空的。任何一条不满足就打「灶台当前不空闲或台面不空，跳过开火点检」，什么都不动。
  - 灶台的 `CookCfg.CookMode` 不是 0（火锅、压制）也跳过，另打一行原因：队列只支持普通模式，给火锅灶台发开火通知会走进官方的火锅流程。
  - `Pick(菜谱 id, 1, 空的 claimed, …)` 失败：打失败原因，结束。
  - `MoveToBench` → `Validate` → `Start`（时长用 `CookDuration`），每步打一行结果。搬运那一行带每件食材实际上了台面的实例 id（十六进制）；开火那一行带灶台实际的 `State`、`MatchedRecipeId` 和时长。这一步不先查 `StoveAllows`，为的是能用一个灶台名单里没有的菜谱验证 `Validate` 会拦。
  - 发生了官方预拆分（记账 id 和台面 id 不同，§6.3）时，紧跟搬运那一行打一行「官方预拆分」：是哪几件、记账 id → 台面 id、记账的那件搬完还剩几次使用次数。
  - 任何一步失败（包括中途抛异常）：灶台在烧或是黑暗料理就先 `Stop`，再对实际上台面的 `benchIds` `MoveBack`，还留在台面上的 `ReturnToBag`，打一行「已退回食材」（`MoveBack` 结果、退回背包件数、台面剩余件数），不开火。
  - `Start` 成功：世界是暂停的就调一次 `BattleLogicWorld.OnResume()` 并打一行「世界原本是暂停的，已恢复」。
  - 后续跟进：记下灶台和开火时刻，之后每 0.5 秒看一眼。`HasPendingProduct` 变成 true 时打一行 `CanCollect` 的结果，为 true 就 `Collect` 并再打一行领取后台面的件数；超过 300 秒还没有待领成品，只打一行「没有待领成品，不领取」，不动灶台（2026-12-12 起改：原来超时也会领，会把台面上别的东西收走）。只跟进一次，做完就不再有事；灶台找不到或跟进抛异常时打一行后结束。
- Task 5 的步骤（接在灶台点检之后）：对当前打开的灶台用同一个点检菜谱调 `StoveRunner.Enqueue`，每次打一行 `[CookQueue.SelfTest] 队列 入队：<文案>`；第一次成功才入队第二次（共 2 份），失败就到此为止；取不到当前灶台 id 时打一行「取不到当前灶台，跳过」。点检菜谱要在这个灶台的名单里，否则文案是「这个灶台做不了这道菜」；直接点检已经用掉一份，队列还要两份，储物里要备够三份食材。灶台点检那一锅由点检自己领取，队列要等台面空了才派发，中间会看到一次 `进入暂停：台面有物品` 和 `暂停解除：台面有物品`。
- Task 2、Task 3 的步骤只读游戏数据、只打日志；Task 4 的步骤会真的搬食材、开火、领取；Task 5 的步骤会把 2 份排进队列，由运行器派发、出锅、领取。最后把假灶台从 `Stoves` 里删掉。
