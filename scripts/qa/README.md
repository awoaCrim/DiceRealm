# 玩家页检查（/play/）

两步，各管各的：冒烟看主要流程还走不走得通，真实 Chrome 看画面好不好用。

## 冒烟

```sh
cd client-workbench && npm run smoke
```

自己构建、起三间测试房间（真实 Pi、假模型，不花钱）、开一个看不见的 Chrome，走完就全部关掉，约 1 分钟。十五步：登录进房、队长不等人开团、说一句话并掷骰、正文里捡到却没记账的东西由核对补进背包（只补一次）、从货车拿东西再放回去、看板写了拿掉再撤销、私信只到勾了的人手里、两人同时改一条看板、新账号凭房号和密码走到建卡（手机宽度）、挑战守卫投先攻、闪避并结束回合到第 2 轮、重画时动画不断、两指缩放、长按地图再取消、没被发现的敌人不漏底（两个席位）。按钮要真的看得见、点得到才算；页面抛错、控制台报错、自己的文件或接口回 4xx/5xx 都算失败。失败时打印当时的页面文字和服务端日志，截图在 `artifacts/smoke/`，后面依赖它的步骤跳过。

不用装依赖；Chrome 不在常见位置时用 `CHROME=/path/to/chrome`。

## 读模型请求

```sh
python3 scripts/qa/read-request.py              # 最近 20 次
python3 scripts/qa/read-request.py 6215 --full  # 一次的概况、疑点和全文
```

改了提示词、工具或发给模型的资料，用真实模型走一轮，再读这一轮的请求。

## 实机

在自己的 Chrome 里点。页面文件在构建时嵌入服务端，改动后先重新构建。

测试项目能起一间现成的房间：独立的临时数据目录、真实 Pi、假模型，不花钱。状态文件须不存在；建一个同名加 `.stop` 的文件就结束。

```sh
dotnet build tests/DiceRealm.Tests && mkdir -p .local/play
# 探索：一次检定、一段旁白、一条私信；末尾加 opening 从开场开始
dotnet run --no-build --project tests/DiceRealm.Tests -- --play-browser .local/play/state.json
# 战斗：堤道守卫，站在已发布的 12×8 战术图上
dotnet run --no-build --project tests/DiceRealm.Tests -- --play-combat-browser .local/play/fight.json [场景] [random]
```

战斗的场景：不写是战士；`wizard` 魔法飞弹、Shield 与死亡豁免，`caster` 区域法术与专注，`party` 两个席位，`ambush` 两个席位遇上谁都没发现的伏兵，`dying` 倒地，`first-aid` 急救，`trap` 全队陷阱，或任一职业 ID（如 `paladin`、`cleric`、`sorcerer`）。骰子是写好的，用完后 d20 一律为 10；加 `random` 用正常的随机骰。

进房：打开状态文件里 `baseUrl` 的 `/play/`，在控制台把 `state` 换成状态文件的内容运行一次。第二个席位换一个主机名（如 `b.localhost`）再做一遍，`accessToken` 用 `guestToken`。

```js
const state={/* 状态文件 */},id='fixture';
localStorage['dicerealm.play.account.v1']=JSON.stringify({accessToken:state.accessToken,user:{id,username:id,isAdmin:false,disabled:false}});
localStorage['dicerealm.play.room.v1']=JSON.stringify({userId:id,campaignId:state.campaignId});location.reload();
```

看什么见[验证规范](../../.trellis/spec/verification.md)和[视觉规范](../../.trellis/spec/frontend/visual-game.md)。
