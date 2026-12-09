# 烹饪队列 CookQueue — 设计文档

> 版本：2026-12-06 v1 → 2026-12-08 v1.1（菜谱列加宽方案定稿）
> 取证基线：gamekb `2026-12-05_27111138`（GameAssembly.dll buildid 27111138），RVA 均来自该基线 il2cpp dump + capstone 反汇编实证。表数据来自 2026-09-09 的旧快照（当前版本未采集表），数值可能有出入。
> 状态：设计已批准（作者 2026-12-08 审阅后要求出实施计划）；下一步 writing-plans。
> 关联决策：ADR-0001 入队不搬食材、原地记账、轮到再取（`docs/adr/0001-ingredients-stay-in-place-with-ledger.md`）；ADR-0002 队列直接给灶台发官方通知（`docs/adr/0002-drive-stove-vanilla-instance-notify.md`）。
> 交互原型（抛弃型，只演示状态机和界面示意）：`design-proto/cook-queue-panel.html`，双击打开，左边按按钮驱动，右边看界面；内置 11 个场景，覆盖只有一份食材、取消、食材被拿走、燃料烧完、背包满、手动停止等情形。菜谱行的按钮摆法有三种对比，屏幕下方中间的切换条或左右方向键切换，地址栏 `?variant=stack / icon / wide`。
> 参照：制作队列 CraftQueue（`../CraftQueue/docs/superpowers/specs/2026-11-16-craft-queue-design.md`）。

## 1. 意图（为什么做）

烹饪现在必须守着界面：点菜谱填装、点开始、等出锅、领取，一道菜一轮。灶台台面只放得下一道菜，想做十几道就得重复十几轮，而且开着烹饪界面时游戏世界是暂停的。玩家想「一次排好想做的菜，关界面去干别的，回来直接收成品」。

本 mod 在不动官方前台烹饪的前提下加一条队列侧路径：菜谱书点「排队」入队，后台逐份驱动灶台，成品自动进背包；燃料不足、停电、缺食材、背包满时挂起，恢复后自动继续。

## 2. 目标 / 非目标 / 反目标

**目标**

- 烹饪界面的菜谱书每一行可以「排队」，同一菜谱连点合并成多份；队列面板可以查看和取消。
- 随时关闭烹饪界面，队列照常执行。
- 入队不搬食材，只记账；轮到哪份才取哪份；食材不够不让加。
- 队列自己做的成品自动进队长背包；背包放不下时暂停，不掉地上。
- 每个灶台一条队列，队列内串行；不同灶台互不影响。
- 燃料不足、停电、缺食材、台面被占用时挂起并写明原因，恢复后自动继续。
- 玩家可以在同一个灶台手动做菜，队列让路，不碰玩家放在台面上的东西，也不代收玩家手动做的成品。

**非目标**

- 不改官方前台烹饪：点菜谱填装、开始烹饪、停止、领取弹窗都走原流程。
- 不自动加燃料。
- 不做一锅多份、多锅（混合烹饪）、火锅、口粮压制机。只支持普通模式的灶台（`Config_FurnitureCook.CookMode == 0`）。
- 不做多灶台并行派发：队列跟着入队时打开的那个灶台走。
- 不拦截官方界面对记账食材的取料。
- 不支持编辑队列任务（改份数、调顺序）。

**反目标**

- 不改游戏存档结构、不改游戏文件（套件红线）。
- 不搬动还没轮到的食材。读档、卸载都不能留下没人管的东西（ADR-0001）。
- 不在官方回调、Reducer 里改数据（套件教训）。
- 不做虚拟容器。
- 绝不让灶台做出黑暗料理（§5.4 的防线）。

## 3. 游戏机制取证（结论长期有效）

| 事实 | 出处 |
|---|---|
| 灶台是带 `CookingComponent` 的家具；`Config_Furniture.CookFurnitureID` 指向 `Config_FurnitureCook`（CookType 1 燃料 / 2 电 / 3 压制；CookMode 0 普通 / 1 火锅 / 2 压制；MaxFoodCount 3–5；FuelSlotCount 0–5） | dump.cs:379526、37670 |
| **台面的主人就是灶台家具的实例**，逐实例独立，同型号两个灶台不共用台面 | `ItemManager.IsCookingFurnitureBag` 0x27A82F0；`Furniture.OnCookingStart` 0x316E381 用 `GetItemDataList(furniture.InstanceId)` |
| **开火不扣料**：`CookingComponent.StartCooking` 只写状态字段，不移动、不扣除任何物品 | 0x30E4370 反汇编 |
| **灶台收到开火通知不检查自己是否空闲**：直接写 `State = Running`、`IsCooking = true` 并重置起始时间。往正在做的灶台再发一次，会冲掉正在做的那一锅 | 0x316E1A0 全函数不读 State；0x30E4416、0x30E441D 写点 |
| **菜谱校验全被拒时照样开火，出锅是黑暗料理**：`ValidateClientRecipeIds` 过滤后列表为空，`OnCookingStart` 仍以菜谱 100、空列表调用开火；结算时匹配不到任何菜谱，台面上所有非调料一起被吃掉。校验项：灶台的 `AllowedRecipes` 白名单、配方档位对台面档位、配方已解锁、台面食材能匹配、多锅等级门 | 0x316E405、0x317B267 → 0x317B903、0x31844C6、0x3184534、0x3181EA0、0x3184AC0 反汇编 |
| **三条规则只在界面层拦，灶台不管**：食材上限 `MaxFoodCount`、多锅解锁、明火却没燃料。逻辑层的放行检查只看容器类别、材料架、染缸、温室、垃圾桶 | 0x2B74245、0x2B88D5E、0x2B78825、0x2B7E4E1；`GetBagRejectReason` 0x27A3680 |
| **出锅才扣**：`SettleCookingResult` 按台面现有物品重新匹配菜谱，每条配方每种食材取 1 件；成品用 `ItemManager.AddItem` 落在台面，没用到的食材退回背包；`HasPendingProduct` 只是 HUD 标记 | 0x317AB80 反汇编 |
| **按整实例扣除**：结算调 `ItemManager.RemoveItem`，逻辑侧匹配时一个实例的权重是 `StackLimit > 1 ? max(1, ItemCount) : 1`。「一堆多件的食材会整堆被吃掉」是由此得出的推断，待实机确认（§7 第 2 条） | 0x317AB80、0x315A260、0x3183DD0 反汇编 |
| **停火不动食材**：`Furniture.OnCookingStop` 只结算已烧燃料并调 `StopCooking`，食材原样留在台面；灶台不在烹饪时收到停止通知直接返回 | 0x316E510、0x30E4560、0x316E575 反汇编；官方文案「烹饪已中断，食材未消耗，已返还至操作台。」 |
| **领取**：`Furniture.DoCookingProductPickup` 只要求 `HasPendingProduct`，把台面上全部物品用 `TryReturnCookingIngredientToBag` 放进队长背包，放不下的掉在家具脚下。成品判定：台面上存在 `Config_Item.CanCook == false` 的物品 | 0x3160B70、0x27C7810、0x3167910 反汇编 |
| **状态机**：Idle / Running / Paused。燃料型每帧扣燃料，燃料不足转 Paused；电力型停电转 Paused；有燃料或来电自动恢复。计时用 `GameTimeManager.GetTotalSeconds`（游戏时钟），进度 =（现在 − 起始时刻）/ 时长 | 0x274B720、0x274B060、0x30E2F90 反汇编 |
| **完成信号**：进度满时 `NotifyInstance(家具Id, CookingComplete = 17000, MatchedRecipeId)` → `Furniture.OnCookingComplete` → `SettleCookingResult` → 全局 `CookingResult`(17005) | 0x274BB0F、0x316DB90、0x317D496 反汇编 |
| **成品通知链**：界面开着时 `LogicAdapter.OnBtCookingResult` 派发 `Ac_Cooking_PushResultData`，`RA_PushResultData` 只在「是当前打开的灶台且有成品」时写数据，页面 350 毫秒后弹「烹饪完成！」。这条链上没有暂停和恢复。界面没开时什么都不发生 | 0x2A914D0、0x2B7C590；`Cooking.html` |
| **烹饪中锁份数**：开火时 `LockedIngredientPortions` = 台面总份数；Running / Paused 每 0.1 秒比对，`CalcWorkbenchPortions` 小于锁定值就 `CancelCookingByIngredientLost`。只许加料，不许取料 | 0x316E414、0x274BA0F、0x274B1A2、0x315F4E0 反汇编 |
| **烹饪不依赖界面**：FSM 在 `Furniture.OnModelCompleted` 打开；`RA_Close` 不发停止 | 0x31722BA、0x2B79800 反汇编 |
| **官方开火链**：`Ac_Cooking_StartCook.SendAction` → `Reducer_Web_Cooking.RA_StartCook`（界面层校验、算时长、发 `ResumeBattleLogic`）→ `EventDispatcherTools.NotifyInstance<CookingStartData>(灶具 id, CookingStart = 17006, {RecipeIds, CookDuration})` → `Furniture.OnCookingStart`（停电拒绝、`ValidateClientRecipeIds` 复核）→ `StartCooking` | 0x2B7E020、0x2B7E7EE、0x316E1A0 反汇编 |
| **通知是同步分发的**：`NotifyInstance` 返回时灶台已经处理完。查不到灶台就静默返回 | 0x25ECE8E、0xC36482 反汇编 |
| **通知签名**：带数据 `static void NotifyInstance<T1>(long id, EnumNotify_Cooking evt, T1 t1, MethodInfo*)`；不带数据 `NotifyInstance(long id, EnumNotify_Cooking evt)`（0x25ECDF0，非泛型）。id 是家具的 `InstanceId`。`CookingStop = 17008` 走不带数据的重载 | dump.cs:18608；0x2B7E915 反汇编 |
| **烹饪时长是界面层算好传给灶台的**：普通模式 `CookDuration = 菜谱.CookTime / 灶台.SpeedRate`（缺省 30 和 1）。灶台侧最终时长 = `max(1.0, (1 − 「烹饪加速」天赋之和) × 传入时长)`。份数不加时 | `CalcCookDuration` 0x2B73BE0；0x316E3C2–0x316E3DC 反汇编 |
| **燃料够不够的判定**（界面层）：`CookType == 1` 且燃料槽数量为 0 就不让开火。灶台不拒绝没燃料的开火，只是开火后立刻转 Paused | 0x2B7E4E1–0x2B7E544；0x274B89D 反汇编 |
| **停电判定**：`CookType == 2` 且 `BattleLogicWorld.PowerManager.IsPowerOff()` → 发一条提示，`State` 保持 Idle | 0x316E2F5、0x316E329 反汇编 |
| **世界暂停是布尔**：`EnumNotify_Lifecycle.PauseBattleLogic = 19003` / `ResumeBattleLogic = 19005` → `BattleLogicWorld.OnPause` / `OnResume`。重复暂停或多余恢复只告警。暂停时主循环提前返回，游戏时间和烹饪都不推进。打开烹饪界面的暂停是无条件的 | 0x31BBFC0、0x31BC6B0、0x31BC8EF、0x2B7B192 反汇编 |
| **点菜谱填装一次一份**：`RA_RecipeClick` → `TryPlanRecipeFill`，每个需求对应一个物品实例。固定菜谱按 configId 选，范围是台面 → 当前页签 → 页签 0 → 其余未锁页签；标签菜谱只看台面和当前页签 | 0x2B7C690、0x2B88A50、0x2B76120 反汇编 |
| **官方选料的准入条件**：`Category == 1`、`CanCook`、`CutProductId <= 0`（大件要先切割）、未 `Locked` | `IsCookableIngredient` 0x2B77580 反汇编 |
| **标签菜谱的标签就是物品的 `SubCategory`**：`TagCombo` 是 `Config_Item.SubCategory` 的多重集，同一个标签出现几次就需要几份。匹配时每个标签都要求「台面上有 ≥ 需要」 | 0x2B734A2；`HasSufficientTags` 0x2B773F0 反汇编 |
| **食材档位按价格分**：按 SubCategory 分组（肉、蛋奶、鱼、蔬、果、调味、菇），比较 `Config_Item.price` 和全局表的 `CookingTier_Price_{组}_{High / Mid_Low}`：不低于 High 是 1 档，中间是 2 档，否则 3 档 | `ResolveIngredientTier` 0x2B82D60 反汇编 |
| **官方标签选料规则**：候选是台面物品、再是背包物品，跳过已锁定的；只看 `SubCategory == 标签`。档位相对菜谱的 `Tier`：先取同档，再取更低档，不取更高档；`Tier == 0` 不限档。同类候选取先遇到的，不看保质期；凑不齐就失败 | `SelectItemsByTagTiered` 0x2B83E40 反汇编 |
| **官方搬运路径**：`ItemManager.OnCookingQuickMoveSilent(itemId, from, to)` = 多用途调味料预拆分 → 先尝试并堆 → `TryQuickMoveItem` → 刷新待领标记。直接调 `TryQuickMoveItems` 会漏掉预拆分、并堆、待领刷新这三步。两个处理函数都不写台面来源记录 | 0x27AE790、0x27C64C0、0x27C6620、0x27B55E0 反汇编 |
| **官方搬运会预拆多次使用的食材**：`ItemManager.TryPreSplitForCooking`（0x27C64C0）在食材「堆叠上限 ≤ 1、不是无限使用、最大使用次数 > 1」时调 `SplitItem(id, 1)` 拆出一个只有 1 次用量的新实例，返回新实例的 id；`CookingQuickMoveCore`（0x2799F10）搬的是返回的那个。所以搬上台面的可能不是记账的那个实例，而是从它身上拆出来的一件 | 0x27C64C0、0x2799F10 反汇编 |
| **`CanMoveAllInto(from, to)`**：把 from 的全部物品逐个模拟放进 to（算负重、逐件摆放），不合并堆叠，任何一件放不下就返回 false | 0x27944D0 反汇编 |
| **关界面不退台面料**；`BenchOrigins`（台面物品来源）只在点菜谱填装时写，界面重开即清空 | 0x2B79800、0x2B7B1AB 反汇编 |
| **可用物品池**：`ItemManager.GetAllAvailableItems` = 目标角色背包 + 同一家庭范围内全部家具包；消费者用 `IsExcludedFromCostPool` 排除上锁的包和 5 类功能容器，灶台台面不在排除名单。陷阱取饵、机器人取料、批量消耗都用这个池；家人取食的入口没有追到 | 0x27A2700、0x27A86A0 反汇编 + xref |
| **菜谱两类**：`Config_CookingRecipe` 要么 `SpecificItems`（1–5 个固定食材），要么 `TagCombo`（1–3 个标签），互斥。旧表快照 493 条：固定 378、标签 114、都没有的 1（黑暗料理） | dump.cs:31522；表快照 2026-09-09 |
| **物品跨容器移动实例 id 不变** | CraftQueue 实证（`ItemData.InstanceId`） |
| **界面画布恒定 1536×864**，不随游戏窗口大小变 | CabinetEverywhere `UI-SPEC.md` §2 几何 |
| **官方烹饪窗口约 1296 像素宽**（10 格背包；12 格背包约 1388）：背包栏由格子决定（格宽 40、间距 6、内边距 10、面板内边距 15），中栏 360，右栏 290，栏间距 20。页面自带整页适配 `createViewportFit`：窗口比「画布宽 − 48」还宽时整页等比缩小（写 `body.style.zoom`），只在窗口 resize 和背包数据更新时重算 | `webui-bag.js` 的 `createViewportFit`、`createGridBag`；`Cooking.html` 的 `.panel`、`.right-panel` |
| **官方烹饪页结构**：三栏——角色背包（页签）/ 烹饪操作台（容量、锅、燃料队列）/ 右栏菜谱书 + 「这一锅」+ 开始烹饪。菜谱行是 `.book-item`（`.book-ico`、`.book-nm`、`.book-cost`、`.st-fill`「填装」或 `.st-ready`「就绪」）。一个菜名对应多条配方时是「同菜合并条目」，显示「N 种配方」，展开后每个变体一行（`.recipe-variants .variant-row`），各带自己的「填装」。烹饪中「开始烹饪」变「停止」；出锅且界面开着时弹 `#modalOverlay`「烹饪完成！」；容量文案「食材已达上限」 | `webui/UI/Cooking/Cooking.html`（`renderRecipeListFromData`、`buildRecipeVariantRows`） |

## 4. 方案取舍（对话定稿）

| 决策点 | 选项与结论 |
|---|---|
| 排队期间食材放哪 | **原地记账、轮到再取**（作者 2026-12-08 审阅后批准）：入队不搬，只把「用哪几件」记进内存；轮到才搬上灶台。否决「锁进工作台抽屉」（不保鲜、烹饪界面看不到、读档有残留）和「锁进灶台台面」（只放得下一道菜）。详见 ADR-0001 |
| 队列怎么驱动灶台 | **直接给灶台发官方的通知**（开火、停止），界面关着也能跑，灶台自己的复核照常生效。否决「驱动官方界面按钮」和「直接写灶台状态」。详见 ADR-0002 |
| 成品去哪 | **队列自己做的成品调用官方领取，进队长背包**。背包放不下时队列暂停、成品留在台面，不掉地上。**玩家手动做的成品队列不碰**。没选「留台面玩家自己收」（失去队列的意义）和「放进冰箱」（要处理页签、容量、保鲜规则，v1 不做） |
| 燃料 | **不自动加**。烧完了队列暂停并提示，玩家加了燃料自动继续。和制作队列「精力不足挂起」同款 |
| 取消正在做的那份 | **二次确认后停火，台面食材退回背包**，已烧的燃料不退（官方「停止」的同款语义）。没选「让它做完」：玩家点取消时通常是想立刻停下 |
| 玩家在官方界面点「停止」停掉了队列这一锅 | **这一份取消，食材退回背包；这个灶台的队列暂停，写明原因。** 面板上可以点「继续」，关掉这个灶台的烹饪界面时也会自动恢复。没选「被打断后自动重做」：玩家刚按了停止，队列马上又开一锅，等于和玩家抢灶台 |
| 队列面板位置 | **屏幕左侧浮层**。放在右侧（制作队列同款）会盖住菜谱书和「排队」按钮，开着面板就没法继续加菜；左侧盖住的是背包区 |
| 菜谱行怎么放下「排队」 | **拉宽菜谱列：290 → 390 像素，行尾并排「填装」「排队」两个文字按钮**（作者 2026-12-08 选定，前提是不超出屏幕）。依据：界面画布恒定 1536 宽；官方烹饪窗口约 1296（10 格背包）到 1388（12 格背包），加 100 仍在上限 1488 以内，不用缩小；背包更宽时官方自带的整页缩放兜底，最坏是略微缩小，不会被裁掉。文字区从约 85 像素变成约 185。原型里另有两种对比没采用：上下叠放（文字区 141，不改官方布局）、图标按钮（124，要把官方「填装」换成图标） |
| 标签菜谱 | **v1 支持**，选料口径对齐官方。标签菜谱占两成多，不支持的话使用面太窄 |
| 入队时食材不够 | **不让加**（和制作队列一致）。没选「允许超排、缺的挂着」 |
| 挂起的任务会不会卡住后面的 | **不会**。缺食材的任务标红挂在一边，队列跳过它继续做下一份（制作队列同款） |

## 5. 设计（How）

### 5.1 数据模型（mod 侧，会话内存，不进存档）

```
CookTask {
  int TaskId;
  int RecipeId;                     // Config_CookingRecipe.ID
  string DishName; int IconId;
  int Left;                         // 剩余份数
  int Total;                        // 总份数
  TaskStatus Status;                // Queued / Cooking / Blocked / Done
  string BlockedReason;
  List<List<long>> ReserveGroups;   // 每份一组，组内是这一份记账的食材实例 id（物品仍在原处）
}
StoveQueue {                        // 每个灶台一条
  long FurnitureId;                 // 灶台家具实例 id = 台面主人 id
  List<CookTask> Tasks;
  string PauseReason;               // 整队暂停原因；空 = 没暂停
}
QueueState.ReservedItemIds          // 所有灶台、所有任务的记账并集
```

- `ReserveGroups` 的结构和制作队列一致。区别是制作队列的实例已经搬进抽屉，这里的实例还在原来的容器里。
- 记账按实例 id 记。物品跨容器移动 id 不变，所以玩家把记账的食材从柜子拖进背包，账不会错。按使用次数计量的食材（盐、酱油、冷冻肉这类一个实例有多次用量），同一个实例 id 可以出现在好几份的组里。

### 5.2 入队与记账

1. 玩家在菜谱书某一行点「排队」。每点一次是 1 份；同一个菜谱已经有排队中的任务，就给那个任务加 1 份。
2. C# 侧 `Enqueue(recipeId)`：
   - **菜谱能不能在这个灶台做**：不是黑暗料理、已解锁、在灶台的 `AllowedRecipes` 里、食材件数不超过 `MaxFoodCount`。任何一条不满足，这一行不显示「排队」按钮。「已解锁」直接用官方页面自己的判断（菜谱行的 `craftLocked`），后两项由 C# 判定后随快照发给页面。
   - 为这 1 份选料（§5.3），只在没被记账的食材里选。选不齐就拒绝，飘字「食材不足，无法加入（缺：鱼）」。
   - 建任务或加份数，记账并集重建。
   - 飘字「已加入烹饪队列：香煎鱼（食材已记账，还在原处）」。
3. 食材不移动。

**记账不变量**：任何时刻，所有任务记账的实例两两不同；新入队只能从池子里没被记账的食材里选。所以「只有一份食材」时，第一份入队就把这份食材记走，之后不管它在冰箱里排队还是已经下锅，第二份都选不到，会被拒绝。

### 5.3 选料口径

- **取料池**：队长背包 → 家中储物容器（柜子、冰箱）。容器清单用官方 `AgentManager.GetFurnituresWithBag(homeMapId, true, false, false)` 枚举，排除非储物的功能包和功能家具——名单取制作队列 `MaterialPicker` 和 CabinetEverywhere 的实证清单（无人机货舱与中控台、备料格、材料堆、围栏、吊篮、门窗床、垃圾桶、厨房电器与机器功能槽、酿酒桶等），另外烹饪家电（`Config_Furniture.CookFurnitureID > 0`）和堆肥箱（`CompostConfig.IsCompostBin`）一律不收。任何灶台的台面都不参与（前台工作区保护，制作队列同款裁定）。
- **准入条件**（官方填装同款）：`Category == 1`、`CanCook`、`CutProductId <= 0`、未 `Locked`。另外已变质的食材不选（有过保质期、剩余为 0）——官方填装不看这一条，队列自己加的，免得把一道菜做废。
- **固定菜谱**（`SpecificItems` 非空）：每个 configId 取 1 个实例。
- **标签菜谱**（`TagCombo` 非空）：`TagCombo` 里每个标签就是物品的 `SubCategory`，每个标签取 1 个 `SubCategory` 相等的实例。档位规则对齐官方：相对菜谱的 `Tier`，先取同档，没有再取更低档，不取更高档；`Tier == 0` 不限档。档位按价格分（§3）。同类候选里优先剩余保质期最短的。
- **粒度**：只选堆叠数等于 1 的实例。官方按整实例消耗，一堆 3 个的食材下锅会整堆被吃掉。因为大堆凑不齐时提示「有食材是整堆的，先拆堆再排队」（制作队列同款）。
- 同一个实例在同一份里只用一次。
- **按使用次数计量的食材可以多份共用**：盐、酱油、冷冻肉这类 `ItemData.UseTimes > 1` 的实例，一份菜用一次，一个实例最多能供几份由它的剩余使用次数决定；别的任务已经占用的次数也算在内。不这样的话一包盐只能排一份菜。

### 5.4 派发（runner，0.5 秒节流轮询；完成检测走帧级快通道）

对每个灶台队列，依次检查：

**前置条件**（不满足就等待或挂起，原因写进面板）

0. 这个灶台上有本队列做完、因为背包满还没领走的成品 → 先重试领取（§5.5）。领不动就继续挂起，不往下派发。
1. 灶台还在（`AgentManager.GetAgent(furnId)` 仍是带 `CookingComponent` 的家具）。不在了 → 任务 Blocked「灶台已拆除」，这种任务只能取消。
2. **`CookingComponent.State == Idle`，这是硬条件。** 灶台收到开火通知不检查自己忙不忙，往正在做的灶台发通知会冲掉那一锅。不是 Idle 又不是本队列在制 → 等待（玩家在前台用这个灶台）。
3. **台面是空的。** 台面上有东西，不管是玩家放的食材、玩家手动做的成品，还是别的什么，一律整队挂起「台面有物品，清空后继续」，队列不碰。
4. 供热正常：燃料型灶台 `CookType == 1` 且燃料槽数量为 0 → 整队挂起「燃料不足」；电力型 `PowerManager.IsPowerOff()` → 整队挂起「停电」。
5. 取第一个 `Queued` 的任务（跳过 `Blocked` 的）。它的记账实例必须都还在；有丢失就给剩余份数重选一次，选不齐 → Blocked「食材不足（缺：鱼）」。

**步骤**

- **搬上台面**：逐件走官方的烹饪搬运路径 `ItemManager.OnCookingQuickMoveSilent(itemId, from, to)`（私有实例方法，interop 可达），`from` 是这件食材当前所在的容器。这样预拆分、合并、待领刷新都和官方一致。官方搬运对多次使用的食材会先拆出一件再搬，所以搬完不去看记账的 id 在不在台面上，而是看台面上实际多出来的物品：每个记账 id 对应多出一件同配置的物品就算到位。把这些实际 id 记下来，后面的退回、收尾、「是不是被人取走」的判断都用实际 id。有没到位的把已搬的退回原处，任务 Blocked「食材搬不上台面」。
- **防黑暗料理**：开火前用灶台自己的校验 `Furniture.ValidateClientRecipeIds([RecipeId], 台面物品, 灶台配置)` 复核，结果里必须有这个菜谱。没有就把食材退回原处，任务 Blocked「灶台不认这组食材」。
- **开火**：`CookingStartData { RecipeIds = [RecipeId], CookDuration = 菜谱.CookTime / 灶台.SpeedRate }`（`SpeedRate` 不大于 0 时按 1），调 `EventDispatcherTools.NotifyInstance<CookingStartData>(furnId, EnumNotify_Cooking.CookingStart, data)`。只送一个菜谱，所以不涉及多锅。
- **核对开火结果**：通知是同步的，返回后立刻读。`State == Running` 且 `MatchedRecipeId == RecipeId` 才算成功，任务转 Cooking。`State` 还是 Idle 就是灶台拒绝了：退回食材，再按 §5.4 第 4 条判断是停电还是别的原因。`MatchedRecipeId` 是 100（黑暗料理）就立刻发停止通知，退回食材，任务 Blocked「灶台把这道菜判成了黑暗料理」。

### 5.5 完成收尾

- **只认自己做的**：队列只处理「本队列在这个灶台上派发的那一份」。其它任何出锅（玩家手动做的、读档前留下的）都不收。
- **检测**：在制任务的灶台 `State` 从 Running / Paused 回到 Idle（帧级轮询，完成帧立即收尾）。
- **正常出锅**（`HasPendingProduct == true`）：先看背包放不放得下台面上的全部物品（`ItemManager.CanMoveAllInto(furnId, 背包主人)`）。放得下 → 调官方 `Furniture.DoCookingProductPickup()`；放不下 → 整队挂起「背包已满」，成品留在台面，不掉地上。
- **收尾**：核验台面已空。任务 `Left--`；大于 0 → 回 Queued；等于 0 → Done 出队。
- **被打断**（回到 Idle 但没有待领成品，且台面上属于这一份的食材缺了）：烹饪中有人从台面取走了食材，官方已自动停火。把台面上剩下的本份食材退回背包（`TryReturnCookingIngredientToBag`），任务 Blocked「烹饪被打断：食材被取走」，之后按 §5.7 自动恢复。
- **玩家手动停止**（回到 Idle、没有待领成品、本份食材一件不少）：玩家在官方界面点了「停止」。按 §5.6「手动停止」处理。
- **官方成品弹窗**：队列任务出锅时如果界面开着，官方会弹「烹饪完成！」。js 检测到 `#modalOverlay` 出现就关掉它（制作队列同款处理）。

### 5.6 取消与手动停止

**在队列面板取消**

- 排队中 / 挂起：直接出队，释放记账。飘字「已取消，食材没动过」。
- 正在做：行内二次确认「再点一次确认停火（已烧的燃料不退）」→ `NotifyInstance(furnId, EnumNotify_Cooking.CookingStop)`（官方会先结算已烧的燃料）→ 等 `State` 回到 Idle → 台面上属于这一份的食材用 `TryReturnCookingIngredientToBag` 退回背包，背包放不下就留在台面并提示 → 出队。停止通知是同步的：返回时灶台已经空闲，燃料烧完、正在暂停中的锅也能停。
- 刚出锅、还没领取的那一份不能取消，飘字「这一份刚出锅，领取后才能取消」。

**玩家在官方界面点「停止」**

- 这一份取消：食材退回背包，任务份数减一（减到 0 就出队）。它不算队列做完的一份，不计入 `done`。
- 这个灶台的队列暂停，原因写「你手动停止了这一锅」。面板的暂停提示条上有一个「继续」按钮；玩家关掉这个灶台的烹饪界面时也自动恢复。
- 飘字「这一份已停止，食材退回背包」；背包放不下、有食材留在台面上时改飘「这一份已停止，有食材留在灶台台面（背包放不下）」。这里不再另发「队列已暂停」。

### 5.7 挂起与恢复

| 类型 | 原因 | 恢复 |
|---|---|---|
| 整队暂停（`PauseReason`） | 燃料不足 / 停电 / 背包已满 / 台面被占用 | 每轮轮询检查，条件解除自动继续 |
| 整队暂停 | 玩家手动停止了这一锅 | 点面板上的「继续」，或关掉这个灶台的烹饪界面 |
| 单任务挂起（`Blocked`，标红，不挡其它任务） | 食材不足 / 烹饪被打断 | 每隔 2 秒试一次重新选料，成功就回 Queued；玩家也可以取消 |
| 单任务挂起（`Blocked`，标红，不挡其它任务） | 食材搬不上台面 / 灶台不认这组食材 / 判成黑暗料理 / 灶台拒绝开火 | 不自动重试，等玩家取消 |
| 不可恢复 | 灶台已拆除 | 只能取消 |

轮询顺序：在制收尾 → 恢复挂起的任务 → 检查整队暂停 → 派发下一份。

「食材搬不上台面」「灶台不认这组食材」「判成黑暗料理」「灶台拒绝开火」这几种挂起不自动重试：搬运或校验失败是持续性的，重选一次食材也还是搬不上去，每半秒重试一次只会来回翻、重复飘字。

灶台上的任务全部出队后，自动原因的暂停（燃料不足、停电、背包已满、台面有物品）随之清掉；「手动停止」保留到玩家点「继续」或关掉界面。

### 5.8 与官方界面并行

- 官方前台烹饪零改动。玩家可以在同一个灶台手动做菜：队列只在这个灶台 Idle 且台面空的时候才派发，台面上有玩家放的东西就不动。
- 玩家手动做菜用掉了记账的食材，对应任务到 §5.4 第 5 步会发现并重选；选不齐就挂起。不拦截。
- **世界暂停**：打开烹饪界面会暂停世界，暂停时烹饪计时也停。所以界面开着的时候队列照常派发、照常收尾，并且在下面两个时刻补发一条官方的 `ResumeBattleLogic`（等同玩家在界面里点了开始烹饪之后的状态）：
  1. 烹饪界面从关着变成开着，而此时有队列在制；
  2. 队列在界面开着的时候刚开火（玩家开着界面点「排队」，或者点了「继续」之后）。

  只在这两个时刻补发，平时不去碰世界的暂停状态，免得误恢复别的原因造成的暂停（愿望、结算、制作完成弹窗）。关界面时官方自己会处理，队列不管。

### 5.9 UI

界面、文案、各状态的样子见原型 `design-proto/cook-queue-panel.html`。要点：

- **注入位置**（`iframe#Cooking`）：
  - 菜谱书标题行右侧一个小胶囊「队列 N」，点击开关队列面板。
  - **菜谱列加宽到 390 像素**：往页面注入一条样式，覆盖官方的 `.right-panel { width: 290px }`，限定在非火锅视图（火锅视图官方自己用 340，本 mod 不支持火锅）。加宽之后要往页面派发一次 `resize` 事件，让官方的整页适配重新量一次，否则它还按旧宽度判断要不要缩小。
  - 行尾并排两个文字按钮：官方的「填装 / 就绪」标签不动，「排队」紧挨其后。「排队」是白色描边的小按钮，和金色的「填装」区分开。「同菜合并条目」只在展开后的变体行上放按钮（见下）。
  - 队列面板：屏幕左侧浮层，盖住的是背包区，菜谱书和「排队」按钮始终露在外面。
- **两个取数口**：
  - 当前打开的是哪个灶台：界面状态 `State_Web_Cooking.CurrentFurnitureId`。
  - 某一行是哪个菜谱：官方页面把当前菜谱列表存在页面的全局变量 `State.lastRecipes`，和 `#recipeList` 里的 `.book-item` 按下标一一对应。界面每次重绘菜谱列表后，「排队」按钮按当前下标重新取。
- **「同菜合并条目」**（一个菜名对应多条配方，官方显示「N 种配方」，点一下展开）：折叠的那一行不放「排队」按钮；展开后每个变体行行尾各放一个，入队的是那一条配方。玩家选哪条就排哪条，队列不替玩家挑变体。变体行和配方的对应关系取页面函数 `parseRecipeVariants(State.lastRecipes[i])`。不同变体算不同的任务，不合并。
- **面板内容**：灶台状态条（燃料余量或电力状态，「正在做：菜名 百分比」/「灶台空闲」/「成品待领取」）；整队暂停提示条（原因是手动停止时带「继续」按钮）；任务列表；底部一行「记账食材 N 件，都还在原处」。
- **任务行**：图标 + 菜名 + 「第 N / M 份」+ 状态 + 取消键。排队中的行写出「记账：鱼、盐」，让玩家知道哪几件被占了。制作中的行有进度条。
- **状态文案**：排队中 / 烹饪中 / 已挂起 + 原因；整队暂停的原因单独一条提示。
- **取消**：排队中和挂起的直接取消；正在做的要在行内再点一次确认。
- **空状态**：「队列为空。在菜谱书点『排队』，关掉界面也会继续做。」
- **飘字**：走官方 `Ac_PopText_AddPopText` 通道，入队成功和失败、挂起原因、取消结果都有即时反馈。
- **通道和渲染纪律**照搬制作队列：WebView `ExecuteJavaScript` 用带回调的重载；js 的命令经 drain 队列回传 C#；快照签名变化才推送，制作中的进度条由 js 本地推进。
- **快照 JSON**（C# → js）：

```
{"stove":{"heat":"fuel","heatPct":80,"phase":"cooking","cooking":"香煎鱼","progress":45},
 "supported":true,"pause":"","resume":false,"reserved":3,"done":7,"allowed":[7101,7102],
 "tasks":[{"id":1,"name":"香煎鱼","icon":7101,"left":2,"total":3,"status":"queued","reason":"","inged":["鱼","盐"]}]}
```

  `supported` 为 false 表示这个灶台不是普通模式（火锅、口粮压制机），页面撤掉全部注入元素和样式；`status` 取值 queued / cooking / blocked；`phase` 取值 idle / cooking / done；`heat` 取值 fuel / power；`resume` 为 true 时暂停提示条上显示「继续」按钮；`done` 是这个灶台上队列做完的份数（只增不减），页面用它判断「刚有一份出锅」来关掉官方成品窗；`allowed` 是这个灶台上可以排队的菜谱 id 列表（已解锁之外的三项条件由 C# 判定，界面上未解锁的行由页面的 `craftLocked` 判定），页面只给列表里的菜谱画「排队」按钮。

### 5.10 生命周期与还原

- 队列和账本都是会话内存。读档、切档（检测到 `BattleLogicWorld` 实例重建）就清空。食材从来没离开原位，没有残留。
- 清空时正在做的那一锅由官方存档恢复，照常做完，成品留在台面上，玩家用官方方式领取（队列不代收）。
- 停用、卸载 mod 同上，零残留。
- ModCenter 启停键 `General / Enabled`，和制作队列一致：false 时不注册帧循环，零行为。

## 6. 约束

- 行数上限：后端模块 500 行，工具模块 300 行。预计模块：
  - `CookQueuePlugin`：入口、配置、帧循环注册。
  - `QueueState`：任务和记账模型、快照 JSON。
  - `IngredientPicker`：选料、记账、池枚举。
  - `StoveRunner`：派发、收尾、取消、手动停止、挂起恢复。
  - `CookQueueUi` + `cookqueue.page.js`：注入和面板。
- 套件红线：不改存档、不改游戏文件、不动官方前台烹饪。
- 回调里不改数据：完成检测只置标志，处理放到下一帧的轮询里。Reducer 只读不写。
- 版本敏感点：通知枚举值、`CookingStartData` 的字段、`OnCookingQuickMoveSilent` 和 `ValidateClientRecipeIds` 两个私有方法、烹饪界面开关的检测。全部有轮询兜底；挂钩点和依赖的私有成员要登记到 `suite/tools/gamekb/moddeps.json`。
- 表数据是旧快照，`MaxFoodCount`、`AllowedRecipes`、档位价格线等数值在实现时以运行时配置为准，不写死。

## 7. 留给 builder 的事

每一条动手前先在实机核实，再写进 `DESIGN.md`。

1. **实机跑通开火**：界面关着时直接发 `CookingStart` 能否正常开火、计时、出锅。FSM 在 `OnModelCompleted` 打开，要确认灶台所在地图的正常状态下它一直是打开的。
2. **整实例消耗**：按反汇编，一堆多件的食材下锅会整堆被吃掉。实机确认一次，再定「只选堆叠数 1 的实例」这条规则会不会误伤常见的可堆叠食材（比如能堆叠的蔬菜）。如果常见食材本来就堆叠，这条规则要让很多人没法用，得换成「搬运前先拆出一个」。
3. **防黑暗料理**：`ValidateClientRecipeIds` 的调用方式和参数（台面物品列表怎么取、灶台配置怎么取）；标签菜谱按官方档位规则选出来的食材能不能稳定过校验。官方填装自己也会复核，不过就换候选重选，最多 6 轮；队列照这个做。
4. **世界暂停**：实机确认 §5.8 两个时刻补发 Resume 之后，关界面时世界仍在运行，并且不会误恢复别的原因造成的暂停（愿望、结算、制作完成弹窗）。兜底是不补发，面板提示「世界已暂停，烹饪计时暂停」。
5. **成品弹窗压制**：界面开着时队列任务出锅，官方弹窗在结果之后 350 毫秒出现，自动领取比它早。确认弹窗出现即关不掉东西、不卡输入。
6. **搬运路径**：`OnCookingQuickMoveSilent` 是私有实例方法，确认 interop 可达、调用后物品到位且官方侧状态正常。
7. **手动停止的判定**：「本份食材一件不少」和「缺了」两种情形实机各走一遍，确认能分清玩家点停止和有人取走食材。
8. **加宽后的实机核对**：菜谱列 390 像素时官方窗口不触发整页缩放（10 格和 12 格背包各看一次）；注入样式后派发 `resize`，整页适配确实重算；火锅视图、新手引导遮罩、成品弹窗的位置不受影响。
9. **csproj / modcenter.json / release.ps1 骨架**对齐套件现有 mod（制作队列为模板）；挂钩点登记 `moddeps.json`。
