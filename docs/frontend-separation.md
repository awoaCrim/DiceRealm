# 玩家页与主持工作台

DiceRealm 的界面按使用者和使用时机划分。玩家在浏览器玩家页 `/play/` 游玩；主持、资源准备、战役管理及新战役的本人行动使用 PC 桌面浏览器工作台 `/workbench/`。前端只表达[业务冒险与内容设定](adventure-sessions.md)，不提供 Harness、Run 或执行引擎选择；底层执行内核和旧 HTTP 兼容仍在服务端（见 [Harness 运行](harness-runtime.md)）。两个页面共用权威服务端，不复制战役状态或规则。

---

### 浏览器玩家页

[client-workbench](../client-workbench/) 中的 `play.html` 与 `src/play/` 是玩家页，输入房间号和共享密码加入，可快速或完整建卡；冒险、投掷、角色窗、冒险手记、地图和战斗棋盘都在这一页。场景行动只显示服务端 `availableActions` 已有的按钮，页面不生成新的合法行动。战役只由工作台创建。

---

### 浏览器主持工作台

[client-workbench](../client-workbench/) 是独立的 HTML、CSS 和 ES module 前端。服务端将其公共文件嵌入构建产物，入口为 `/workbench/`。不需要再运行一个 Node 服务，也不需要启用跨域访问。

工作台只保留 DM 要用的页面：剧情（默认页）、世界记录、剧本与提示词，管理员另有请求日志与 AI 设置。视觉与布局规则见 [工作台样式规范](../.trellis/spec/frontend/workbench.md)，AI 接口配置见 [AI 设置规范](../.trellis/spec/backend/ai-settings.md)。按 PC 桌面键鼠设计，只保留桌面窗口缩放与阅读放大的可用性，不开发或验收 H5／手机适配。裁定、席位撤销继续使用现有服务端权限和事件记录；界面不能修改骰点或直接写入世界事实。

`#/adventure` 是「我的行动」业务页，允许主持及已获批准队员提交本人的行动、回答和明确确认，不放宽主持管理权限。`#/content-settings` 是 `#/prepare/settings`（叙事设定）的别名，属于内容准备，保存草稿、发布、启用分开操作；不展示内核哈希或要求选择引擎。GET/重连不自动调用模型。内容页另有隔离试跑，使用独立凭证和数据库，服务端永久禁止其模型调用，不接受正式战役连接代替试跑。

浏览器凭证、本人行动草稿、试跑连接和普通游戏未确认请求保留在当前标签页的 `sessionStorage`，不作为跨设备账号系统。准备及内容设定草稿另用 IndexedDB，兼容旧工作区草稿记录；详见[业务冒险与设定](adventure-sessions.md)。关闭标签页会清除会话，不会替你找回凭证。不要在请求未确认时关闭标签页，先重试原请求以确认结果。

```mermaid
graph TB
    Player[浏览器玩家页] --> API[权威游戏 API]
    Host[浏览器主持工作台] --> API
    API --> State[战役 / 规则 / SQLite]
    Host --> Assets[独立地图任务与私有图片]
    Assets --> Image[生图适配器]
```

---

### 同步与故障恢复

玩家页空闲时会重新读取快照，因此工作台完成裁定或归档后，玩家端不必重新载入存档。忙碌或有未确认行动时不应用背景读取；会话代次和版本检查防止旧读取覆盖新状态。

工作台的管理写入必须先保存原请求，再发送。网络中断或服务端暂时失败时保留原 payload，重试不能产生新的请求 ID、骰点或费用确认。收到明确的版本冲突后重新读取状态，再由使用者决定下一步。

仅打开工作台和读取页面不会安排付费生成。保存地图描述不调用模型；生成和失败后重新生成必须明确确认可能使用供应商额度。图片失败不会阻塞游玩。

---

### 验证入口

[WorkbenchTests](../tests/DiceRealm.Tests/WorkbenchTests.cs) 检查静态文件、内容类型、安全响应头、目录隔离和 API 权限。工作台与玩家页的协议和重试测试位于 [client-workbench](../client-workbench/)；运行方式见其说明。玩家页的冒烟与实机检查见 [scripts/qa](../scripts/qa/README.md)；界面验收流程见 [验证规范](../.trellis/spec/verification.md)。
