# 房间创建、加入与首次设定

## 使用顺序

1. 管理员在工作台「玩家账号」页给每位玩家开账号（用户名与初始密码），不开放注册。
2. 管理员在工作台「房间」页创建房间：填房间名，从剧本库选一部剧本和难度，一步完成建房、启用剧本与提示词、开启加入，服务端生成共享密码并只返回这一次。也可以选「导入自己的剧本」，建空房后在内容准备页导入剧本 JSON 与原叙事提示词，再到「房间 › 邀请」页设密码开启加入。
3. 建房后进入「房间 › 邀请」页（`#/room`）：显示房间号、本浏览器设置过的密码和「复制邀请链接」。服务端只存密码的慢哈希；换了浏览器看不到原密码时设一个新的。换密码、暂时关闭加入都不换房间号，也不影响已入座的玩家。
4. 玩家打开 `/play/` 用自己的账号登录，在「加入房间」填房间号和密码（或直接打开邀请链接）。「下一步」先核对房间号、密码和空位，错了留在表单上提示；已有席位的账号直接进入。核对通过后完成建卡并提交。角色通过规则检查即入座，不需要审核；每个账号在一个房间只有一个席位。
5. 之后玩家登录即看到「我的房间」，任何设备都能进入；本浏览器上次所在的房间打开页面时直接进入。管理员账号不能在玩家页入座，玩家账号不能登录工作台。

服务器地址就是打开网页的地址。房间号不是互联网服务器发现服务；成员必须连接同一服务。当前运行包只监听本机，远程多人部署仍需另行配置安全的 HTTPS 服务，不自动开放监听或防火墙。

## 草稿和恢复

首次设定的表单草稿保存在当前标签页内存，切换页面可以恢复，刷新或关闭标签页不保证保留；可下载或载入显式备份。它不冒充已有内容作者的 IndexedDB 持久草稿。原文文件保留 CRLF 等原始字节所表示的文本，不因 textarea 读取而静默规范化。提交前冻结本地修订和战役版本；旧版本或确认期间编辑必须重新确认，不自动换版本。

已发送的首次设定和房间设置走工作台既有 sessionStorage 原请求队列。确认成功只清除对应修订，之后刷新失败也不复活旧稿。房间密码属于敏感信息：后端只存慢哈希和随机盐，但尚待确认的完整原请求会保存在本机恢复记录中；不要公开或分享浏览器存储、客户端 profile 或连接文件。成功后密码框清空。

建卡草稿、玩家登录会话和上次所在房间保存在本机浏览器 localStorage，规则修订号变化时草稿重新开始。网页加入请求在发送前保存（记下是哪个账号的），结果未确认时只重试原请求。工作台记住的房间密码同样在本机 localStorage，属于敏感信息。背景加点现在位于属性页，起源页仅选择背景及显示其授予内容；更换背景会清除旧加点，不能沿用无效采用。展示翻译不改变 canonical ID、能力来源或服务端规则。

## HTTP 契约

| 方法与路径 | 字段与结果 |
|---|---|
| `GET /api/v1/accounts/rooms/setup` | 管理员：`{adventures,aiConfigured}` |
| `POST /api/v1/accounts/rooms` | 管理员：`{name,libraryId,difficulty?}`（`easy` / `standard` / `hard`，缺省 `standard`）；201 返回 `{campaignId,roomNumber,password}`，密码只返回这一次 |
| `POST /api/v1/accounts/campaigns` | 管理员：`{name}`，建空房，之后走首次设定 |
| `POST /api/v1/accounts/campaigns/{id}/delete` | 管理员：删除房间，返回 `{ok:true}`。先删战役数据库（连同备份）与房间号，再删该 id 下的地图、主持记录、引用、工作区与存档；房间正在结算行动时 409 `room_busy`，不存在时 404。生成的立绘与图片资源按内容共享，不随房间删除 |
| `POST /api/v1/campaigns/{id}/adventure/setup` | 主持：`{requestId,expectedVersion,adventure,prompt,methods}`；完整验证后同事务首次启用 |
| `GET /api/v1/campaigns/{id}/room` | 主持：`{roomNumber,enabled,version}` |
| `POST /api/v1/campaigns/{id}/difficulty` | 主持：`{requestId,expectedVersion,difficulty}`；对还没布阵的遭遇生效，见[遭遇强度](standard-combat.md#遭遇强度) |
| `POST /api/v1/campaigns/{id}/room` | 主持：`{requestId,expectedVersion,enabled,password}`；开启必须给合法新密码，关闭时 password 为空 |
| `POST /api/v1/rooms/check` | 玩家账号 Bearer：`{roomNumber,password}`；只读，返回 `{campaignId}`（已有席位）或 `{campaignId:null}`（可以建卡加入）；错误与加入相同 |
| `POST /api/v1/rooms/join` | 玩家账号 Bearer：`{roomNumber,password,requestId,build}`；返回 `{snapshot}` |
| `GET /api/v1/accounts/campaigns` | 管理员：全部房间，每项带 `roomNumber`（开过加入才有）与 `players`（在座角色名）；玩家：自己有席位的房间，每项带 `character`（该房间里的角色名）、`characterLevel` 与 `characterClass`（构筑写了职业才有），入口的房间卡据此显示职业图画和等级 |

账户会话访问战役：管理员是主持；玩家账号只能以自己在该房间的席位行动，没有席位为 403。不再有匿名建房接口。

加入在战役事务内检查当前密码、归档、容量（无角色主持最多四个玩家）、接纳条件（不在战斗、没人倒地、没有待投掷）和完整 BuildEvaluator，任何拒绝均无半角色。已入座的玩家再次提交同一 requestId 返回原席位（不再校验密码，换密码后仍可确认）；同一 requestId 改了内容为 409 `idempotency_conflict`；已入座再用新 requestId 为 409 `already_joined`；被移出房间的账号再加入为 401。

核对与加入共用限流。加入正文上限 64KiB，每网络 peer 每分钟 20 次、进程全局每分钟 120 次，不信任转发头；429 带 Retry-After，客户端保留原请求。不存在的房间、错误密码和关闭的新加入统一为 401 `room_access_denied`，不返回房间或角色资料。客户端只有明确拒绝才清掉原请求；超时、429、5xx、登录过期仍保留原请求等重试。

## 实现与验证入口

所有者：[RoomService](../server/DiceRealm.Server/Application/RoomService.cs)、[InitialAdventureService](../server/DiceRealm.Server/Application/InitialAdventureService.cs)、[RoomDirectory](../server/DiceRealm.Server/Infrastructure/RoomDirectory.cs)、[AccountEndpoints](../server/DiceRealm.Server/Api/AccountEndpoints.cs)；工作台 `views.js`/`room-settings.js`/`room-invite.js`/`initial-adventure.js`；玩家页 `play/entrance.js`/`play/join.js`。

自动回归：`RoomTests`、`InitialAdventureTests`、`room-settings.test.js`、`initial-adventure.test.js`、`RoomJoinSyncTests`、`FullCharacterBuilderTests`。测试使用本机供应商替身，不能作为在线语言或制图质量证明。AI按需地图的用途、未标定与恢复边界见[地图协议](maps.md)。
