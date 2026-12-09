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
| CookQueuePlugin.cs | 入口：cfg、Ticker 注册（制作队列同款模式）；`QueueTicker` 是帧循环宿主，`Update` 目前为空壳 |

（各模块随任务落地时补细节节。）
