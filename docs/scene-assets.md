# 场景插图

玩家页在叙事后面垫一张当前场景的氛围插图：压暗、边缘渐隐、极慢推移，新图交叉淡入；系统设置减少动态效果时静止。它只是背景，没有坐标和比例，不和战术地图混用（战术地图见 [地图图册与生图](maps.md)）。

---

### 生成

- **从不阻塞**：快照只读取已画好的图。场景没有图时 `sceneArt` 为 `null`，玩家看到的是暗色桌面和正文；图画好后下一次快照带上它，客户端淡入。
- **何时排队**：读取战役快照时，把玩家所在场景、一步可达的相邻场景、以及剧本里 `preGenerate: true` 的场景排进后台队列（已归档和离线试跑的战役不排）。没有配置图片供应商时不记录任何东西，配置后再排。
- **按模组共享**：插图身份是「画风版本 + 场景对玩家可见的标题与概述 + 剧本的 `imagePrompt`、`styleProfile`、`visualConstraints`」的哈希，与房间无关。同一模组在所有房间里每个场景只画一次；场景变体改了标题或概述，就是一张新图。
- **不重发**：后台 [ArtWorker](../server/DiceRealm.Server/Infrastructure/ArtWorker.cs) 一次画一张（先场景，后 NPC 头像），发出前先把记录标成 `generating`。因重启中断的，下次有人看到时重画；没等到结果或被供应商拒绝的隔 1、4、16、64 小时各再试一次，最多五次，仍不行就留空。
- **提示词**：[SceneArt](../server/DiceRealm.Server/Application/SceneArt.cs) 只放场景对玩家可见的文字，要求宽幅电影感远景、中间留静、无前景人物与文字。尺寸请求 1536×1024，供应商可能返回相近比例。

存储在数据目录的 `scene-art/`（记录）和 `scene-art-images/`（按内容哈希命名的 PNG）。

### NPC 头像

同一套 [ArtCatalog](../server/DiceRealm.Server/Infrastructure/ArtCatalog.cs)：玩家能知道的剧本 NPC（世界视图里的 `npcs`）在读取快照时排队画头肩像，身份是「画风版本 + 名字 + `summary` + 剧本可选的 `appearance`」的哈希，同模组所有房间共用。[NpcPortraits](../server/DiceRealm.Server/Application/NpcPortraits.cs) 与玩家头像同一画风，尺寸 1024×1024。画好前世界视图里的 NPC 没有 `portrait`。模组所有遭遇（含 DM 临时遭遇）的敌人也提前排队，身份是「画风版本 + 遭遇里的名字 + 规则生物（`rulesId` 末段）+ 类型」的哈希；战斗中敌方单位带 `portrait`。剧本 NPC 上场打架（`npcId`）和他作为 NPC 是同一张脸：两边哪张画好了就用哪张，都没有时才画一张。一场里同一种敌人有好几个时轮流用三张脸，差别写进描述，所以各是各的哈希；另外两张只画队伍所在场景的那场和正在打的那场，走到哪儿画到哪儿，其余遭遇每种只提前画一张；眼前这场排在所有等画的前面。存储在 `npc-portraits/` 与 `npc-portraits-images/`。

---

### 接口

| 接口 | 行为 |
|---|---|
| 快照 `sceneArt` | `{id, contentHash, width, height}`，未画好时为 `null` |
| `GET /api/v1/campaigns/{id}/scene-art/{artId}?contentHash=` | 战役成员鉴权后返回 WebP（首次请求时由原 PNG 转成，存在原图旁），浏览器按内容哈希长期缓存；哈希不符或未就绪返回 404 |
| 快照 `world.npcs[].portrait`、`combat.units[].portrait`（敌方） | 同上形状；未画好时省略 |
| `GET /api/v1/campaigns/{id}/npc-portraits/{artId}?contentHash=` | 同上，返回 NPC 或敌人头像 |

---

### 验证

[场景插图测试](../tests/DiceRealm.Tests/SceneArtTests.cs) 检查：进入场景时快照不等图、相邻场景一起排队、画好后快照带上并可鉴权下载、第二个房间复用同一张图且不再调用供应商、重启后没有遗留排队。
