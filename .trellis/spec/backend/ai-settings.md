# AI 配置、运行参数与用量

## 1. 范围
工作台全局主/辅助文字模型及独立图片服务设置、运行时模型快照、供应商用量与新运行输出Token行为。用户已明确取消人工解锁、重复确认和应用额度；不要按旧任务记录恢复这些门槛。配置服务是唯一所有者，战役host token不代表全局权限。

## 2. 签名
`GET/POST /api/v1/operator/ai-settings`；`POST /api/v1/operator/ai-settings/test`；`GET /api/v1/operator/ai-settings/tests/{requestId}`。前端`createOperatorApi({fetchImpl,accessToken}={})`冻结已登录管理员账户会话并携带Bearer；不使用战役token。保存字段和探测请求以`AiSettingsEdit`、`AiProbeRequest`为准；独立requestId、expectedVersion和原回执不变。

## 3. 合同
- 主模型与生图模型是必需服务（用户2026-12-07）：没有「启用」开关，保存时主模型须有地址、模型与密钥，`AiSettingsEdit.Image` 必填且须有生成接口、模型与密钥，缺任一项拒绝 `invalid_ai_settings`；辅助模型可留空，填全才使用；故事之外的小段文字（建卡的「AI 代写」）经 `IHarnessModel.Helper()` 用它，没配就用主模型。不再提供“不能生图”时的替代路径（空白方格已删除）。
- `AiImageEdit` 只配置 OpenAI-compatible Images 的完整生成/编辑 endpoint、model、key action、参考上传与 response_format；不套文字 provider 协议。保存不探测/不生图，实际地图与头像队列才外发；工作台不为测试配置多生成一张图片。GET仅返回 `hasApiKey`。未保存过配置时图片取 ImageAi bootstrap。`ConfiguredImages`在调用时捕获不可变快照，Claim之后供应商身份若改变，Generate在HTTP与预算前拒绝`image_provider_changed`，在途调用保持旧快照；缓存身份算法不变。
- 主模型与辅助模型均可选择`openai-responses`、`openai-chat`或`gemini`，以明确Provider选择决定协议，不按模型名猜测，也不强制辅助走OpenAI。Gemini使用Base URL + `/models/{model}:generateContent`、`x-goog-api-key`及`contents`；OpenAI使用`/chat/completions`、Bearer及`messages`，已有完整OpenAI Endpoint仍兼容。`openai-responses`使用Base URL + `/responses`：调用方仍按聊天格式书写，`OpenAiResponsesHandler`在请求日志外层统一翻译请求并把事件流读回聊天格式，始终`stream:true`（有的供应商只收流式），流内的失败按对应HTTP状态重试；日志保存的是真实外发正文。选择Gemini或Responses时清除完整Endpoint模式，地址由用户明确填写，不偷偷改代理前缀。
- `TextProviderProtocol`复用`HarnessProviderSettings`的地址/认证规则，统一辅助文本、内容准备与连通探测的请求格式和正文提取，不拥有重试或业务状态。Gemini结构化辅助请求用`systemInstruction`保留作者system各段原文、`responseMimeType=application/json`要求JSON；过滤thought分段，不将思考当正文，按Gemini usageMetadata记Token。实际准备仍按完整wire正文检查字节上限并严格解析proposal；切换Provider不改变已捕获的请求配置。
- 页面打开自动GET，直接编辑/保存，保存和连通测试各自点击即执行，不加解锁或二次确认。保存不外发；测试只测试已保存的配置，一次真实请求，未知结果不自动重发。`confirmProviderUse:true`由明确测试按钮携带，不要求额外弹窗。
- 用户 2026-12-24 要求任何配置都能在网页上改：管理员账户会话在哪里登录都够用，与其他后台接口一样，不看来源地址、Host、Origin，也没有专用请求头。会话只走 `Authorization` 头、不用 cookie，跨站页面无从冒用；不开放跨源CORS。
- 运行参数（超时、重试、步数、调用上限）的名字、默认值和范围只写在 `Infrastructure/RuntimeSettings.cs`，与模型同一次保存、同一版本号和回执（`AiSettingsEdit.Runtime`，缺的保持原值）。保存后经 `RuntimeOverlay` 盖在环境变量之上立即生效，用到时才读取，不在构造时存一份；只存与环境变量或默认值不同的，改回去就等于删掉。小数（温度）按 `Scale` 份的整数保存和传输（109 即 1.09），环境变量里写小数本身。监听地址、目录和可执行文件路径属于部署，不进网页。
- 不生成或读取旧operator access-token文件。已有旧文件留在原处但不作为鉴权依据。
- 密钥仅服务端持久化，不回显。新请求冻结配置；已在途请求保持原快照；替换模型不强行续接不兼容旧运行。keep/replace/clear明确，GET不返回secret。冲突/未知保留原requestId与原正文；页内密钥不写浏览器持久存储。
- `ProviderBudget`默认全部-1不限额，`ProviderUsage.Unlimited=true`且`RemainingToday=-1`；0和正数只兼容显式旧配置。不限额仍持久记录尝试与供应商实际Token，不重置账本。新版统一Test入口显式传三项文字-1，避免继承旧日常的小额度。图片限额始终沿明确参数（默认-1），显式0仍有效。
- 新`HarnessLimits.ProviderDefaultOutput=true`使宿主发送`MaxTokens=0`，OpenAI/Gemini仅在正值时分别写`max_tokens`/`maxOutputTokens`；辅助生成/测试同样不写输出上限。旧运行缺标记时沿用旧协议，保持精确回放。取消累计100000 Token续发拦截；供应商限制、上下文容量、运行防失控循环/超时及传输大小边界仍存在，不宣称无限上下文。

## 4. 校验与错误
账户会话缺失/失效→401，普通账户→403。配置格式、版本冲突及原请求正文冲突仍按存储边界拒绝，错误不打印密钥。运行参数不认识或超出范围→`invalid_ai_settings`，整次不保存；环境变量里超出范围则启动失败。限额小于-1无效；不限额不能因剩余额度-1被错误拒绝。

## 5. 正常、兼容与拒绝
正常：管理员打开设置→读取→编辑→直接保存，后续调用使用新配置。兼容：旧调用回执/用量账本/显式日常额度保留；旧运行按原Token字段重放。拒绝：战役主持（不是管理员）修改服务器密钥、保存后自动发收费探测、切模型清零用量。

## 6. 验证
`AiSettingsTests.ImageSettingsAndFrozenCalls`覆盖图片bootstrap、保留密钥的再次保存、密钥不回显、回执、在途切配置不变、Claim后身份变化零外发、重启，以及清空主模型或图片密钥被拒；工作台图片卡保存/原正文重试不发probe。`AiSettingsTests.NativeHelperProtocolAcrossConsumers`覆盖Gemini helper实际探测/叙事/准备三路径的URI、认证头、contents、原prompt、JSON模式、thought过滤、无输出cap、用量及切回OpenAI后旧准备快照不变；工作台另断言辅助可选Gemini并持久发送真实选择。`AiSettingsTests.RuntimeNumbersHoldAtOnce`覆盖运行参数即时生效、重启保持、改回默认和越界拒绝。`AiSettingsTests`覆盖公网域名下管理员可用、非管理员拒绝、无新access-token文件、密钥不回显、CAS/回执、在途快照及OpenAI无输出cap；`ResourceTests.UnlimitedUsageRemainsDurable`超过旧上限并重建保持用量；`HarnessBudgetTests`覆盖累计Token超过旧阈值继续及幂等；`HarnessGeminiTests.TransportPartsAndPrivateMetadata`断言0时省略输出字段；agent-host测试覆盖新0/旧4096；工作台`ai-settings.test.js`覆盖自动读取、无确认和未知原请求恢复。浏览器须用新嵌入资源验证，不以磁盘JS代替；不调用真实供应商作自动回归。

## 7. 正误
错误：把固定自动头变成新密码，去掉UI确认但后端仍要求operator secret，或用`max_tokens:null`冒充省略。正确：已登录admin直接读取、保存、测试；用量继续记录，新请求完全省略输出上限字段。
