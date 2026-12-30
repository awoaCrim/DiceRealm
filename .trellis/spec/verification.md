# 验证与交付

## 选择与改动匹配的证据

验证真实行为，不把「新增函数就配一个镜像测试」或固定覆盖率作为质量标准。先执行最小相关测试；公共契约、存储、权限、重试或共享状态发生变化时，扩大到相关集成和消费者。测试通过且代码未变化时，不重复同一套检查。

| 改动 | 最小有效验证 | 何时扩大 |
|---|---|---|
| 纯规范/流程文档 | 链接、源码引用、模板残留、入口一致性；工作流解析 | 改了脚本才运行对应脚本测试 |
| Domain 规则 | 固定骰子/时钟的结果与边界断言 | 影响保存/权限时补真实 HTTP、重启 |
| 命令、事务、迁移 | 临时数据目录的 HTTP、重放、并发、失败回滚 | 公共快照/协议改变时检查两个网页 |
| 网页逻辑（工作台、玩家页） | 相关 `node:test` | DOM、布局、焦点、网络恢复需真实浏览器 |
| 玩家页视觉与流程 | `npm run smoke`（主要流程还走得通），再到真实 Chrome 里看改动的画面，见 `scripts/qa/README.md` | 输入法等真实输入需人工确认 |

## 已有命令

从项目根执行；服务端测试是自定义控制台 runner，不是 `dotnet test`：

```bash
# Harness真实进程测试需要先准备固定Node依赖（不使用供应商）
npm --prefix agent-host ci --ignore-scripts
npm --prefix agent-host run build
npm --prefix agent-host run typecheck
npm --prefix agent-host test
# 全部服务端组；按任务风险选择是否运行全部
dotnet run --project tests/DiceRealm.Tests -c Release
# 名称子串过滤，不匹配会失败
dotnet run --project tests/DiceRealm.Tests -c Release -- --filter continuity
# 网页全部测试（工作台与玩家页）；无需添加 npm 依赖
npm --prefix client-workbench test
# 只运行一个网页测试文件
node --test client-workbench/tests/activity.test.js
```

工具返回任务句柄时继续取得最终结果，不把「任务已提交」当通过。测试名、筛选器和脚本是否适用先查当前源码。

Harness必须同时验证真实Node/Pi/MCP与fake故障注入；不能只把本地函数命名为MCP后报告通过。涉及schema转发要覆盖对象键重排、值/数组改变拒绝、前后空白prompt、同批停止与恢复重建。

动了玩家页的进房、开团、投掷、背包、看板、开战或它们用到的接口，提交前跑一次 `npm run smoke`（约 25 秒）。它只回答「还走不走得通」，不替代看画面；这些流程的入口或叫法改了，同一次改动里更新脚本。

玩家页的整体验收在真实服务、假模型或已授权真实模型的可游玩环境中连续操作，检查整页视觉层级、可读性、动作可发现性、反馈时机与实际游戏节奏；用独立数据目录，不用内存 DTO 或静态页面拼图替代。做法见 [scripts/qa/README.md](../../scripts/qa/README.md)。截图只保留能判断真实问题的关键状态并实际查看；截图数量和接口成功都不能证明界面好用。

主持工作台按 PC 桌面验证布局、键鼠、窗口缩放和阅读放大，不将 H5／手机适配或手机视口截图列为必需验收。额外做过的窄视口观察只保留为历史观察，不改变产品范围。

服务端/测试项目启用 warnings-as-errors。两个网页没有 TypeScript/lint 构建链，不报告不存在的检查已经通过。

## 隔离与保护

- 测试使用独立目录、端口、明确导入的夹具与 fake/offline provider。确认没有文本或图片实际外发；不要将自动化指向已配置付费供应商的日常服务。
- 不覆盖正在运行进程的构建输出，不自动杀占用端口的未知进程。两个网页是服务端嵌入资源，页面验收要基于更新后的服务端构建，不只看磁盘 JS。
- 临时验证脚本放非发布目录；需要复用的回归收敛进现有测试入口。密钥、连接文件、存档和含私密内容的截图/日志不公开。
- 数据备份/恢复遵守 [存储规范](backend/database-guidelines.md)，阅读导出不是可恢复备份。

## 证据标准

JSON 安全断言检查解析后的字段集合，不在整串 JSON 中排除 `dc` 等短子串：合法随机 request/roll ID 也可能含这些字符，导致误报。回归例子为 `ContextualRollTests.OnlyBackendDemandOpensThePanelAndOnlyConfirmationSendsTheBoundId`，使用含 `dc` 的合法 ID，并断言只发送四个允许字段。

一次行为修复至少让回归测试在该行为被撤回时失败。高风险命令同时检查「没有发生什么」：未重复掷骰、扣费、扣资源、写事件或泄露权限。

明确区分纯逻辑、DOM 替身和真实浏览器验收。截图证明显示，不单独证明状态已持久化；构建成功不证明中文输入法可用。阻塞项据实记录，不用模拟回调冒充实体输入。

交付记录范围、运行的命令/结果、产物位置和剩余限制；不把历史通过数写成永久门槛。任务验收满足后按 项目约定 自主归档；存在必需未完成项则保留任务并说明。

## 参考入口

- [服务端测试 runner](../../tests/DiceRealm.Tests/Program.cs)、[测试 Host/替身](../../tests/DiceRealm.Tests/Support.cs)
- [网页清单](../../client-workbench/package.json)、[网页测试](../../client-workbench/tests/)、[玩家页实机检查](../../scripts/qa/README.md)

