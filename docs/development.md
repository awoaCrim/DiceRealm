# 本地开发与运行

> Harness 需要额外构建 `agent-host` 并明确启用，配置与隔离验证见 [Harness 运行指南](harness-runtime.md)；旧输入服务的 TextAi 配置不会自动启用 Harness。

> 新战役不自动套用探索剧本和探索提示词；战斗主持已内置默认稿，自定义稿优先。当前入口、数据格式和限制以 [剧本与提示词导入](content-import.md) 为准；检定、资源、存档和权限规则仍由服务端执行。

AI 接口由主持工作台「系统设置与 AI」页（API `/api/v1/operator/ai-settings`，管理员在哪里登录都能用；超时、重试、调用上限也在这里）或文件/环境变量配置，详见 [AI 设置规范](../.trellis/spec/backend/ai-settings.md)；模型名不决定协议，主模型与辅助模型均可选 `openai-responses`、`openai-chat` 或 `gemini`。供应商额度 `ProviderLimits` 默认 −1（不限），0 关闭调用。

---

### 启动服务端

使用 .NET 10 SDK，从仓库根执行：

```bash
dotnet run --project server/DiceRealm.Server
```

默认监听 `http://127.0.0.1:5180`，健康检查是 `GET /health`。没有配置文本服务时，返回 `textMode: offline`。配置图片供应商后，场景插图在后台按需生成，见 [场景插图](scene-assets.md)。地图保存不生图，未配置供应商时保留草稿并拒绝生成。

默认数据目录是服务端进程当前工作目录下的 `data`，使用上述 `dotnet run` 时通常位于 [服务端工程](../server/DiceRealm.Server/) 内。建议用绝对 `DataPath` 明确指定位置，尤其是发布后运行或容器部署。运行前核对实例、二进制与 DataPath，不会替旧战役选择剧本。

```bash
DataPath=/absolute/path/to/dicerealm-data dotnet run --project server/DiceRealm.Server
```

不要让多个服务实例共享同一目录。启动时的排他文件句柄用于阻止多写入者，不扫描或杀死其他进程。

---

### 文本 AI

旧 TextAi 适配器使用 OpenAI-compatible `chat/completions`（Harness 与辅助模型另可选 Gemini，见上），供应商必须支持 `response_format: json_object`、`messages` 和 `max_tokens`。旧自然行动最多涉及一次意图提取和一次叙事；新 [理解流程](action-understanding.md) 的首次描述和前两次补充各可请求一次理解，选择后复用既有叙事，第三次仍需补充则直接转裁定。各调用都有服务端超时与额度计数；按钮行动跳过意图提取。`TextAi__TimeoutSeconds` 默认 8 秒，可配置为 1..45 秒；客户端行动请求允许 120 秒，覆盖两次调用和传输余量，普通查询仍为 30 秒。

配置 `TextAi__ApiKey` 和 `TextAi__Model`，需要时配置 `TextAi__Endpoint`。模型名称由供应商提供，本项目不默认选购或调用任何模型。两项只填一项会启动失败，防止误以为 AI 已启用。

以占位说明变量，不要把真实密钥写进项目文件：

```bash
export TextAi__Model='<供应商支持的模型 ID>'
export TextAi__ApiKey='<从本机秘密存储注入>'
```

密钥只在服务端存在，不传入浏览器页面、不进入战役快照。服务端重启后配置生效。[.env.example](../.env.example) 只是变量说明，程序不会自动读取这个文件。

新 AI 理解只返回服务端候选 ID、问题或转裁定；候选确认后仍校验角色、来源和冻结版本，详情见 [行动理解](action-understanding.md)。原系统提示词仍由作者导入；旧 kind/target 提示词仅提供受限兼容，不被程序自动改写。AI 叙事不是事实来源，界面会区分 `ai`、`offline`、`fallback`、`quota`；模型即使输出了不可靠的文字，也没有写状态的接口。当前过滤不能证明自由文本永不矛盾，发布前需要供应商质量评测和更严格的叙事约束。

---

### 图片 AI

配置 `ImageAi__ApiKey`、`ImageAi__Model`，以及可选的 `ImageAi__Endpoint`。它们不复用文本模型密钥和模型 ID。

当前适配器使用 OpenAI-compatible JSON 生成与 multipart 编辑接口，请求地图描述中的 `size: <width>x<height>`，读取 PNG base64。默认发送 `response_format: b64_json`，可通过 `ImageAi__SendResponseFormat=false` 省略。参考编辑必须同时配置 `ImageAi__EditsEndpoint` 和 `ImageAi__AllowReferenceUpload=true`，否则已登记参考图不会上传到供应商。不同图片模型参数并不统一，实际兼容性需要专门验收。当前不下载供应商返回的任意 URL，也不自动跟随重定向。

任务来自明确确认的独立地图规格，保存用户提示原文、请求尺寸、网格比例尺和参考图哈希。每次确认最多外发一次，失败与超时不自动重试；重启时发现中断的 `generating` 地图会标为失败，不再次发送可能已经计费的请求。尚未外发的 `pending` 任务仍由后台处理。新一次生成必须由主持人确认，过期任务不能覆盖它。成功图片按内容哈希保存，相同规格与供应商身份可复用缓存；本地幂等不能保证外部供应商恰好计费一次。

浏览器主持工作台 `/workbench/` 的「地图图册」页提供描述导入、尺寸、网格、比例尺、确认生成和发布。已发布玩家图可在玩家页浏览；图片请求带席位鉴权，不使用公开哈希路由。配置、外部参考 PNG 登记与限制见 [地图指南](maps.md)。地图自动化使用本机测试图与替身，没有进行真实大尺寸质量验收；不要对真实供应商运行测试脚本。对象存储、缓存淘汰和完整公网防护仍未实现。

---

### 存档和恢复

每个战役使用独立 SQLite 数据库保存角色、场景、世界事实与待裁定状态，并在索引表保存完整事件和席位级幂等回执。状态、事件和回执在一个事务中提交，成功后才返回响应。普通快照加载最近 100 个事件；旧事件按序号分页，旧请求按键重放，没有每战役 10000 次行动的原型上限。

服务端只保存战役 token 的 SHA-256。没有账号恢复机制，丢失席位 token 不能由角色名字恢复权限。

备份前先正常停止服务端，复制完整数据目录与额度账本。不要在服务端运行时编辑存档。

内容创作草稿与提示词版本的操作见 [内容指南](content-import.md)。隔离试跑有独立数据库、凭证和事件，服务端永久禁止其文本与图片模型调用；即使主服务已配置真实供应商也不会调用。试跑不覆盖正式战役。旧高级表单的标签页草稿关页前应导出；[输入式准备](input-preparation.md) 和 [Harness 工作区](harness-workspace.md) 已各自持久保存本地草稿。持久化仍不等于跨设备备份或自动服务端提交，清除浏览器站点数据前应显式导出需要保留的内容。

「历史 / 回顾」支持固定截止点分页、确定性回顾、阅读副本导出和可恢复归档。备份、恢复、迁移限制与验证见 [长期历史与存储](history-and-storage.md)。

---

### 联网边界

该版本不是可以直接公网部署的联机服务。虽然网页和服务器已分离，并使用 capability token 和乐观版本控制，已具备独立角色邀请、席位权限与轮询同步；尚无账号系统、HTTP 限流、每用户创建额度或多服务副本。战斗中队友的光标和比划走一条 WebSocket（`GET /api/v1/campaigns/{id}/table/live`，`TableLive`）：第一条消息是席位凭证，之后每条都是整只「手」的现状，服务端验过格式就转给同桌别的席位，只在内存里，不存档、不触发页面重读；其余同步仍靠 `/changes` 长轮询。

新地图通过席位鉴权下载，主持人图、提示词、参考列表和未发布玩家图不向普通队员开放。旧场景图片保留历史公开哈希 URL，不要将其当成私有素材存储。参考 PNG 外发还需单独开启服务端许可。公网部署仍需要 TLS、账号与会话管理、限流、内容审查、用户级滥用防护和运维审计，不能仅将监听地址改成 `0.0.0.0`。

---

### 验证命令

服务端规则、事务、HTTP 与资源检查：

```bash
dotnet run --project tests/DiceRealm.Tests
```

网页逻辑与 Agent Host：

```bash
cd client-workbench && npm test
npm --prefix agent-host test
```

本地 MCP 规则取证需要已安装 Python 的 `mcp`、`httpx` 等 vendor 依赖：

```bash
python scripts/verify_rules.py
```

完整结果写入忽略目录 `artifacts/rule-evidence`，不将完整商业规则文本随项目再分发。

## 改网页时免重建

两个网页在构建时嵌入服务端。开发时设 `Workbench__Directory=<仓库>/client-workbench`，服务端改为直接读这个目录，刷新页面即可看到改动；正式运行不要设置。
