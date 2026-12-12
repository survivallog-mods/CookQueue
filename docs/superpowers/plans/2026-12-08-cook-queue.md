# CookQueue 烹饪队列 实现计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 烹饪界面的菜谱书可以「排队」，关界面后队列逐份驱动灶台，成品出锅后自动归置；入队不搬食材只记账，燃料不足、停电、缺食材、背包满时挂起，恢复后自动继续。

**Architecture:** 四层，全部是会话内存，不打 Harmony 补丁。`IngredientPicker` 按官方口径选料并记账（不搬东西）；`StoveOps` 把官方接口包成几个动作（搬运、校验、开火、停止、领取、退回）；`StoveRunner` 是帧轮询的串行状态机，每个灶台一条队列；`CookQueueUi` 往官方烹饪页注入「排队」按钮、队列面板，并把菜谱列加宽到 390 像素。

**Tech Stack:** BepInEx IL2CPP（net6.0）+ Il2CppInterop + HotUpdate interop；界面注入照制作队列的通道（Vuplex WebView `ExecuteJavaScript` 带回调重载 + drain 命令队列）。

**Spec:** `docs/superpowers/specs/2026-12-06-cook-queue-design.md`（v1.1，设计已批准）。决策依据：`docs/adr/0001-ingredients-stay-in-place-with-ledger.md`、`docs/adr/0002-drive-stove-via-vanilla-instance-notify.md`。界面与文案照原型 `design-proto/cook-queue-panel.html`。

## Global Constraints

- 引用路径：`E:\SteamLibrary\steamapps\common\Survival Log\BepInEx\{core,interop}\`（csproj HintPath 照抄 `CraftQueue/SurvivalLog.CraftQueue/SurvivalLog.CraftQueue.csproj`）。本 mod 不需要 `0Harmony`。
- csproj：`net6.0`、`AssemblyName` 和 `RootNamespace` 都是 `SurvivalLog.CookQueue`、`Nullable=disable`、`DebugType=embedded`。`<Version>` 由作者定，计划里只占位。
- 插件标识：Guid `com.local.survivallog.cookqueue`，Name `CookQueue`，ModCenter 显示名「烹饪队列」。清单用 mcSpec 3（套件现行约定：不写 `id` / `en` / `suite`，GUID 取插件元数据）。
- 正式配置只有一键 `[General] Enabled`（默认 true；false = 不注册帧循环、零行为，只打一条 `Enabled=false` 的日志，和制作队列一致）。开发期 Task 2–7 临时加一个点检入口 `[Dev] SelfTestRecipe`（int，默认 0 = 关；非 0 时同时充当点检用的菜谱 id），Task 8b 删掉。
- 红线（spec §2 反目标、§6）：不改存档、不改游戏文件、不动官方前台烹饪；不在官方回调和 Reducer 里改数据；队列和账本只在内存。
- 行数上限：每个 C# 模块 ≤500 行，工具模块 ≤300 行。单文件单职责。
- 取证基线 gamekb `2026-12-05_27111138`。计划里点名的私有成员都靠 interop 直调（套件已有先例），收尾任务统一登记 `moddeps.json`。
- 验证方式：构建看退出码——`"E:/Game/Mod/survivallog-mods/sdk/dotnet/dotnet.exe" build "E:/Game/Mod/survivallog-mods/CookQueue/SurvivalLog.CookQueue" -c Release > build.log 2>&1; echo $?`（不许接管道，退出码会被吃掉）。功能靠实机点检：游戏日志前缀 `[CookQueue.<模块名>]`，每个点检步骤写明看哪几行日志。
- 游戏单实例红线：作者在玩时不启动、不杀游戏进程；需要实机时先征得作者同意。
- 代码：无明确要求不写注释、不写测试；取证结论和实现取舍写进 `SurvivalLog.CookQueue/DESIGN.md`。每个任务同步改 `DESIGN.md`。
- 提交：只在作者指示时、只在任务边界提交，格式 `<type>：<描述>`；`git add` 写明确文件清单，不用 `-A`。

## Review Focus

spec 隐含、但没有单独步骤去验的五种情况；每条已归到对应任务的点检步骤。

1. **灶台正忙时队列开火会把在做的锅冲掉**（灶台收到通知不检查忙闲）→ Task 5 Step 7 第 ④ 项
2. **菜谱过不了灶台校验时会被做成黑暗料理**（校验全拒也照样开火）→ Task 4 Step 4 第 ② 项
3. **背包满了成品掉在地上**（官方领取在背包满时会丢在家具脚下）→ Task 5 Step 7 第 ③ 项
4. **读档后台面上留下的成品被队列代收**（只认自己做的）→ Task 5 Step 7 第 ⑤ 项
5. **一堆多件的食材被整堆吃掉**（官方按整实例扣）→ Task 3 Step 7 第 ④ 项

---

### Task 1: 项目骨架（可加载的空 mod）

**Files:**
- Create: `SurvivalLog.CookQueue/SurvivalLog.CookQueue.csproj`
- Create: `SurvivalLog.CookQueue/CookQueuePlugin.cs`
- Create: `SurvivalLog.CookQueue/modcenter.json`
- Create: `SurvivalLog.CookQueue/DESIGN.md`
- Create: `SurvivalLog.CookQueue/CHANGELOG.md`

**Interfaces:**
- Produces: `public sealed class CookQueuePlugin : BasePlugin`，常量 `Guid = "com.local.survivallog.cookqueue"`、`Name = "CookQueue"`、`Version`（与 csproj 一致）；`internal static ManualLogSource Log`；`internal static ConfigEntry<bool> CfgEnabled`
- Produces: `internal sealed class QueueTicker : MonoBehaviour`，`public void Update()`。本任务里是空壳；Task 5、Task 6 分别往里加 `StoveRunner.FastPoll()` 和 `CookQueueUi.FastPoll()`

- [ ] **Step 1: 建 csproj**——照抄制作队列的 csproj，去掉 `0Harmony` 引用，改程序集名和命名空间，`<Version>` 占位 `0.1.0`；`EmbeddedResource` 本任务只有 `modcenter.json`
- [ ] **Step 2: 建 modcenter.json**——mcSpec 3，UTF-8 无 BOM，不写 `id` / `en` / `suite`；`display`「烹饪队列」、`summary` 一句话（烹饪任务排队后台执行，成品自动进背包）、`usage` 两段（「怎么用」三条、「提示」三条，内容取 spec §2 和原型横幅）、`groups: []`
- [ ] **Step 3: 建 CookQueuePlugin.cs**——`Load()`：绑定 `CfgEnabled` → 赋 `Log` → `Enabled` 为 true 时 `ClassInjector.RegisterTypeInIl2Cpp<QueueTicker>()` 并挂到常驻 GameObject 上 → 打一条 `[CookQueue] ticker ready`；`Enabled` 为 false 时打一条后直接返回
- [ ] **Step 4: 建 DESIGN.md**——功能定位一段、机制链（spec §5.4–§5.8 各一行）、指向 spec 和两份 ADR；CHANGELOG.md 空壳
- [ ] **Step 5: 构建**——命令见 Global Constraints，Expected: 退出码 0，0 error
- [ ] **Step 6: 实机点检**——dll 放进游戏 `BepInEx/plugins/`，启动进存档：日志有 `[CookQueue] ticker ready`；把 Enabled 改成 false 再启动：除了一行 `[CookQueue] Enabled=false，本会话不加载` 之外，没有任何 `[CookQueue]` 开头的日志
- [ ] **Step 7: Commit** `feat：CookQueue 项目骨架（插件壳+ModCenter 清单）`

### Task 2: 队列模型与快照

**Files:**
- Create: `SurvivalLog.CookQueue/QueueState.cs`
- Modify: `SurvivalLog.CookQueue/DESIGN.md`（数据模型节）

**Interfaces:**
- Produces:
  - `public enum TaskStatus { Queued = 0, Cooking = 1, Blocked = 2, Done = 3 }`
  - `public sealed class CookTask`：`int TaskId; int RecipeId; string DishName = ""; int IconId; int Left; int Total; TaskStatus Status; string BlockedReason = ""; readonly List<List<long>> ReserveGroups`
  - `public sealed class StoveQueue`：`long FurnitureId; readonly List<CookTask> Tasks = new(); string PauseReason = ""; int Done; int[] Allowed = new int[0]`
  - `public struct StoveView`：`string Heat; int HeatPct; string Phase; string Cooking; int Progress; bool Supported`
  - `static class QueueState`：`Dictionary<long, StoveQueue> Stoves`；`HashSet<long> ReservedItemIds`；`StoveQueue Stove(long furnitureId)`（没有就建）；`StoveQueue Find(long furnitureId)`；`int Add(StoveQueue stove, CookTask t)`；`bool Remove(long furnitureId, int taskId)`；`void SyncReservedIds()`；`void ClearAll()`；`string SnapshotJson(long furnitureId, in StoveView view, Func<long, string> itemName)`
- 调用约定：`ReserveGroups` 每份一组，按入队顺序排；`Cooking` 的任务不改 `ReserveGroups`，出锅收尾时才移走第一组。按使用次数计量的食材（`UseTimes > 1`，比如盐、酱油、冷冻肉），同一个实例 id 可以出现在好几份的组里。`SyncReservedIds()` = 所有灶台所有任务的所有组求并集，任务增删或 `ReserveGroups` 变动后必调

- [ ] **Step 1: 实现模型与集合操作**——`Remove` 出队后调 `SyncReservedIds()`；`ClearAll` 清两个集合并把自增 id 归 1
- [ ] **Step 2: 实现 `SnapshotJson`**——手写拼接，不用序列化库；中文原样，引号和反斜杠转义。字段和取值照 spec §5.9：`supported`（照抄 `view.Supported`）、`stove{heat,heatPct,phase,cooking,progress}`、`pause`、`resume`（`PauseReason == "手动停止"` 才是 true）、`reserved`（`ReservedItemIds` 里 `itemName` 不为空的件数；`itemName` 对已经不存在的物品返回 null）、`done`（`stove.Done`）、`allowed`（`stove.Allowed`）、`tasks[{id,name,icon,left,total,status,reason,inged}]`。`status` 写 queued / cooking / blocked；`inged` 是第一组里每件物品的名字（`itemName(instanceId)`），由调用方判断物品是否还在
- [ ] **Step 3: 构建**——Expected: 退出码 0
- [ ] **Step 4: 实机点检**——`QueueTicker.Update` 里临时加：烹饪界面第一次打开时，建 2 条假任务并打印一次 `SnapshotJson`。Expected: 日志里 JSON 结构完整，能用 JSON 解析器原样解析。点检后删掉临时代码
- [ ] **Step 5: Commit** `feat：队列数据模型与快照序列化`

### Task 3: 选料器

**Files:**
- Create: `SurvivalLog.CookQueue/IngredientPicker.cs`
- Modify: `SurvivalLog.CookQueue/DESIGN.md`（选料节）

**Interfaces:**
- Produces:
  - `public enum PickFail { None = 0, Shortage, BigStack }`
  - `static class IngredientPicker`
    - `bool StoveAllows(int recipeId, Config_FurnitureCook cookCfg)`
    - `int NeedCount(int recipeId)`
    - `int[] AllowedRecipes(Config_FurnitureCook cookCfg)`
    - `List<List<long>> Pick(int recipeId, int portions, IDictionary<long, int> claimed, out PickFail fail, out string missingText)`
    - `List<long> CollectOwners()`
    - `string ItemName(long instanceId)`
- `Pick` 不改任何游戏状态，也不登记账本，登记由调用方做。成功时返回 `portions` 组，每组是该份要用的实例 id；失败时返回空表并给 `fail`、`missingText`。`claimed` 是每个实例已经被别的任务占用的次数：单次用量的食材被占过就不能再用；多次使用次数的食材，`claimed` 加上本次占用的次数不能超过它的 `UseTimes`。

- [ ] **Step 1: 实现取料池**——`CollectOwners()` 顺序：`ActionDispatcher.GetLeadingRoleAgentId()` → `AgentManager.GetFurnituresWithBag(am.GetHomeMapId(), true, false, false)` 里 `Config_Furniture.BagId > 0` 的家具，再排除非储物的功能包和功能家具：`BagId` 在 {1008, 1009, 1010, 2003, 3001, 1050, 1060, 1014, 10001, 10004, 5001–5009, 5011, 5014, 5015, 5017, 5020, 115004} 里的不收；`Furniture.AgentConfigId` 在 {313, 80033, 80164, 1024–1028, 42033, 66196, 330, 384, 389, 9126} 里的不收；`Config_Furniture.CookFurnitureID > 0` 的（烹饪家电）不收；`CompostConfig.IsCompostBin(AgentConfigId)` 为真的（堆肥箱）不收。名单来自制作队列的 `MaterialPicker` 和 CabinetEverywhere 的实证清单；5 秒缓存。灶台台面一律不进池
- [ ] **Step 2: 实现准入过滤**——物品可选的条件：`Config_Item.Category == 1`、`CanCook`、`CutProductId <= 0`、`ItemData.Locked == false`、`ItemCount == 1`、没变质（`ItemData.OriginalTimeLeft > 0 && ItemData.TimeLeft <= 0` 是有过保质期但已过期，不选——这条是推断，点检第 ⑤ 项核实），且占用不超量（`claimed[id]` 加上本次 `Pick` 已经占用它的次数，小于这件食材的容量；容量 = `max(1, ItemData.UseTimes)`）
- [ ] **Step 3: 实现固定菜谱选料**——`Config_CookingRecipe.SpecificItems` 每一项取 1 件 `ItemConfigId` 相等的实例；同类候选里 `ItemData.TimeLeft` 小的优先（`TimeLeft <= 0` 当作不坏，排最后）
- [ ] **Step 4: 实现标签菜谱选料**——`TagCombo` 每一项取 1 件 `Config_Item.SubCategory` 等于该标签的实例。食材档位 = `(int)CookingTierResolver.ResolveIngredientTier(cfg)`（NA=0、High=1、Mid=2、Low=3）。菜谱 `Tier` 不是 0 时只取档位编号 ≥ `Tier` 的（先同档，再更低档，不取更高档，NA 也不要）；`Tier` 是 0 时不限档。同一档里 `TimeLeft` 小的优先
- [ ] **Step 5: 实现失败分类和辅助方法**——某个需求没有可选实例：池里有对的东西但都是 `ItemCount > 1` 的堆 → `BigStack`；否则 `Shortage`。`missingText`：固定需求写食材名（顿号连接），标签需求写「符合标签的食材」。`NeedCount` = `SpecificItems.Count + TagCombo.Count`。`StoveAllows` = 菜谱 id 不是 100（黑暗料理，不是一道可以排的菜）、`cookCfg.AllowedRecipes` 含该 id、且 `NeedCount <= cookCfg.MaxFoodCount`。`AllowedRecipes` 遍历 `ConfigManager._Config_CookingRecipe_Dict` 过滤后按 id 升序
- [ ] **Step 6: 构建**——Expected: 退出码 0
- [ ] **Step 7: 实机点检**——临时入口里（烹饪界面第一次打开时）：对 `SelfTestRecipe` 指定的菜谱（它不是有效菜谱 id 时，退回 id 最小的固定菜谱，并在日志里写明用的是哪个）和 id 最小的标签菜谱各跑一次 `Pick(…, 2, new HashSet<long>(), …)`，打印选中的物品名、所在容器、`TimeLeft`、档位。Expected：①固定菜谱选出的两份互不重复，快坏的排在前面；②标签菜谱选出的都是同档或更低档，没有更高档；③把其中一种食材全拿走再开界面 → `Shortage`、`missingText` 正确；④池里只留一堆 3 个的同种食材 → `BigStack`（Review Focus 5；旧表快照里可烹饪食材的堆叠上限都是 1，摆不出这个场景就记为无法实测）；⑤柜子里放一件已过期的食材 → 它没被选中。点检后删掉临时代码
- [ ] **Step 8: Commit** `feat：选料器（官方口径+记账排除+档位规则）`

### Task 4: 灶台接口封装

**Files:**
- Create: `SurvivalLog.CookQueue/StoveOps.cs`
- Modify: `SurvivalLog.CookQueue/DESIGN.md`（灶台接口节）

**Interfaces:**
- Consumes: `IngredientPicker.Pick`（Task 3，点检时用）
- Produces: `static class StoveOps`
  - `Furniture FindStove(long furnitureId)`
  - `CookingComponent Comp(Furniture f)`
  - `Config_FurnitureCook CookCfg(CookingComponent c)`
  - `List<ItemData> Bench(Furniture f)`（托管的 `List<ItemData>`，逐个拷出来，不留 il2cpp 列表引用）
  - `bool HeatOk(CookingComponent c, Config_FurnitureCook cfg, out string pauseReason)`
  - `int FuelPercent(CookingComponent c)`
  - `float CookDuration(int recipeId, Config_FurnitureCook cfg)`
  - `bool MoveToBench(long furnId, List<long> ids, Dictionary<long, long> origOwner, out List<long> benchIds)`（`benchIds` 是真正上了台面的实例 id）
  - `bool MoveBack(long furnId, IEnumerable<long> ids, Dictionary<long, long> origOwner)`
  - `bool Validate(Furniture f, int recipeId, Config_FurnitureCook cfg)`
  - `bool Start(Furniture f, int recipeId, float cookDuration, out bool dark)`
  - `void Stop(Furniture f)`
  - `bool CanCollect(Furniture f)`
  - `void Collect(Furniture f)`
  - `int ReturnToBag(Furniture f, IEnumerable<ItemData> items)`

- [ ] **Step 1: 实现读取类方法**——`FindStove`：`AgentManager.GetAgent(id)` 再 `TryCast<Furniture>`；`Comp`：`AgentTools.GetAgentComponent<CookingComponent>(f)`（游戏自己实例化过这个泛型）；`CookCfg`：`c.GetCookFurnitureConfig()`；`Bench`：`ItemManager.GetItemDataList(f.InstanceId)`；`HeatOk`：`cfg.CookType == 1` 且 `c.GetFuelSlots()` 数量为 0 → `pauseReason = "燃料不足"`，`cfg.CookType == 2` 且 `BattleLogicWorld._PowerManager.IsPowerOff()` → `"停电"`，其余 true；`FuelPercent`：燃料型第一个燃料槽的 `(int)((1 - BurnProgress) * 100)`，没有燃料槽给 0，电力型给 100；`CookDuration`：`recipe.CookTime / (cfg.SpeedRate > 0 ? cfg.SpeedRate : 1f)`
- [ ] **Step 2: 实现 `MoveToBench` / `MoveBack`**——`MoveToBench` 逐件：记 `origOwner[id] = item.OwnerId`，调 `ItemManager.OnCookingQuickMoveSilent(id, item.OwnerId, furnId)`（私有，interop 直调）；每搬一件，对比搬运前台面的 id 快照：台面上新出现的那一件同配置的物品，就是这件食材真正上台面的实例——可能是它自己，也可能是官方为多次使用的食材拆出来的新实例；把新 id 记进 `benchIds`，`origOwner[新 id]` 记这件食材原来的容器。有任何一件搬完后台面上没有多出东西：对已经上了台面的调 `MoveBack`，返回 false。`MoveBack` 按原容器分组调 `ItemManager.TryQuickMoveItems(ids, furnId, origOwner, true)`，放不回原容器的留给调用方用 `ReturnToBag` 兜底
- [ ] **Step 3: 实现校验、开火、停止、领取、退回**——`Validate`：`f.ValidateClientRecipeIds(只含 recipeId 的 Il2CppSystem List<int>, ItemManager.GetItemDataList(f.InstanceId), cfg)`（私有）的结果里有 `recipeId`。`Start`：`new CookingStartData()`，`RecipeIds` 赋一个新的 `Il2CppSystem.Collections.Generic.List<int>` 并放一个 id，`CookDuration` 用传入值，调 `EventDispatcherTools.NotifyInstance<CookingStartData>(f.InstanceId, EnumNotify_Cooking.CookingStart, data)`；通知是同步的，返回后读 `Comp(f)`：`dark = MatchedRecipeId == 100`，返回 `State == CookingState.Running && !dark`。`Stop`：`EventDispatcherTools.NotifyInstance(f.InstanceId, EnumNotify_Cooking.CookingStop)`。`CanCollect`：`ItemManager.CanMoveAllInto(f.InstanceId, ActionDispatcher.GetLeadingRoleAgentId())`。`Collect`：`f.DoCookingProductPickup()`。`ReturnToBag`：逐件 `ItemManager.TryReturnCookingIngredientToBag(item, 背包 id, item.OrigBagPos)`，返回成功件数
- [ ] **Step 4: 构建 + 实机点检**——临时入口（在 `SelfTestHarness` 里，烹饪界面第一次打开时触发一次）：用 `SelfTestRecipe` 指定的菜谱，对当前打开的灶台跑 `Pick → MoveToBench → Validate → Start`，每步打一行日志，30 秒后 `CanCollect → Collect`。Expected：①锅开火、官方界面显示烹饪中，30 秒后成品进背包、台面空（spec §7 第 1 条）；②换成一个 `AllowedRecipes` 不含的菜谱 id 再跑：`Validate` 返回 false，台面食材退回原容器，没有开火、没有黑暗料理（Review Focus 2）；③`Start` 之后日志里 `State` 是 Running、`MatchedRecipeId` 等于送进去的菜谱 id；④征得作者同意后，手动把一堆 3 个的同种食材放上台面开火，看完是不是整堆被吃掉，结论写进 `DESIGN.md`（spec §7 第 2 条，决定选料器「只选堆叠数 1」这条规则要不要调整）
- [ ] **Step 5: Commit** `feat：灶台接口封装（搬运/校验/开火/停止/领取/退回）`

### Task 5: 运行器

**Files:**
- Create: `SurvivalLog.CookQueue/StoveRunner.cs`（轮询、派发、收尾、挂起恢复）
- Create: `SurvivalLog.CookQueue/QueueCommands.cs`（`internal static class QueueCommands`：入队 / 取消 / 继续和它们的辅助函数；`StoveRunner` 的同名入口原样转调。按职责拆，两个文件都留出行数余量）
- Modify: `SurvivalLog.CookQueue/CookQueuePlugin.cs`（`QueueTicker.Update` 里调 `StoveRunner.FastPoll()`。点检用的配置 `[Dev] SelfTestRecipe` Task 2 已经加好，直接用）
- Modify: `SurvivalLog.CookQueue/DESIGN.md`（运行器节）

**Interfaces:**
- Consumes: `QueueState`（Task 2）、`IngredientPicker`（Task 3）、`StoveOps`（Task 4）
- Produces: `static class StoveRunner`
  - `bool Enqueue(long furnitureId, int recipeId, out string msg)`
  - `bool Cancel(long furnitureId, int taskId, out string msg)`
  - `bool Resume(long furnitureId)`（返回是否解除了一次「手动停止」暂停）
  - `bool StoveView(long furnitureId, out StoveView view)`
  - `void FastPoll()`
- 文案常量（原样使用）。整队暂停：`燃料不足`、`停电`、`背包已满`、`台面有物品`、`手动停止`、`灶台不可用`。任务挂起：`食材不足（缺：X）`、`食材搬不上台面`、`灶台不认这组食材`、`灶台把这道菜判成了黑暗料理`、`灶台拒绝开火`、`烹饪被打断：食材被取走`。飘字：`已加入烹饪队列：X（食材已记账，还在原处）`、`食材不足，无法加入（缺：X）`、`有食材是整堆的，先拆堆再排队`、`这个灶台做不了这道菜`、`已取消，食材没动过`、`已停火，食材退回背包`、`已停火，有食材留在灶台台面（背包放不下）`、`这一份已停止，食材退回背包`。

- [ ] **Step 1: 实现 `Enqueue` / `Cancel` / `Resume`**——`Enqueue`：`StoveAllows` 不通过 → 「这个灶台做不了这道菜」；`Pick(recipeId, 1, 其它任务对每个实例的占用次数, …)` 失败 → 对应飘字（占用次数的算法：遍历其它任务的 `ReserveGroups`，同一个实例 id 每出现一次算占一次）；成功 → 这个灶台上有同菜谱的 `Queued` 任务就加 1 份并追加一组，否则新建任务；`SyncReservedIds()`。`Cancel`：`Queued` / `Blocked` 直接出队，飘字「已取消，食材没动过」；正在做或刚出锅待领的那一份，灶台已经找不到了 → 丢掉在制或待领记录、出队，飘字「已取消（灶台已不在）」；`Cooking` → `StoveOps.Stop` → 在制表里记的实际台面 id 对应的、还在台面上的食材 `ReturnToBag`（没全退回去就是「有食材留在灶台台面」那条）→ 出队。刚出锅、还在待领表里的那一份不能取消：返回 false，飘字「这一份刚出锅，领取后才能取消」。`Cancel` 不返回空的 `msg`。`Resume`：这个灶台的 `PauseReason` 是「手动停止」就清掉并返回 true
- [ ] **Step 2: 实现轮询骨架和界面开关沿**——`FastPoll` 每帧：`BattleLogicWorld` 实例变了 → `QueueState.ClearAll()` 并清运行器自己的记录（在制表、待领表）；然后做完成检测（Step 6），再按 0.5 秒节流进 `Poll`。`Poll` 开头看烹饪界面：`ReduxUISystem.IsUIActive(typeof(WebUI_Cooking))` 从 false 变 true 时，有队列在制且 `BattleLogicWorld.Instance.IsPause` 为 true → 调 `BattleLogicWorld.Instance.OnResume()` 并打日志；界面开着时记下 `State_Web_Cooking.CurrentFurnitureId`；从 true 变 false 时对这个灶台 id 调 `Resume`
- [ ] **Step 3: 实现每轮的前置部分**——对每个有任务的灶台，依次：
  ①这个灶台在本队列的「待领表」里（有做完没领走的成品）→ `CanCollect` 成立就 `Collect` 并按 Step 6 收尾，不成立就把暂停设成「背包已满」；两种情况本轮都到此为止
  ②`PauseReason` 是「手动停止」→ 本轮到此为止
  ③恢复挂起的任务：对每个 `Blocked` 任务，挂起原因不是 `食材搬不上台面`、`灶台不认这组食材`、`灶台把这道菜判成了黑暗料理`、`灶台拒绝开火` 这四种时，用 `Pick(recipeId, task.Left, 其它任务对每个实例的占用次数, …)` 重新选料（占用次数按全部灶台的全部任务算：账本是全局的），成功就换掉 `ReserveGroups`、转 `Queued`、调 `SyncReservedIds()`、打日志。同一个挂起任务的重选每隔 2 秒最多试一次
  ④前置条件：灶台找不到 → 整队暂停 `灶台不可用`，本轮到此为止（任务不挂起；灶台回来后自动继续）；`CookingComponent.State` 不是 `Idle` → 等下一轮；台面不空 → 暂停 `台面有物品`；`HeatOk` 不成立 → 暂停为它给的原因。上一轮的 `燃料不足`、`停电`、`台面有物品` 这次条件解除了就清掉
- [ ] **Step 4: 实现派发**——接 Step 3，取第一个 `Queued` 的任务（跳过 `Blocked` 的）：
  - `ReserveGroups[0]` 里有实例已经找不到（`ItemManager.GetItemData` 为 null）→ 用 `Pick` 重选全部剩余份数；失败 → 挂起 `食材不足（缺：X）`，本轮结束
  - `StoveOps.MoveToBench` 返回 false → 挂起 `食材搬不上台面`；成功时把 `benchIds`（真正上了台面的实际实例 id）连同灶台、任务一起记进运行器的在制表
  - `StoveOps.Validate` 返回 false → `MoveBack`，挂起 `灶台不认这组食材`
  - `StoveOps.Start` 返回 false → `dark` 为 true 时先 `Stop`；`MoveBack`；`HeatOk` 说是停电就把这个灶台暂停成 `停电`，`dark` 为 true 时挂起 `灶台把这道菜判成了黑暗料理`，其余挂起 `灶台拒绝开火`
  - 每个失败的分支在 `MoveBack` 之后，对还留在台面上的本份食材调 `ReturnToBag`
  - 成功 → 任务转 `Cooking`，把灶台记进运行器的在制表；此时烹饪界面开着且世界是暂停的 → `OnResume()`（spec §5.8 第 2 个时刻）。打一条日志：菜名、第几份、搬了哪几件
- [ ] **Step 5: 实现 `StoveView`**——`view.Phase`：在制表里有这个灶台且 `State` 不是 `Idle` → `cooking`；待领表里有 → `done`；否则 `idle`。`Cooking` = 在制任务的菜名。`Progress` = `(int)(Comp.GetCookingProgress() * 100)`。`Heat`：`cfg.CookType == 1` → `fuel`，`HeatPct` = `StoveOps.FuelPercent`；否则 `power`，`HeatPct` = 100。灶台找不到时返回 false。`Supported` = 这个灶台 `CookCfg.CookMode == 0`
- [ ] **Step 6: 实现完成检测和收尾**——`FastPoll` 里对在制表的每个灶台读 `State`，回到 `Idle` 就处理（灶台找不到时不收尾也不丢记录，等它回来；这一段读状态和收尾的代码包在逐台的 try/catch 里，抛异常不丢在制记录）：
  - `HasPendingProduct` 为 true → 把灶台放进待领表，交给下一轮 Step 3 的 ①
  - 没有待领成品，台面上属于这一份的食材（在制表里记的实际台面 id）一件不少 → 玩家在官方界面点了停止：这些食材 `ReturnToBag`，灶台暂停设成 `手动停止`，飘字「这一份已停止，食材退回背包」（有食材留在台面上时改飘「这一份已停止，有食材留在灶台台面（背包放不下）」；这里不再另发「队列已暂停」），然后按下面一条收尾，但不做 `stove.Done++`
  - 没有待领成品，食材缺了 → 被人取走：台面上剩下的本份食材 `ReturnToBag`，任务挂起 `烹饪被打断：食材被取走`
  - 收尾 = 灶台出在制表、`ReserveGroups` 移走第一组、`task.Left--`、`stove.Done++`、`SyncReservedIds()`；`Left` 为 0 出队，否则任务转 `Queued`。灶台上一个任务都不剩时，把自动原因的暂停（`燃料不足`、`停电`、`背包已满`、`台面有物品`、`灶台不可用`）清掉，`手动停止` 保留
- [ ] **Step 7: 构建 + 实机点检**——临时入口：`SelfTestRecipe` 不是 0 时，烹饪界面第一次打开就 `Enqueue` 2 份。Expected：
  ①关界面后两份陆续出锅，成品进背包，地上没有掉落物，日志有每份的开始和收尾
  ②烹饪中把燃料拿光 → 暂停 `燃料不足`，加燃料后自动继续
  ③把背包塞满再出锅 → 成品留在台面、地上没有掉落物、暂停 `背包已满`，腾出背包后自动领取（Review Focus 3）
  ④队列有任务时先手动开火做一道菜 → 队列不派发，手动那锅照常做完、不被冲掉、成品不被代收（Review Focus 1）
  ⑤烹饪中存档再读档 → 队列清空，台面上的成品还在、没被代收（Review Focus 4）
  ⑥在官方界面点停止停掉队列这一锅 → 这一份取消、食材退回背包、暂停 `手动停止`，关掉界面后恢复
  ⑦烹饪中从台面取走一件食材 → 剩余食材退回背包，任务挂起 `烹饪被打断：食材被取走`，下一轮自动重选并重做
  ⑧`SelfTestRecipe` 换成一个标签菜谱 → 能出锅，成品不是黑暗料理
- [ ] **Step 8: Commit** `feat：串行运行器（派发/收尾/取消/手动停止/挂起恢复）`

### Task 6: 界面注入

**Files:**
- Create: `SurvivalLog.CookQueue/CookQueueUi.cs`
- Create: `SurvivalLog.CookQueue/cookqueue.core.js`、`cookqueue.rows.js`、`cookqueue.panel.js`（按职责拆：页面协议与绑定 / 菜谱行的标记与「排队」按钮 / 队列面板与成品窗的第二道；原计划的单一 `cookqueue.page.js` 会超过 500 行上限）
- Modify: `SurvivalLog.CookQueue/SurvivalLog.CookQueue.csproj`（三个脚本加进 `EmbeddedResource`）
- Modify: `SurvivalLog.CookQueue/CookQueuePlugin.cs`（`QueueTicker.Update` 里调 `CookQueueUi.FastPoll()`）
- Modify: `SurvivalLog.CookQueue/DESIGN.md`（界面节）

**Interfaces:**
- Consumes: `StoveRunner.Enqueue` / `Cancel` / `Resume` / `StoveView`（Task 5）、`QueueState.SnapshotJson`（Task 2）、`IngredientPicker.ItemName` / `AllowedRecipes`（Task 3）、`StoveOps.CookCfg` / `Comp` / `FindStove` / `FuelPercent`（Task 4）
- Produces: `static class CookQueueUi { void FastPoll(); }`
- 页面协议（js ↔ C#）：
  - 探活：C# 执行 `window.__CK__?__CK__.ui():0`，回 `2` = 烹饪界面可见，`1` = 脚本在但界面没开，其它 = 脚本丢了
  - 取命令：C# 执行 `window.__CK__&&__CK__.drain()`，回 JSON 数组 `[{"op":"enqueue","recipeId":7101}]`、`[{"op":"cancel","id":3}]`、`[{"op":"resume"}]`、`[{"op":"refresh"}]`（脚本绑定后发一次，C# 直接返回，只为换来一次快照推送）
  - 推数据：C# 执行 `window.__CK__&&__CK__.setData(<快照 JSON>)`（快照带 `stoveId`，页面只按它认灶台、给每台灶台各记一份 `done`）
- C# 侧：`enqueue` / `cancel` / `resume` 调运行器后，把返回的 `msg` 用 `Ac_PopText_AddPopText.SendAction(msg)` 飘出来，并立刻回推一次快照。当前打开的灶台取 `ReduxUISystem.GetStateByUI(typeof(WebUI_Cooking))` 转 `State_Web_Cooking` 后的 `CurrentFurnitureId`。界面每换到一个灶台，就给这个灶台的 `StoveQueue.Allowed` 填 `IngredientPicker.AllowedRecipes(这个灶台的 CookCfg)`

- [ ] **Step 1: CookQueueUi.cs——通道**——照制作队列 `QueueUi.cs` 的通道纪律：`ExecuteJavaScript` 用带回调的重载；bootstrap 拼接：每个脚本去掉尾部分号，脚本之间用逗号相接；脚本活着时每轮只发探针，探活失败才重发全文；命令经 `drain` 取回。快照签名 = 灶台 id + 每个任务的 `id:status:left` + `pause` + `phase` + 进度整数 + `done`，变了才推；界面没开不推
- [ ] **Step 2: cookqueue.rows.js（和 core.js 的绑定）——加宽菜谱列、胶囊、排队按钮**——找到烹饪页的 iframe（Root 里 iframe 的 id 取页面名，制作队列是 `ToolTable`，这里是 `Cooking`，实机核对一次）。接上一个文档时不拿缓存的快照挂任何东西，等这个灶台的新快照到了再挂；界面不可见时把注入全部撤掉（spec §5.9）。快照的 `supported` 为 true 时才注入样式：`.cooking-system:not(.hotpot-view) .right-panel { width: 390px; }`（2026-12-12 修订：加宽不得把页面推到官方整页适配的上限，余量不够就少加宽，见 Task 7 Step 9），注完对该窗口派发一次 `resize` 让官方的整页适配重新量；`supported` 为 false（火锅、口粮压制机这类非普通模式的灶台）时把之前挂的元素和样式全部撤掉，这个页面上不留任何注入痕迹。标题行 `#recipePanelTitle` 末尾加「队列 N」胶囊。排队按钮：每 250 毫秒看一次菜谱列表，列表变了就重挂。行和菜谱的对应：包一层页面的全局函数 `renderRecipeListFromData`——先调原函数，官方画完列表后（这时 DOM 顺序和 `recipes` 参数一致，别的 mod 还来不及重排）给每个 `.book-item` 打上 `recipes[i].recipeId`，给每个 `.recipe-variants` 容器打上它所属那条的 `recipeId`，并把 `recipes` 留一份供查 `variantsJson`；之后别的 mod 挪动节点时标记跟着走。注入之前已经画好的列表按下标对应 `State.lastRecipes[i]`（页面的全局变量），并按菜名核对一次，核对不上就不放按钮。`!r.craftLocked && r.variantCount <= 1 && allowed` 里有 `r.recipeId` 时在行尾加「排队」。合并条目（`variantCount > 1`）展开后的第 k 个 `.variant-row` 对应 `JSON.parse(r.variantsJson)[k]`（`r` 取所属容器标记的那条），没有 `LockText` 且 `allowed` 里有 `v.RecipeId` 时在行尾加「排队」。点按钮 = 往命令队列放 `{op:"enqueue", recipeId}`，按钮在快照回来之前禁用
- [ ] **Step 3: cookqueue.panel.js——面板、取消、继续、成品窗**——面板是屏幕左侧的固定浮层，盖住背包区；结构、文案、状态显示照原型和 spec §5.9（灶台状态条、暂停提示条、任务行、底部记账行数、空状态）。`resume` 为 true 时暂停条上显示「继续」按钮，点它发 `{op:"resume"}`。取消：`status` 是 cooking 的任务第一次点只把这一行变成确认态「再点一次确认停火（已烧的燃料不退）」，3 秒内再点才发 cancel；其它任务直接发。成品窗分两道：第一道在它弹出之前拦住——包一层页面的全局函数 `showCookingModal`，快照显示这个灶台上有队列的一份正在做、`phase` 是 `done`，或者 `done` 变大后的 3 秒之内，就不调原函数；第二道兜底——快照的 `done` 比上一次大之后的 2 秒内，每 250 毫秒看一次 `#modalOverlay`，显示着就调页面的 `closeModal()`（官方的成品窗在出锅后 350 毫秒才出现，可能比快照晚）。重新接上文档后的第一份快照：这个灶台的 `done` 比页面上次见到它时大，或者快照显示队列正占着灶台，同样开这 2 秒窗口（界面收起期间包装已撤，官方会在收起的页面里弹窗）；队列空闲时手动做菜的成品窗不关
- [ ] **Step 4: 构建 + 实机点检**——Expected：①菜谱列 390 像素，菜名和食材完整显示，10 格背包和 12 格背包（开着 CabinetEverywhere 的统一柜宽）各看一次，整页没有被缩小；②合并条目展开后每个变体行有排队按钮，入队的是点的那一条；③开着界面排队 → 锅立刻开火、世界在跑；④关界面后继续做；⑤开着界面出锅不弹「烹饪完成！」；⑥面板取消两路径、手动停止后的暂停条和「继续」；⑦开着火锅灶台、口粮压制机的界面时没有任何注入元素，菜谱列是官方宽度；从普通灶台切到火锅灶台后之前的元素被撤掉
- [ ] **Step 5: Commit** `feat：烹饪页注入（加宽菜谱列/排队按钮/队列面板）`

### Task 7: 全链路回归修正

实机点检（2026-12-12，构建 75e5a29）暴露的问题在这里修正。作者裁定：取食材和官方填装保持一致——「填装可以，排队就可以」。

**Files:**
- Modify: `SurvivalLog.CookQueue/IngredientPool.cs`（取料池改用烹饪页签；删过期规则和两份排除名单）
- Modify: `SurvivalLog.CookQueue/IngredientPicker.cs`（排序口径、失败诊断）
- Modify: `SurvivalLog.CookQueue/QueueCommands.cs`（入队失败写一行日志）
- Modify: `SurvivalLog.CookQueue/SelfTestHarness.cs`（跟进只在有成品时才领取）
- Modify: `SurvivalLog.CookQueue/DESIGN.md`、`CHANGELOG.md`、`ReleaseREADME.md`（回填点检结论；删掉「变质食材不选」的句子）
- Modify: `E:\Game\Mod\survivallog-mods\suite\tools\gamekb\moddeps.json`（只改 `CookQueue` 条目：登记新依赖，去掉不再用的）

- [ ] **Step 0: 先核实再动手**——反汇编核实官方填装从哪些容器取料（`Reducer_Web_Cooking` 的 `GetExactFillOwners`、`GetOtherUnlockedTabOwners`、`SelectUnlockedItemsByConfigId`、`AddOtherTabsToExactCounts`，以及 `RA_Open` 怎么建 `BagTabs`）：页签里会不会有灶台台面、`Locked` 的含义、填装是不是只认没锁的页签
- [ ] **Step 1: 选料对齐官方填装**——①删掉「已变质不选」（`IngredientPool.TryRead`），保质期只用来排先后；②取料池 = 烹饪界面上没锁的页签（`State_Web_Cooking.BagTabs` 里每一项的 `OwnerId`，跳过 `Locked` 的），烹饪界面开着时刷新快照，没有快照时只有队长背包；删掉 `NonStorageBagIds`、`NonStorageFurnitureIds`、家具枚举和堆肥箱判定。准入条件只剩官方 `IsCookableIngredient` 那三条
- [ ] **Step 2: 入队失败写一行日志**——菜谱、灶台、缺什么、取料池有几个容器，以及这个需求上「已被队列占用 / 已锁定 / 堆叠 / 档位不符 / 不在取料池」各多少件
- [ ] **Step 3: 自检脚本**——`FollowUp` 只在 `HasPendingProduct` 为真时领取
- [ ] **Step 4: 两处异常的调查**——①上一份出锅后紧接着派发的下一份被判「食材被取走」：核实关闭官方成品窗（`closeModal`）或官方的结果流程会不会再触发一次领取（`RA_PushResultData`、`RA_PickDish`、`DoCookingProductPickup`），把新下锅的那份收走；是就修。②烹饪界面刚打开的那一秒官方会不会清台面、停火（自检手动开的那一锅被停掉）；对队列有没有影响，有就修
- [ ] **Step 5: 构建 + 部署 + 作者复测**——控制者部署，作者重测：之前报「食材不足」的那道菜现在能排队并出锅；过期食材能排队；柜子里的食材能排队；成品窗不再引起「食材被取走」
- [ ] **Step 6: 实机回归**（作者）——①对照 spec §2「目标」逐条过一遍，每条在 `DESIGN.md` 记一行结论和日期；②世界暂停专项：队列在制时打开烹饪界面 → 世界恢复运行、开着界面排队开火 → 世界在跑、关掉界面后世界仍在跑、愿望 / 结算 / 制作完成弹窗造成的暂停不被误恢复；③生命周期专项：切档、读档后队列清空、食材都在原位；卸载 dll 后官方烹饪一切照常；Enabled=false 零行为（后两项由控制者做）
- [ ] **Step 7: Commit** `fix：选料对齐官方填装，去掉过期限制、取料池改用烹饪页签`

以下三步来自作者 2026-12-12 第二轮点检（构建 03e556d）和 Task 7 第二步复审的发现。

- [ ] **Step 8: 队列面板的滚动条**（作者报：与界面风格不符）——`.cq-list` 套官方菜谱列表的滚动条样式（`Cooking.html` 里 `.recipe-list::-webkit-scrollbar{width:4px}`、thumb `rgba(255,255,255,.2)`、圆角 2 像素），不露浏览器默认的浅色滚动条
- [ ] **Step 9: 点「排队」时页面反复放大缩小**（作者报，怀疑和别的 mod 争抢事件）——在仓库外的页面预检台里带着 CabinetEverywhere 的页面脚本复现（面板展开、排十几份、连点「排队」），观察 `document.body.style.zoom` 和每个 `resize` 的派发来源。已知事实：官方整页适配 `createViewportFit`（`webui-bag.js:1259`）在窗口 `resize` 时量 `.cooking-system` 的宽高，`k = min(1, (innerWidth−48)/w, (innerHeight−48)/h)`，小于 1 就设 `document.body.style.zoom`；本 mod 只在挂 / 撤加宽样式时各派一次 `resize`（`cookqueue.core.js:134`、`:146`）；CabinetEverywhere 的 `railui.page.js` 自己也派 `resize`（`:5897`、`:5985`）并读写 `app.style.zoom`（`:4077-4081`）。找到回路再改，改在最小的那一处；用同一套检查证明修前修后的差别。复现不了就写清楚试过什么
- [ ] **Step 10: 官方界面不知道队列开的火**（调查项）——界面状态里的「在烹饪」只有界面自己点开火（`RA_StartCook` 0x2B7E605）和打开界面时的同步（`AE_OpenCookingPanel.Run` 0x31F18AE–0x31F18F3，发类型 4 的 `Ac_Cooking_UIAction`）两处置真。队列在界面开着时开的锅，这个标记是假：页面显示的是「开始烹饪」，「烹饪中不许填装」的保护（`RA_RecipeClick` 0x2B7C900–0x2B7C925）也不生效——这是实机「食材被取走」最可能的来源。核实类型 4 的同步有没有副作用（不改世界暂停、不搬东西、不动台面）；没有的话在「界面开着 + 派发成功」时发同款同步，让官方页面如实显示、由官方自己的保护拦住误操作；并核实队列这一锅结束后页面状态能不能自己回到空闲，回不去就补一次同步。有副作用就不做，报告里写清楚
- [ ] **Step 11: Commit** `fix：队列面板滚动条、页面反复缩放、官方界面同步队列的烹饪状态`

以下两步来自作者 2026-12-12 第三轮点检。

- [ ] **Step 12: 带主食标签的菜谱排不进队**（作者报：仍然「食材不足，无法加入」）——日志诊断行是「符合标签的食材(1)：档位不符 32 件、配置上不可烹饪 71 件」。反汇编 `Reducer_Web_Cooking.SelectItemsByTagTiered`（0x2B83E40）和 `CookingTierResolver.ResolveIngredientTier`（0x26C5680）：官方规则是「食材排名 ≤ 菜谱排名」，NA 排名 0 永远放行；子类 1 主食、7、9、10 恒为 NA。改 `IngredientPicker`：档位判定收成 `TierOk`（选料和诊断共用一条规则），「缺：X」对标签需求写子类名
- [ ] **Step 13: 成品归置**（作者裁定：队列不能等玩家手动收，成品也不要默认进背包）——出锅后台面上的东西按「带匹配标签的容器 → 冰箱 → 背包 → 丢地上」放走，候选、匹配、排序复用官方「一键归置」的判定（新增 `ProductStore.cs`）；运行器去掉待领表和「背包已满」暂停。实机核对：①打了「菜品」标签的柜子有位子时成品进柜子；②没有匹配的标签柜时进冰箱；③都没有时进背包；④背包也放不下时丢在灶台脚下，队列不停；⑤台面上有玩家自己放的东西时照旧「台面有物品」暂停、不碰
- [ ] **Step 14: 食材不够时「排队」按钮不可点**（作者要求：和官方「填装」一个待遇）——官方对食材不够的菜谱行不画「填装」（`insuff`）。C# 每秒算一次当前排得了 1 份的菜谱清单 `ok` 随快照下发（`IngredientPicker.Queueable`），页面：不在 `ok` 且官方行是 `insuff` 的不画，不在 `ok` 但官方判得了能填装的画成灰的并提示原因。实机核对：①食材不够的行没有「排队」；②排进一份后，共用同一件食材的其它菜谱变灰；③取消后恢复可点；④点灰按钮飘出具体原因（哪样食材不够，或哪样被前面的任务占用），而排队得了的菜不会误排进去

### Task 8a: 收尾整理（不依赖实机点检的部分，Task 7 之前就做）

**Files:**
- Create: `README.md`、`ReleaseREADME.md`、`LICENSE`、`release.ps1`（照 `CraftQueue/` 同名文件）
- Modify: `SurvivalLog.CookQueue/CHANGELOG.md`（首版本条目，写功能、不写版本号）
- Modify: `SurvivalLog.CookQueue/modcenter.json`（`usage` 文案核对）
- Modify: `E:\Game\Mod\survivallog-mods\suite\tools\gamekb\moddeps.json`（登记依赖成员；套件仓里只改这个文件，不提交）

- [ ] **Step 1: 发版骨架**——四个文件照制作队列的同名文件，路径和名字换成 CookQueue，版本号留占位。`release.ps1` 只写 ASCII（套件规则 7：无 BOM 的 ps1 含中文会乱码），本 mod 没有 Dev 键，模板里归一 Dev 键的那两行不带过来。`ReleaseREADME.md` 的功能和注意事项以 spec 和 `DESIGN.md` 为准
- [ ] **Step 2: CHANGELOG 与清单文案**——`CHANGELOG.md` 首版本条目（写功能，不写版本号）；`modcenter.json` 的 `usage` 按实际行为核对一遍：「缺食材」是单个任务挂起、不挡其它任务，整队暂停的只有燃料不足、停电、台面有物品、背包已满、灶台不可用和手动停止
- [ ] **Step 3: 登记依赖**——从源码里把用到的游戏成员全部列出来登记到 `moddeps.json`：`harmony` 段每条 `{type, method, params?}`（方法；属性写成 `get_X` 加 `params: 0`），`configFields` 段 `{accessor, rowType, fields[]}`，页面侧的依赖（`iframe#Cooking`、`State.lastRecipes` 各字段、`State.workbenchName`、`renderRecipeListFromData`、`showCookingModal`、`closeModal`、`#recipePanelTitle`、`#cookingSystem`、`#modalOverlay`、`.book-item` / `.book-nm` / `.recipe-variants` / `.variant-row` / `.variant-cost`、官方整页适配监听 `resize`）和登记不了的字段写进 `apis` 文字。`pot.getOwnerId()` 已经不用，不登记。只在文件末尾追加一个顶层键，不动现有内容（文件里有别人未提交的改动）。跑一遍 `node suite/tools/gamekb/modcompat_check.js <gamekb 版本目录>`，Expected: 全绿
- [ ] **Step 4: Commit**（CookQueue 仓）`docs：发版骨架与依赖登记`

### Task 8b: 收尾整理（Task 7 之后）

**Files:**
- Modify: `SurvivalLog.CookQueue/CookQueuePlugin.cs`（删 `[Dev] SelfTestRecipe` 和 `SelfTestHarness.Tick()` 调用）
- Delete: `SurvivalLog.CookQueue/SelfTestHarness.cs`
- Modify: `SurvivalLog.CookQueue/DESIGN.md`

- [ ] **Step 1: 删临时入口**——去掉 `SelfTestRecipe` 和所有点检用的临时代码；`DarkDishId` 在 `StoveOps.cs` 和 `IngredientPicker.cs` 各写一份的常量收成一处；构建退出码 0；游戏里跑一遍 Task 6 Step 4 的 ①③④ 确认没删坏
- [ ] **Step 2: 文档回填**——`DESIGN.md` 写全机制和实机点检结论，删掉对临时点检入口的描述；改掉台账里记下的几处小错（灶台家具的包漏了 5017、`BigStack` 行漏的一种组合）
- [ ] **Step 3: Commit** `docs：DESIGN 回填与临时入口清理`
