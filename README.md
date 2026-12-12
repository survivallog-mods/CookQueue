# CookQueue

生存日志 mod：烹饪队列——入队只记账不搬食材、轮到再取，关界面后台逐份驱动灶台，成品出锅后自动归置
（标签规则匹配的容器 → 冰箱 → 背包 → 丢灶台脚下）；燃料不足、停电等原因自动暂停，恢复后继续；官方前台烹饪零改动。

- 设计文档（权威，含反汇编取证）：docs/superpowers/specs/2026-12-06-cook-queue-design.md
- 实现与机制：SurvivalLog.CookQueue/DESIGN.md
- 交互原型：design-proto/cook-queue-panel.html
