# DM剧本库

新房间的「剧本与提示词」页先显示剧本库。点击某部剧本的启用按钮，一次采用该包的剧本、原样叙事提示词和随附原图；没有第二次确认，也不调用文字或图片模型。手动导入仍可用。空房不会自动选择故事，已有队员保留。管理员在「房间」页建房时也可以直接选剧本库里的剧本，一步建好并开启加入（见[房间加入](room-onboarding.md)）。

已开始的房间只能浏览剧本库，不能替换或重置当前剧情。体验另一部剧本，请在「我的战役」新建房间。启用后的剧本固定，后续提示词仍使用既有编辑/发布流程。

程序本身不附带剧本。用户 2026-12-14 指定后续只用《凡达林失落矿坑》（LMoP，来源 [5e.kiwee.top 中文版](https://5e.kiwee.top/adventure.html#lmop)），原有剧本（《雨桥失信》及其本机实测变体）全部移除。LMoP 是商业冒险，原文整理和原图放在本机 `local-adventures/lmop/`（不入库、不进公开仓库），部署时复制到服务器的剧本库目录。

LMoP 包按原著四章拆成场景：城镇建筑、野外地点各一个场景，地下城按房间分组，每组最多一场剧本战斗。原著里每处的 DM 信息（布局、通路、怪物、战术、陷阱、DC、宝藏、发展）按章写进剧本的 `chapters`，按地点分段交给 AI 主持（1.7.0 起，1.8.0 起只给所在地点，见[剧情判定](harness-runtime.md#剧本正文与剧情判定契约68)）；经验写进 `experience` 表由服务端自动发（2026-12-22；没有对应剧情事实的几条在正文里标「另发」，由主持发）；原著 2014 怪物换成最接近的 2024 数据卡。原著的药水、卷轴和魔法物品写在包的 `items` 里，带完整机制（见[剧本魔法物品](natural-action-effects.md#剧本魔法物品)），由主持用 `party_award` 发放。

LMoP 是系统的默认剧本：本机和 ssh1 的剧本库都放着它，管理员建房时默认选中剧本库里的第一部。

剧本库只显示简介、适用等级、时长、地点/地图数量和可用的启用按钮，不展示版本、来源按钮或外部工具区。包的来源与许可仍保留在后台元数据。

契约55的agent直接使用内置2024工具：`dm_reference`查检定、物件、陷阱、危险和CR指引；`encounter_plan`按实际队伍等级计算预算、选怪或评估混合名单；`treasure_generate`生成个人/宝库战利品方案。无需使用者打开外部网页。来源仍按固定pin核验，不套用2014的遭遇倍率、任意怪物CR反算或战利品表；资料/规划可用不等于支持自动结算。详情见[主持辅助工具](harness-runtime.md#主持辅助工具契约55)。

## 不用模型走一遍

新写或改过剧本后先跑通关检查，它用房间同一套引擎把整部剧本走一遍，不调用模型：

```bash
dotnet run --project tests/DiceRealm.Tests -c Release -- --walkthrough local-adventures/lmop/adventure.json .local/live-web/rules 20
```

- 路线：先动手或先交涉、检定全过或一次性检定全败，共四条固定路线，再加 100 条随机路线。列出到不了的地点、完不成的任务和从未出现的行动；有地点到不了时退出码为 1。
- 战斗（最后一个数字是每场打几次，不写就跳过）：按每场遭遇抵达时的等级，用满状态的四人队和三人队各打一遍，列出胜率、倒地、阵亡和回合数；有战斗打不完时退出码为 1。自动玩家只会朴素地攻击和扶人，胜率是下限，用来找异常，不代表真人水平。

地下城的房间连接以主持版地图为准，改 `exits` 时逐扇门核对。只画在地图上、原文没写的通路要写进 `chapters` 正文：漏了出口，主持能照正文自己开通；正文也没写，它就不知道有这条路。

## 本机包

读取服务端`AdventureLibrary:Directory`指向的目录（未设置时为程序目录下的`adventures/`），每部剧本一个子目录`<id>/`，不下载远程内容。本机实玩服务指向`local-adventures/`。

每包三个必需文件：
- `package.json`：`formatVersion:1`、`id`、`name`、`version`、`summary`、`levels`、`duration`、`source`、`license`、`maps`。
- `adventure.json`：现有`AdventureDocument`，经过同一个`ContentValidator`，不是另一种剧情引擎。
- `prompt.md`：UTF-8原样提示词，经过同一个`HarnessProfiles`校验。

`name/version`须与剧本一致。ID为小写字母数字和短横线；地图文件仅允许包内简单PNG文件名，不接受路径或URL下载。地图项为`{file,sha256,specification,sceneIds,places?}`，可选的`places:[{sceneId,x,y}]`写每个地点在图上的位置（0–1，左上角为原点，照主持版地图量），启用时装成地点标记，队伍的棋子和前往都靠它（《凡达林失落矿坑》1.9.8 起七张图都有）；规格必须带`importSource`；尺寸与PNG实测一致，场景ID属于该剧本。`maps:[]`为合法无原图包，未来仍可按需生成。

库指纹绑定manifest、剧本和提示词原字节；manifest再绑定每张PNG的SHA-256。激活前校验全部PNG、大小、结构和引用，缺失/坏文件拒绝，不把有问题的包当作空白故事。玩家原图在启用时公开，主持原图始终私有。公开的是整张玩家图，没有探索迷雾，来源和视觉描述应可公开；未核比例尺保持`uncalibrated`。

## HTTP、回执与恢复

主持鉴权后：
- `GET /api/v1/campaigns/{id}/content/library`返回`{adventures,canActivate,notice}`，仅摘要/版本/来源/数量/指纹，不读取地图像素、不修改游戏或自动启用。
- `POST /api/v1/campaigns/{id}/content/library/activate`提交`{requestId,expectedVersion,libraryId,hash}`，返回标准`ActionResponse`，`resolution.kind=content.library`。不是由浏览器上传或拼接剧本文本。

复用原`ChangeContent`：授权、主持门禁、原回执、版本、归档，再执行首次设定。已完成同请求先回执，不因库文件移动、当前版本变化或重启再次安装；同请求不同内容冲突。首次设置验证、场景、种子知识与游戏事件/回执仍由原游戏事务拥有。

地图有独立文件生命周期。整包文件先检查，在游戏gate内初始化候选内容并沿`MapCatalog.Create → Import → ConfigureScenes → Publish`装入；全部导入/关联完成后才发布玩家图，最后提交游戏状态。每阶段ID按战役、包指纹、文件和阶段确定，固定使用原阶段版本1/2/3，不使用重放返回的最新版本重新构造请求。失败不报告全部启用；地图阶段可能已持久化，重试原请求继续已有回执，不删除或重生图。这不是跨SQLite与所有PNG文件的全局事务，也不会自动清除失败后留存的原图。

工作台沿现有`ctx.submit`和pending记录恢复，点击后冻结包指纹与房间版本，双击只提交一次；离页、换账户、旧响应与新版本不能继续旧按钮。已确认但刷新失败不重新启用。已启用房间显示新建指引，不加“强制替换”入口。

验证入口：`AdventureLibraryTests`、`ImportedMapTests`、工作台`adventure-library.test.js`；自动图和首次设定原回归保持。真实Pi/MCP配fake图片验证按需扩展风格选择；不把fake像素当作真实地图质量。
