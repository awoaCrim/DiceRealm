namespace DiceRealm.Server.Application;

// Contract 63 tool catalog: every tool as the host sees it, plus the four tools the combat host sees differently.
internal static class HarnessToolCatalog
{
    public const string Json = """
{
  "tools": [
    {
      "name": "tools_open",
      "description": "取出不常用的工具，下一次请求起可用，直到这条输入结束。需要几个就一次写全。可取出：",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": { "names": { "type": "array", "minItems": 1, "maxItems": 8, "items": { "type": "string", "maxLength": 64 } } },
        "required": ["names"]
      }
    },
    {
      "name": "context_read",
      "description": "补查 execution_state 里没有的资料；context、scene、supplies 已经在帧里时不必重读。scope：context 当前公开情境；character 本人完整角色卡；items 物品检索（名称、ID 或片段，offset/limit 分页）；scene 当前场景的入场原文；supplies 本地已记录的物资。检索到的物品只说明有这种物品，不说明此地有。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "scope": {
            "enum": [
              "context",
              "character",
              "items",
              "scene",
              "supplies"
            ]
          },
          "query": {
            "type": "string",
            "maxLength": 120
          },
          "offset": {
            "type": "integer",
            "minimum": 0
          },
          "limit": {
            "type": "integer",
            "minimum": 1,
            "maximum": 24
          }
        },
        "required": []
      }
    },
    {
      "name": "actions_list",
      "description": "列出当前可用的行动及其目标、来源和消耗。execution_state 里已经有，通常不必调用。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {},
        "required": []
      }
    },
    {
      "name": "actions_propose",
      "description": "执行一个当前候选行动。只在候选的完整含义、范围和后果符合玩家意图时使用。候选带 choices 时，candidateId 填里面所选那一项的 id。返回结果，或进入等待玩家确认、投掷。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "moved": {
            "type": "array",
            "maxItems": 8,
            "description": "before 说完之后场上每个人各在哪里，写法同 world_record 的 moved：standing 里的人一个不漏，没挪动的写 stays。没有 before 时填 []。",
            "items": {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "who": { "type": "array", "minItems": 1, "maxItems": 12, "items": { "type": "string", "maxLength": 80 }, "description": "在那里的人的名字。" },
                "to": { "type": "string", "maxLength": 80, "description": "没挪动写 stays；走到某人身边写那个人的名字；挡在自己人前头、横在他们和对面之间写 front（退回来守着也算）；躲到自己人身后写 back；退开、和对面拉开距离写 away；到最近的火堆边写 fire；回自己原来守的位置写 post；回到队伍进来的入口写 entrance。" }
              },
              "required": ["who", "to"]
            }
          },
          "before": {
            "type": "array",
            "maxItems": 12,
            "description": "接下来要掷骰或开战时必填：先发给全桌看的叙事，写清发生了什么、为什么突然要掷骰或动手（探头一看，屋里两个人抄起了家伙）；停在结果之前，不写成败，不写骰子和规则。它先出现在故事里，投掷框随后才弹出。别的行动不填。",
            "items": {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "speaker": {
                  "type": "string",
                  "maxLength": 24,
                  "description": "这一段里开口的人，写他的名字：在场的人和敌人用 names.here、资料和棋子上的名字，新来的人从 names.spare 挑一个。不写行当、种族、甲乙丙丁或编号。你自己跳出故事对玩家说话，写「主持」。没人开口就不写这一项。"
                },
                "text": {
                  "type": "string",
                  "minLength": 1,
                  "maxLength": 600,
                  "description": "一段正文，动作、神态和说出口的话顺着写在一起，话放在“”里（巴克头也没抬，“不打？”）；接话接得快时可以只有一句“话”，页面会标出是谁说的。speaker 是「主持」时，直接写你要对玩家说的话。"
                }
              },
              "required": [
                "text"
              ]
            }
          },
          "placeName": {
            "type": "string",
            "maxLength": 16,
            "description": "选了标着 nameless 的候选时必填：玩家还不知道那里叫什么，照他们此刻看得出的起个名字（「西北的窄径」「石阶下的门」），提议、地图和记录都用它。那里有什么、归谁所有不写进去。"
          },
          "candidateId": {
            "type": "string",
            "maxLength": 64
          },
          "drawn": {
            "type": "string",
            "maxLength": 160,
            "description": "选开战候选、而玩家说了拿什么兵器动手（“拔出短弓”“抄起匕首”）时填背包里那件的 id：先攻之前就握在手里，不用另选换装。没说换的不填，手里还是原来那件。"
          },
          "unseen": {
            "type": "boolean",
            "description": "选开战候选、而对面还没发觉队伍时填 true（从暗处放箭、趁他们背对着扑上去）：引擎替没掷过隐匿的人掷一次，和每个敌人的被动察觉比，没察觉的遭突袭。凭的是眼前的局面，不凭玩家说自己偷袭。已经照面或说过话的不填。before 写到动身摸近为止，没掷出来之前不写已经到了跟前。"
          },
          "asleep": {
            "type": "array",
            "maxItems": 8,
            "description": "睡着的敌人，写名字，一群全都是的写他们是什么（红标帮恶霸）：他们更难听见动静，没醒的开打时仍昏睡，挨了打或轮到自己才醒。",
            "items": {
              "type": "string",
              "maxLength": 80
            }
          },
          "surprised": {
            "type": "array",
            "maxItems": 8,
            "description": "剧本写明自动遭到突袭、或根本不可能有防备的敌人（门被撞开时正埋头赌钱的醉汉），写名字，一群全都是的写他们是什么（红标帮恶霸）：不比隐匿，直接遭突袭。",
            "items": {
              "type": "string",
              "maxLength": 80
            }
          },
          "afflicted": {
            "type": "array",
            "maxItems": 8,
            "description": "开打前身上已经有状态的敌人，整场都带着：剧本写他们喝得烂醉（Poisoned）、被捆着（Restrained）。",
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": ["name", "condition", "cause"],
              "properties": {
                "name": { "type": "string", "maxLength": 80, "description": "名字；一群全都是的写他们是什么（红标帮恶霸）。" },
                "condition": { "enum": ["Poisoned", "Blinded", "Deafened", "Restrained"] },
                "cause": { "type": "string", "maxLength": 40, "description": "玩家看得见的原因，例如「喝得烂醉」。" }
              }
            }
          },
          "agreed": {
            "type": "array",
            "maxItems": 8,
            "description": "table.words 里已经说了同去、同意的队友（写角色名），服务器不再问他们。没表态或反对的不写。",
            "items": {
              "type": "string",
              "maxLength": 80
            }
          }
        },
        "required": [
          "candidateId"
        ]
      }
    },
    {
      "name": "checks_result",
      "description": "读取本人已有的检定结果，不掷骰。scope=current 这条输入；scope=scene 本场景历次检定的规格和结果，用来认出已经检定过的事。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "scope": {
            "enum": [
              "current",
              "scene"
            ]
          },
          "offset": {
            "type": "integer",
            "minimum": 0
          },
          "limit": {
            "type": "integer",
            "minimum": 1,
            "maximum": 8
          }
        },
        "required": []
      }
    },
    {
      "name": "world_record",
      "description": "保存这条输入已经成立的叙事和信息。narrative 是公共第三人称，可以为空；privateMessages 每条写给实际收件人（recipientIds，可多人），第二人称，只写故事。memory（最多 6 条，公开）：更新才写 id，用已提供的。settled 填这一步已经了结的旧记录 id，不用重写。companions 是此刻起跟着队伍走的全部人物（id 或名字），人有变化才写，没人跟了就写 []。许下的承诺、欠着的事和没答的问题写成 clue 或 quest，status=active。items、supplies 要有依据。complete 默认 true，结束这条输入；还要继续时设为 false。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "narrative": {
            "type": "array",
            "maxItems": 24,
            "description": "给全桌看的正文，按先后一段一段排，读起来是连着的文字：有人开口的那一段写上 speaker，动作、神态和话写在一起。长短看事情，一句就够的只给一句（“门从里面闩死了。”）。人物说话像真人聊天，只说一个点，没讲过的东西顺口说明是什么。要对玩家本人说的（做不到、提醒、规则）用 speaker=「主持」另起一段。没有可写的就给空数组。",
            "items": {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "speaker": {
                  "type": "string",
                  "maxLength": 24,
                  "description": "这一段里开口的人，写他的名字：在场的人和敌人用 names.here、资料和棋子上的名字，新来的人从 names.spare 挑一个。不写行当、种族、甲乙丙丁或编号。你自己跳出故事对玩家说话，写「主持」。没人开口就不写这一项。"
                },
                "text": {
                  "type": "string",
                  "minLength": 1,
                  "maxLength": 600,
                  "description": "一段正文，动作、神态和说出口的话顺着写在一起，话放在“”里（巴克头也没抬，“不打？”）；接话接得快时可以只有一句“话”，页面会标出是谁说的。speaker 是「主持」时，直接写你要对玩家说的话。"
                }
              },
              "required": [
                "text"
              ]
            }
          },
          "memory": {
            "type": "array",
            "maxItems": 6,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": [
                "kind",
                "name",
                "summary",
                "status",
                "sceneId"
              ],
              "properties": {
                "id": {
                  "type": "string",
                  "description": "更新已有记录时填它的 id；新建不写。"
                },
                "kind": {
                  "enum": [
                    "npc",
                    "quest",
                    "place",
                    "clue",
                    "deed"
                  ],
                  "description": "quest：队伍接下来能去做的事，有人开了赏格或托了事就记，不等他们答应；一件事一条，名字写成目标，不超过 10 个字（“找回刚铎”“赶走路上的强盗”“领护送酬金”），summary 第一句写眼下该去哪儿、做什么，有酬劳就写明多少；玩家的任务栏只列它；clue：只是知道了的事；deed：队伍出了名的事迹。"
                },
                "name": {
                  "type": "string",
                  "maxLength": 80
                },
                "summary": {
                  "type": "string",
                  "maxLength": 800,
                  "description": "玩家在手记里逐字读到（写了 unseen=true 的除外）：只写队伍亲眼见过、亲耳听过的。他们还不知道的真相一个字也不写，“某某不知道他已经死了”同样是泄底。"
                },
                "status": {
                  "enum": [
                    "known",
                    "active",
                    "resolved"
                  ]
                },
                "sceneId": {
                  "type": "string"
                },
                "named": {
                  "type": "boolean",
                  "description": "kind=npc 时必填 true：name 是他自己的名字：剧本或玩家说出过的，或从 names.spare 挑的（自己另编的不收），他是铁匠还是守卫写在 summary。没有名字的先起名再记。"
                },
                "unseen": {
                  "type": "boolean",
                  "description": "队伍还没看见、也没听说的真相填 true，写明 sceneId：只有你读得到，队伍到了那个地点会再给你看（dmOnly）。他们看见了，就用同一个 id 更新，不再写 unseen。"
                }
              }
            }
          },
          "seen": {
            "type": "array",
            "maxItems": 12,
            "description": "公开正文里，此刻就在队伍眼前的剧本人物和敌人：人物写全名或 id，敌人写剧本遭遇的 id。服务器照它把人摆上地图。已经在图上的、自己造的路人不用写；没有就不填。",
            "items": { "type": "string", "maxLength": 80 }
          },
          "heard": {
            "type": "array",
            "maxItems": 12,
            "description": "公开正文里说出了名字的剧本人物和地点（谁讲起的都算）：人物写全名或 id，地点写剧本标题。玩家的页面从此用这个名字称呼它，原先照样子起的叫法跟着换掉；没说出名字的不要写，否则就是泄底。",
            "items": { "type": "string", "maxLength": 80 }
          },
          "placeName": {
            "type": "string",
            "maxLength": 16,
            "description": "玩家还不知道这个地方叫什么，屏幕上写着「陌生的地方」。起一个站在这里一眼就叫得出的名字（「林间弯道」「积水的石室」），以后地图和记录都用它。剧本标题里的埋伏、陷阱、主人身份不写进去。"
          },
          "moved": {
            "type": "array",
            "maxItems": 8,
            "description": "场上每个人在写完这段之后各在哪里。standing 里的人一个不漏，在同一处的写在一条里；正文没让他挪动、也没把他写在别处的写 stays。正文说谁围着火堆、退回火边就是 fire，走到谁跟前就写那个人的名字；棋子照这里站。",
            "items": {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "who": { "type": "array", "minItems": 1, "maxItems": 12, "items": { "type": "string", "maxLength": 80 }, "description": "在那里的人的名字。" },
                "to": { "type": "string", "maxLength": 80, "description": "没挪动写 stays；走到某人身边写那个人的名字；挡在自己人前头、横在他们和对面之间写 front（退回来守着也算）；躲到自己人身后写 back；退开、和对面拉开距离写 away；到最近的火堆边写 fire；回自己原来守的位置写 post；回到队伍进来的入口写 entrance。" }
              },
              "required": ["who", "to"]
            }
          },
          "pressure": {
            "enum": ["held", "moved", "over"],
            "description": "眼前有人在逼队伍、等答复，或正在靠近（对峙、盘问、追赶、巡逻将至、火把将尽）时写：held 写完这一轮还僵在原处，moved 局面往前走了一步，over 这件事已经了结（人走了、放行了、答复给过了）。没有这种压力（安全的地方、闲聊、赶路、查看）就不写。"
          },
          "mood": {
            "enum": [
              "calm",
              "tense",
              "mystery",
              "sorrow"
            ],
            "description": "没打起来、气氛却忽然变了才填，给这里的背景音乐换个情绪：平静、紧张、神秘、悲伤。平常不填；换地方和打斗的音乐服务器自己换。"
          },
          "talk": {
            "type": "boolean",
            "description": "这句话只是队员之间说的（商量、提醒、玩笑），没有要做的事，也没有旁人会接话：填 true，narrative 留空，原话照样留在故事里。"
          },
          "left": {
            "type": "array",
            "maxItems": 8,
            "description": "谁的话这一段没有处理，写角色名，服务器接着单独处理他那句：要用他本人的能力、法术、物品或检定才能办；table.beside=true 时还包括要动手、要花费、要走动，或得等另一边结果的话；有 table.rolling 时还包括得等那一掷的结果才接得下去的话。",
            "items": {
              "type": "string",
              "maxLength": 80
            }
          },
          "agree": {
            "type": "boolean",
            "description": "table.proposal 是队友替全队提议的事，正等说话人表态。他这句话是同意填 true，是不去填 false，narrative 留空；没有表态就不填。"
          },
          "answered": {
            "type": "array",
            "maxItems": 8,
            "description": "table.asked 里 table=true 的提问已经由这次的话答了，不用再等。写当时被问的角色名。只问他本人的，等他自己答，不写。",
            "items": {
              "type": "string",
              "maxLength": 80
            }
          },
          "settled": {
            "type": "array",
            "maxItems": 12,
            "items": {
              "type": "string",
              "maxLength": 80
            }
          },
          "companions": {
            "type": "array",
            "maxItems": 8,
            "items": {
              "type": "string",
              "maxLength": 80
            }
          },
          "items": {
            "type": "array",
            "maxItems": 16,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": [
                "itemId",
                "name",
                "quantity",
                "source"
              ],
              "properties": {
                "itemId": {
                  "type": "string",
                  "maxLength": 160,
                  "description": "当前背包或 context_read scope=items 里的确切 id；无机制的自定义物件留空。"
                },
                "name": {
                  "type": "string",
                  "maxLength": 60
                },
                "quantity": {
                  "type": "integer",
                  "minimum": 1,
                  "maximum": 9999
                },
                "source": {
                  "type": "object",
                  "additionalProperties": false,
                  "required": [
                    "kind",
                    "id",
                    "detail"
                  ],
                  "properties": {
                    "kind": {
                      "enum": [
                        "current_scene",
                        "public_memory",
                        "supply"
                      ]
                    },
                    "id": {
                      "type": "string",
                      "minLength": 0,
                      "maxLength": 160
                    },
                    "detail": {
                      "type": "string",
                      "minLength": 1,
                      "maxLength": 240,
                      "description": "依据原文：这次之前就已存在的当前场景导入资料，或当地公开的准备、主持记录，要能支持这件物品、数量和许可。"
                    }
                  }
                }
              }
            }
          },
          "complete": {
            "type": "boolean",
            "description": "默认 true，结束这条输入；false 表示中间记录，继续处理。"
          },
          "supplies": {
            "type": "array",
            "maxItems": 16,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": [
                "id",
                "itemId",
                "name",
                "quantity",
                "unit",
                "permission",
                "source"
              ],
              "properties": {
                "id": {
                  "type": "string",
                  "maxLength": 160,
                  "description": "留空为新建；填已有 id 为更新。同一来源和物品不能重建来补货。"
                },
                "itemId": {
                  "type": "string",
                  "maxLength": 160
                },
                "name": {
                  "type": "string",
                  "maxLength": 60
                },
                "quantity": {
                  "type": "integer",
                  "minimum": 0,
                  "maximum": 9999,
                  "description": "已确定的总库存，包括已被领走的数量。"
                },
                "unit": {
                  "type": "string",
                  "minLength": 1,
                  "maxLength": 24,
                  "description": "一个目录物品单位，例如一卷绳子、一瓶药水。"
                },
                "permission": {
                  "enum": [
                    "allowed",
                    "ask",
                    "unavailable"
                  ]
                },
                "source": {
                  "type": "object",
                  "additionalProperties": false,
                  "required": [
                    "kind",
                    "id",
                    "detail"
                  ],
                  "properties": {
                    "kind": {
                      "enum": [
                        "current_scene",
                        "public_memory"
                      ]
                    },
                    "id": {
                      "type": "string",
                      "minLength": 1,
                      "maxLength": 160
                    },
                    "detail": {
                      "type": "string",
                      "minLength": 1,
                      "maxLength": 240,
                      "description": "依据原文：这次之前就已存在的当前场景导入资料，或当地公开的准备、主持记录，要能支持这件物资、数量和许可。"
                    }
                  }
                }
              }
            }
          },
          "privateMessages": {
            "type": "array",
            "maxItems": 12,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": [
                "recipientIds",
                "text"
              ],
              "properties": {
                "recipientIds": {
                  "type": "array",
                  "minItems": 1,
                  "maxItems": 6,
                  "uniqueItems": true,
                  "items": {
                    "type": "string",
                    "minLength": 1,
                    "maxLength": 80
                  }
                },
                "text": {
                  "type": "string",
                  "minLength": 1,
                  "maxLength": 1024
                },
                "discoveryIds": {
                  "type": "array",
                  "maxItems": 32,
                  "uniqueItems": true,
                  "items": {
                    "type": "string",
                    "minLength": 1,
                    "maxLength": 80
                  }
                }
              }
            }
          }
        },
        "required": [
          "narrative"
        ]
      }
    },
    {
      "name": "ask_player",
      "description": "提问并暂停。问题就是你本人隔着桌子说的话，一句口语（“你是想偷摸拿，还是当着她的面拿？”）。全桌都看得到。问的是他自己要怎么做，只有他能答，队友的话是出主意；问整队的事填 table=true，谁答都算。回答后这条行动继续。问题只用他已经看见、听见、知道的事：只有他本人知道的不写进来；还没发现的机关、埋伏和暗门，不用问句提醒（不问“你确定要踩那条砖缝吗”“要不要先查一下门”），他真这么做就照做的办。可以问打算、选择、态度、角色本人的信息，也可以承接 NPC 的自然问话。提问本身不掷骰、不移动、不推进回合。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "question": {
            "type": "string",
            "minLength": 1,
            "maxLength": 240
          },
          "table": {
            "type": "boolean",
            "description": "问的是整队的事（走哪条路、要不要歇）时填 true：队里谁答了都算。问一个人自己的动作、选择、态度时不填。"
          }
        },
        "required": [
          "question"
        ]
      }
    },
    {
      "name": "skills_list",
      "description": "列出这次运行导入的只读方法。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {},
        "required": []
      }
    },
    {
      "name": "skills_read",
      "description": "按 id 读取一个导入的方法，仅供参考。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "id": {
            "type": "string",
            "maxLength": 64
          }
        },
        "required": [
          "id"
        ]
      }
    },
    {
      "name": "world_search",
      "description": "搜索公开的世界记录（人物、任务、地点、线索）。nextOffset 翻页。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "query": {
            "type": "string",
            "maxLength": 120
          },
          "kind": {
            "enum": [
              "",
              "npc",
              "quest",
              "place",
              "clue",
              "deed"
            ]
          },
          "offset": {
            "type": "integer",
            "minimum": 0,
            "maximum": 8192
          },
          "limit": {
            "type": "integer",
            "minimum": 1,
            "maximum": 6
          }
        },
        "required": [
          "query"
        ]
      }
    },
    {
      "name": "rules_search",
      "description": "搜索本地中文规则，返回预览。nextOffset 翻页。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "query": {
            "type": "string",
            "maxLength": 120
          },
          "category": {
            "enum": [
              "",
              "spell",
              "class",
              "subclass",
              "feature",
              "species",
              "background",
              "feat",
              "equipment",
              "magic_item",
              "monster",
              "condition",
              "rule",
              "language"
            ]
          },
          "offset": {
            "type": "integer",
            "minimum": 0,
            "maximum": 20000
          },
          "limit": {
            "type": "integer",
            "minimum": 1,
            "maximum": 8
          }
        },
        "required": [
          "query"
        ]
      }
    },
    {
      "name": "rules_read",
      "description": "按 id 读取一条规则全文，沿 nextOffset 读到 null。规则文本本身不执行任何机制。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "id": {
            "type": "string",
            "minLength": 1,
            "maxLength": 240
          },
          "offset": {
            "type": "integer",
            "minimum": 0,
            "maximum": 262144
          },
          "limit": {
            "type": "integer",
            "minimum": 1,
            "maximum": 6000
          }
        },
        "required": [
          "id"
        ]
      }
    },
    {
      "name": "world_routes",
      "description": "读取当前场景的剧本出口和公开的动态路线。canTravel 表示可以从这里出发。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "offset": {
            "type": "integer",
            "minimum": 0,
            "maximum": 2048
          },
          "limit": {
            "type": "integer",
            "minimum": 1,
            "maximum": 16
          }
        },
        "required": []
      }
    },
    {
      "name": "world_route_set",
      "description": "开通、修改或封闭从当前地点出发的路，立即生效，不移动队伍、不花时间。同时有几条就一次写进 ways。依据剧本正文或已经发生的事：正文写着相通而系统没有出口，条件没列到但队伍已经弄开了，或者路塌了、被封了。开通后玩家随时能走，所以只接正文里挨着的两处，不开越过中间房间的近路；敌人押送用 party_taken，不用它。sceneId 用剧本正文后面列出的地点 id；去游玩中才出现的地点时改填 memoryId（world_record 记下的公开地点），另一个留空。seconds 是走过去的时间。reason 会显示在路线记录里，不写玩家还不知道的事。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "ways": {
            "type": "array",
            "minItems": 1,
            "maxItems": 8,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "sceneId": { "type": "string", "maxLength": 80 },
                "memoryId": { "type": "string", "maxLength": 80 },
                "seconds": { "type": "integer", "minimum": 1, "maximum": 604800 },
                "bidirectional": { "type": "boolean" },
                "open": { "type": "boolean" },
                "setting": { "enum": ["dungeon", "town", "wild"], "description": "填 memoryId 时写：那里是地下或废墟、人住的地方，还是野外。背景音乐照它选。" }
              },
              "required": ["sceneId", "memoryId", "seconds", "bidirectional", "open"]
            }
          },
          "reason": { "type": "string", "minLength": 1, "maxLength": 500 }
        },
        "required": ["ways", "reason"]
      }
    },
    {
      "name": "story_advance",
      "description": "判定剧情进展。facts 写成立（present=true）或不再成立（present=false）的进展，key 用剧本正文后面列出的 id；任务、出口、人物和经验由服务器跟着更新。retry 写当前地点里已经用掉、现在情况有变可以再试的行动 id；写定的遭遇谈和或化解过、人还在、现在又要动手的，写遭遇 id。没有的一项给空数组。钱和物品另用 party_award；写定的遭遇没开打就化解用 encounter_settle。reason 是你的依据，只有你看得到。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "reason": { "type": "string", "minLength": 1, "maxLength": 500 },
          "facts": {
            "type": "array",
            "maxItems": 8,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "key": { "type": "string", "maxLength": 80 },
                "present": { "type": "boolean" }
              },
              "required": ["key", "present"]
            }
          },
          "retry": { "type": "array", "maxItems": 4, "items": { "type": "string", "maxLength": 80 } }
        },
        "required": ["reason", "facts", "retry"]
      }
    },
    {
      "name": "adventure_read",
      "description": "读剧本里别处的正文，连同那里的出口、行动和进展 id。id 填地点（全文）或章节（概况和各处梗概），用剧本正文里列出的。队伍所在的地点已经在系统提示里，不用读；同一章别处的概况系统提示里也有，只在人没到却要写到那里时读那一处；要去那里就直接选旅行候选，到了全文会自动换进系统提示。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": { "id": { "type": "string", "maxLength": 64 } },
        "required": ["id"]
      }
    },
    {
      "name": "party_rest",
      "description": "让全队休整：short 短休 1 小时，long 长休 8 小时，wait 只等待。玩家说了休息或等到什么时候，until 就写那个时刻（24 小时制，天亮 06:00，天黑 21:00），服务器先等再睡，醒来正好是那时；没说就留空。有人稳定昏迷（party 的 wakesInHours）：short 照样只过 1 小时，没到时候他不醒；wait 留空是等到他醒；long 先等他醒再睡。没人昏迷时 wait 留空是等到可以长休。和人约了期限、歇完就赶不上的，先用 ask_player 说明再问。哪里都能休息，safeRest 不为真的地方有被打扰的风险，在叙事里体现。服务器检查战斗、有没有人在等投掷或确认、长休间隔，不能休息时返回原因。恢复由服务器结算，生命骰和长休后的选择由各人自己决定。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "kind": {
            "type": "string",
            "enum": [
              "short",
              "long",
              "wait"
            ]
          },
          "until": { "type": "string", "maxLength": 5 },
          "agreed": {
            "type": "array",
            "maxItems": 8,
            "description": "table.words 里已经说了同去、同意的队友（写角色名），服务器不再问他们。没表态或反对的不写。",
            "items": {
              "type": "string",
              "maxLength": 80
            }
          }
        },
        "required": [
          "kind",
          "until"
        ]
      }
    },
    {
      "name": "encounter_settle",
      "description": "写定的遭遇不用再打了：没开打就化解，或停手后谈拢；敌人投降、被说服、被吓退或自行离开。依据刚结算的检定和人物动机。服务器把它记为胜利（剧本的胜利效果生效），不再提供这场战斗，并发放经验；战利品另用 party_award。威吓失败、还没谈拢、只是悄悄绕过、敌人打败队伍后走开时不要用。encounterId 用 encounter_read 或候选里的遭遇 id。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "encounterId": { "type": "string", "maxLength": 120 },
          "foes": { "type": "string", "enum": ["surrendered", "agreed", "left", "hostile"], "description": "敌人现在：surrendered 投降，agreed 谈妥、不再拦着队伍，left 逃走或离开，hostile 还在对峙（什么都不记，直接写正文）。" },
          "reason": { "type": "string", "minLength": 1, "maxLength": 300, "description": "怎么化解的，例如「三名恶棍被威吓后投降，交出武器」。" }
        },
        "required": ["encounterId", "foes", "reason"]
      }
    },
    {
      "name": "party_award",
      "description": "发放报酬、宝藏和临场经验。items 把找到或拿到的报酬交给指定队员（actorId），钱币、宝石、魔法物品都可以；钱币照剧本写的种类给，itemId 是 platinum-piece（铂金币）、gold-piece（金币）、electrum-piece（银金币，两枚合一金币）、silver-piece（银币）、copper-piece（铜币）；其余 itemId 可以留空，写剧本或规则书里的确切名字，服务器按名字认出有机制的物品，认不出就是没有机制的物件，不用先查目录。按队伍商量的分法给，没说怎么分就平分或给拿到它的人。experience 平时填 0：打赢或化解遭遇、剧本写定的经验服务器已经自动发了，不要重复；只有主持备注写明「另发」的经验，或玩家做成剧本没写到的大事时才填总数，服务器在存活队员间平分。reason 写依据，例如「克拉格的宝箱」。同一份奖励只发一次。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "reason": {
            "type": "string",
            "minLength": 1,
            "maxLength": 300
          },
          "experience": {
            "type": "integer",
            "minimum": 0,
            "maximum": 100000
          },
          "items": {
            "type": "array",
            "maxItems": 16,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": [
                "actorId",
                "itemId",
                "name",
                "quantity",
                "from",
                "look"
              ],
              "properties": {
                "actorId": {
                  "type": "string",
                  "maxLength": 80
                },
                "itemId": {
                  "type": "string",
                  "maxLength": 160
                },
                "name": {
                  "type": "string",
                  "maxLength": 60
                },
                "quantity": {
                  "type": "integer",
                  "minimum": 1,
                  "maximum": 9999
                },
                "from": {
                  "type": "string",
                  "maxLength": 80,
                  "description": "supplies 里现有的东西写它的 id，服务器从那里扣数；别处新得来的写 loot；从队员身上拿的（倒下、死去的也算）写他的 actorId。"
                },
                "look": {
                  "type": "string",
                  "maxLength": 40,
                  "description": "画成什么图标：挑样子最接近的一样（信写 parchment，宝石写 crystal）。规则书里就有的东西会用它自己的图。"
                }
              }
            }
          }
        },
        "required": [
          "reason",
          "experience"
        ]
      }
    },
    {
      "name": "party_pay",
      "description": "队员的钱或物品离开他时用。actorId 是他；gp、sp、cp 是付出的钱（规则书价目、剧本写的价或谈定的价），自动找零，不够就什么都不扣。items 是买到的物品，itemId 可以留空、写确切名字，服务器按名字认。spent 是用掉、喂掉、丢下、卖掉或送出的物品，itemId 填他背包里的 id 或名字，没拆的套装里的东西也行；交给队友时 to 写对方 actorId，给钱就写 gold-piece。从倒下或死去的队友身上取东西也这样写，actorId 是他。卖得的钱另用 party_award。reason 写做什么、给谁。同一笔只记一次。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "actorId": { "type": "string", "minLength": 1, "maxLength": 80 },
          "reason": { "type": "string", "minLength": 1, "maxLength": 300 },
          "gp": { "type": "integer", "minimum": 0, "maximum": 100000 },
          "sp": { "type": "integer", "minimum": 0, "maximum": 100000 },
          "cp": { "type": "integer", "minimum": 0, "maximum": 100000 },
          "items": {
            "type": "array",
            "maxItems": 16,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": ["itemId", "name", "quantity"],
              "properties": {
                "itemId": { "type": "string", "maxLength": 160 },
                "name": { "type": "string", "maxLength": 60 },
                "quantity": { "type": "integer", "minimum": 1, "maximum": 9999 }
              }
            }
          },
          "spent": {
            "type": "array",
            "maxItems": 16,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": ["itemId", "quantity"],
              "properties": {
                "itemId": { "type": "string", "minLength": 1, "maxLength": 160 },
                "quantity": { "type": "integer", "minimum": 1, "maximum": 9999 },
                "to": { "type": "string", "maxLength": 80, "description": "交给队友写他的 actorId；放在脚边、搁下或放回原处写 here，放进货车、箱子写 stores 里它的 id，之后还能从 supplies 里拿回来；用掉、卖掉的留空。" }
              }
            }
          }
        },
        "required": ["actorId", "reason"]
      }
    },
    {
      "name": "party_store",
      "description": "队伍放东西的地方：货车、驮骡、营地、旅馆的箱子、藏赃点（execution_state 的 stores）。store 写已有的 id：with=true 带着走，false 留在这里（货车进不去的林间小径、洞口、楼上，先留下再进去）；gone=true 卖掉、丢了或交出去了，里面还有东西就写 goods：gone 跟着一起没了，here 卸下来留在这里。新得来的不写 store，写 name 和 kind。items 只用来点清：正文或委托书写着整批的货（一车面粉、一箱药），而 supplies 里还没有，第一次有人去拿之前把整批记下，数目照原文，没写数目就按常理定死一个，之后只从里面扣。拿出来用 party_award（from 写 supplies 的 id），放进去用 party_pay（spent.to 写 store 的 id）。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "store": { "type": "string", "maxLength": 80 },
          "name": { "type": "string", "maxLength": 24 },
          "kind": { "enum": ["wagon", "animal", "camp", "chest", "cache"] },
          "with": { "type": "boolean" },
          "gone": { "type": "boolean" },
          "goods": { "enum": ["gone", "here"] },
          "items": {
            "type": "array",
            "maxItems": 24,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": ["name", "quantity", "unit"],
              "properties": {
                "name": { "type": "string", "minLength": 1, "maxLength": 60 },
                "quantity": { "type": "integer", "minimum": 1, "maximum": 9999 },
                "unit": { "type": "string", "minLength": 1, "maxLength": 24 }
              }
            }
          },
          "reason": { "type": "string", "minLength": 1, "maxLength": 300 }
        },
        "required": ["reason"]
      }
    },
    {
      "name": "handout_give",
      "description": "队员拿到能读能看的东西（信、告示、名单、契约、地图）时，把上面的原文交进他们的手记，随时能翻。title 是它叫什么；text 是纸上的字，剧本有原文就照抄，只有大意就写成它本来的样子，不加旁白。to 只写先看到的人的 actorId，全桌都看得到就不写。mapId 是随它交出的地图。纸本身归谁，另用 party_award 记。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "title": { "type": "string", "minLength": 1, "maxLength": 60 },
          "text": { "type": "string", "maxLength": 4000 },
          "to": { "type": "array", "minItems": 1, "maxItems": 6, "uniqueItems": true, "items": { "type": "string", "minLength": 1, "maxLength": 80 } },
          "mapId": { "type": "string", "maxLength": 80 }
        },
        "required": ["title", "text"]
      }
    },
    {
      "name": "party_condition",
      "description": "剧情让队员身上多了或没了一个状态时用，战斗外。present=true：被捆住、铐住（Restrained）、蒙住眼睛（Blinded）、喝了迷药（Poisoned、Incapacitated）等；present=false：挣脱、被解开、药性过去。actorIds 列出同一情况的人；cause 是玩家看得见的原因，例如“双手被反绑在背后”。状态记在角色身上，一直留到你解除：被束缚的人不能走动，全队也不能动身。兵器被收走另用 party_gear。有风险的挣脱先 check_request，成了再解除。检定失败造成的状态写在 check_request 的 onFailure，法术和药水用候选，不在这里记。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "actorIds": {
            "type": "array",
            "minItems": 1,
            "maxItems": 6,
            "uniqueItems": true,
            "items": { "type": "string", "minLength": 1, "maxLength": 80 }
          },
          "condition": { "enum": ["Restrained", "Blinded", "Deafened", "Poisoned", "Frightened", "Charmed", "Incapacitated", "Prone"] },
          "present": { "type": "boolean" },
          "cause": { "type": "string", "minLength": 1, "maxLength": 60 }
        },
        "required": ["actorIds", "condition", "present", "cause"]
      }
    },
    {
      "name": "party_gear",
      "description": "剧情里队员的兵器和盾牌被缴走，或还回来、夺回来时用，战斗外。taken=true：从身上收走，写明 holder（在谁手里，或放在哪里）；taken=false：把被缴走的还给他，要先有依据（打赢了、谈成了、摸到了）。省略 items 就是全部，只涉及其中几件时写名字，和叙事一致。护甲、钱和别的东西不动。被捆不等于被缴，两件事分开记；用 party_taken 押走时服务器会一并收走。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "actorIds": {
            "type": "array",
            "minItems": 1,
            "maxItems": 6,
            "uniqueItems": true,
            "items": { "type": "string", "minLength": 1, "maxLength": 80 }
          },
          "taken": { "type": "boolean" },
          "holder": { "type": "string", "minLength": 1, "maxLength": 60 },
          "items": {
            "type": "array",
            "maxItems": 16,
            "items": { "type": "string", "minLength": 1, "maxLength": 60 }
          }
        },
        "required": ["actorIds", "taken", "holder"]
      }
    },
    {
      "name": "party_taken",
      "description": "敌人把被俘的全队押到别处时用：每个活着的队员都被束缚或昏迷才行。sceneId 是押去的地点，seconds 是一路走多久，照正文的距离算（一天约 24 英里）。直接到，不用先开路，也不给队伍留下路。escorted=true 表示这里那场遭遇的敌人一起跟去，另派的人来押就填 false。服务器走时间、收走兵器、移动全队和跟去的敌人；队员的遗体留在原地。reason 写谁押、为什么，只有你看得到。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "sceneId": { "type": "string", "minLength": 1, "maxLength": 120 },
          "seconds": { "type": "integer", "minimum": 1, "maximum": 604800 },
          "escorted": { "type": "boolean" },
          "reason": { "type": "string", "minLength": 1, "maxLength": 300 }
        },
        "required": ["sceneId", "seconds", "escorted", "reason"]
      }
    },
    {
      "name": "spell_record",
      "description": "两种施法用它：战斗外施在队伍以外的人或物身上（治疗俘虏、照亮石像），用 target 写明是谁；没有完整规则卡的法术（多数2环以上法术、卷轴）。其余由玩家的施法选项结算。optionId 取 context_read scope=character 的 spellRoutes 里本人可用的那一条。服务器扣除法术位、充能或卷轴，卷轴环阶高于本人能施放的会先掷施法属性检定，需要专注的开始专注；法术的效果由你按法术说明裁定，需要豁免时用 check_request。reason 写施法对象和方式。同一次施法只记一次。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "optionId": {
            "type": "string",
            "minLength": 1,
            "maxLength": 200
          },
          "target": {
            "type": "string",
            "maxLength": 80
          },
          "reason": {
            "type": "string",
            "minLength": 1,
            "maxLength": 300
          }
        },
        "required": [
          "optionId",
          "reason"
        ]
      }
    },
    {
      "name": "item_enhance",
      "description": "剧本里的地点或力量让一件非魔法的武器、护甲或盾牌暂时变成魔法物品时用（如法术锻造炉：+1，持续 1d12 小时）。actorId 是物主，itemId 用该角色物品栏里的 id；bonus 是加值，dice 和 die 是小时骰（服务器掷）。到时自动失效。reason 写依据。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "actorId": { "type": "string", "minLength": 1, "maxLength": 80 },
          "itemId": { "type": "string", "minLength": 1, "maxLength": 200 },
          "bonus": { "type": "integer", "minimum": 1, "maximum": 3 },
          "dice": { "type": "integer", "minimum": 1, "maximum": 4 },
          "die": { "type": "integer", "enum": [4, 6, 8, 10, 12, 20] },
          "reason": { "type": "string", "minLength": 1, "maxLength": 300 }
        },
        "required": ["actorId", "itemId", "bonus", "dice", "die", "reason"]
      }
    },
    {
      "name": "map_request",
      "description": "为当前公开场景生成一张玩家地图，生成后自动发布。purpose：region 区域、settlement 城镇、tactical 战术、schematic 示意。tactical 可以用 tacticalScale.longEdgeFeet（10–160，默认 120）定整张图长边的尺数。战术图请求会等出图完成再返回。同一场景同一用途只生成一次，失败不会自动重试，不要重复请求。生成后不会自动选图或移动单位。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "kind": {
            "enum": [
              "world",
              "region",
              "settlement",
              "dungeon",
              "battle"
            ]
          },
          "purpose": {
            "enum": [
              "region",
              "settlement",
              "tactical",
              "schematic"
            ]
          },
          "tacticalScale": {
            "type": "object",
            "additionalProperties": false,
            "required": [
              "longEdgeFeet"
            ],
            "properties": {
              "longEdgeFeet": {
                "type": "number",
                "minimum": 10,
                "maximum": 160
              }
            }
          }
        },
        "required": [
          "kind",
          "purpose"
        ]
      }
    },
    {
      "name": "map_look",
      "description": "看当前地图的画面。摆放、移动单位或描写空间关系之前先看；图片从下一次请求起附上，这条输入里看过就不用再看。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {},
        "required": []
      }
    },
    {
      "name": "token_read",
      "description": "读取一个可见单位的实际详情。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "entityId": {
            "type": "string",
            "minLength": 36,
            "maxLength": 36
          }
        },
        "required": [
          "entityId"
        ]
      }
    },
    {
      "name": "token_spawn",
      "description": "把队员、board.sources 里的单位或新出现的单位摆到当前地图上；已经在图上的会移到新位置。位置由你按场景和图片决定，不问玩家。新出现的生物都要有名字：从 names.spare 里挑，之后沿用返回的名字和 entityId。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "mapId": { "type": "string", "minLength": 36, "maxLength": 36 },
          "spawns": {
            "type": "array",
            "minItems": 1,
            "maxItems": 32,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": ["x", "y"],
              "properties": {
                "id": { "type": "string", "maxLength": 160, "description": "摆谁：board.sources 或 board.state.tokens 里的 id，队员也可以用 actorId。剧本里没有的新单位不填。" },
                "x": { "type": "number", "minimum": 0, "maximum": 1 },
                "y": { "type": "number", "minimum": 0, "maximum": 1 },
                "name": { "type": "string", "maxLength": 120, "description": "新单位的名字，生物从 names.spare 里挑；其余沿用原名，不用填。" },
                "summary": { "type": "string", "maxLength": 2400 },
                "iconKey": { "enum": ["", "goblin", "wolf", "skeleton", "zombie", "spider", "bear", "boar", "npc", "chest"], "description": "棋子上的图样，没有合适的留空。" },
                "kind": { "enum": ["creature", "object"], "description": "新单位是物件时填 object。" }
              }
            }
          }
        },
        "required": ["mapId", "spawns"]
      }
    },
    {
      "name": "token_move",
      "description": "移动当前地图上的一个可见单位（坐标 0–1，可带途经点）。探索中移动队员不需要确认，昏迷或死去的人被拖着、背着走也用它；战斗中只能移动当前行动者，并遵守战斗规则。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "mapId": {
            "type": "string",
            "minLength": 36,
            "maxLength": 36
          },
          "entityId": {
            "type": "string",
            "minLength": 36,
            "maxLength": 36
          },
          "destination": {
            "type": "object",
            "additionalProperties": false,
            "required": [
              "x",
              "y"
            ],
            "properties": {
              "x": {
                "type": "number",
                "minimum": 0,
                "maximum": 1
              },
              "y": {
                "type": "number",
                "minimum": 0,
                "maximum": 1
              }
            }
          },
          "path": {
            "type": "array",
            "maxItems": 64,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": [
                "x",
                "y"
              ],
              "properties": {
                "x": {
                  "type": "number",
                  "minimum": 0,
                  "maximum": 1
                },
                "y": {
                  "type": "number",
                  "minimum": 0,
                  "maximum": 1
                }
              }
            }
          },
          "snap": {
            "type": "boolean"
          }
        },
        "required": [
          "mapId",
          "entityId",
          "destination"
        ]
      }
    },
    {
      "name": "token_update",
      "description": "更正单位公开的名字、描述或图标（goblin、wolf、skeleton、zombie、spider、bear、boar、npc、chest）。不改任何数值。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "mapId": {
            "type": "string",
            "minLength": 36,
            "maxLength": 36
          },
          "entityId": {
            "type": "string",
            "minLength": 36,
            "maxLength": 36
          },
          "appearance": {
            "type": "object",
            "additionalProperties": false,
            "required": [
              "name"
            ],
            "properties": {
              "name": {
                "type": "string",
                "minLength": 1,
                "maxLength": 120
              },
              "summary": {
                "type": "string",
                "maxLength": 2400
              },
              "iconKey": {
                "enum": ["", "goblin", "wolf", "skeleton", "zombie", "spider", "bear", "boar", "npc", "chest"]
              },
              "visibility": {
                "const": "player"
              }
            }
          }
        },
        "required": [
          "mapId",
          "entityId",
          "appearance"
        ]
      }
    },
    {
      "name": "token_remove",
      "description": "把单位从当前探索地图上移走，不删除它的身份和数据。战斗中离场走战斗规则。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "mapId": {
            "type": "string",
            "minLength": 36,
            "maxLength": 36
          },
          "entityId": {
            "type": "string",
            "minLength": 36,
            "maxLength": 36
          }
        },
        "required": [
          "mapId",
          "entityId"
        ]
      }
    },
    {
      "name": "check_request",
      "description": "发起本人在战斗外的能力检定或豁免。主动检定必须给 dc；对抗藏起来的敌人时填 encounterId，不给 dc。sourceId 和 quote 是场景出处，reason 是私有依据。失败会受伤时写 onFailure。玩家确认后投掷。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "before": {
            "type": "array",
            "maxItems": 12,
            "description": "主动检定和豁免必填：先发给全桌看的叙事，写清角色在做什么、出了什么状况、为什么悬着；停在结果之前，不写成败和规则。投掷框自己会报是哪一项检定，不用再叫一遍；只有这次难在哪、失手会怎样值得先告诉他时，最后才加一段 speaker=「主持」，不报 DC。它先出现在故事里，投掷框随后才弹出。检定本身要瞒着队友时填空数组。",
            "items": {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "speaker": {
                  "type": "string",
                  "maxLength": 24,
                  "description": "这一段里开口的人，写他的名字：在场的人和敌人用 names.here、资料和棋子上的名字，新来的人从 names.spare 挑一个。不写行当、种族、甲乙丙丁或编号。你自己跳出故事对玩家说话，写「主持」。没人开口就不写这一项。"
                },
                "text": {
                  "type": "string",
                  "minLength": 1,
                  "maxLength": 600,
                  "description": "一段正文，动作、神态和说出口的话顺着写在一起，话放在“”里（巴克头也没抬，“不打？”）；接话接得快时可以只有一句“话”，页面会标出是谁说的。speaker 是「主持」时，直接写你要对玩家说的话。"
                }
              },
              "required": [
                "text"
              ]
            }
          },
          "ability": {
            "enum": [
              "strength",
              "dexterity",
              "constitution",
              "intelligence",
              "wisdom",
              "charisma"
            ]
          },
          "skill": {
            "type": "string",
            "maxLength": 40,
            "description": "所选属性下的标准技能，例如 Stealth 或 隐匿；纯属性检定留空；豁免时必须留空。"
          },
          "dc": {
            "type": "integer",
            "minimum": 5,
            "maximum": 30,
            "description": "主动检定和豁免必填（5–30），投掷前定好。作者写了就用作者的。对抗藏起来的敌人时不填。"
          },
          "mode": {
            "enum": [
              "normal",
              "advantage",
              "disadvantage"
            ],
            "default": "normal"
          },
          "because": {
            "type": "string",
            "maxLength": 40,
            "description": "mode 填了优势或劣势时必写：几个字说清为什么，玩家在骰子旁边看到，例如“搀着走不稳的人”“绳子湿滑”。只写玩家知道的，不写对面的察觉和数目。"
          },
          "sourceId": {
            "type": "string",
            "minLength": 1,
            "maxLength": 160
          },
          "quote": {
            "type": "string",
            "minLength": 1,
            "maxLength": 800
          },
          "passive": {
            "type": "boolean"
          },
          "encounterId": {
            "type": "string",
            "maxLength": 80
          },
          "checkType": {
            "enum": [
              "ability",
              "save"
            ],
            "default": "ability",
            "description": "ability 为能力或技能检定；save 为豁免（skill 留空）。"
          },
          "reason": {
            "type": "string",
            "maxLength": 500,
            "default": "",
            "description": "主持私有依据：要判定的事、当前条件和选这个难度的理由。"
          },
          "onFailure": {
            "type": "object",
            "additionalProperties": false,
            "description": "只在失败会伤到角色时填写（陷阱、坠落、危险、毒物）。只影响剧情的失败不填。",
            "properties": {
              "damage": {
                "type": "object",
                "additionalProperties": false,
                "required": [
                  "source",
                  "type"
                ],
                "properties": {
                  "source": {
                    "enum": [
                      "setback",
                      "deadly",
                      "quoted",
                      "falling"
                    ],
                    "description": "setback 轻度或 deadly 致命：按危险严重度，服务器按角色等级取骰；quoted：用 quote 里写明的骰子；falling：坠落。"
                  },
                  "type": {
                    "enum": [
                      "Acid",
                      "Bludgeoning",
                      "Cold",
                      "Fire",
                      "Force",
                      "Lightning",
                      "Necrotic",
                      "Piercing",
                      "Poison",
                      "Psychic",
                      "Radiant",
                      "Slashing",
                      "Thunder"
                    ],
                    "description": "强酸 Acid、钝击 Bludgeoning、寒冷 Cold、火焰 Fire、力场 Force、闪电 Lightning、黯蚀 Necrotic、穿刺 Piercing、毒素 Poison、心灵 Psychic、光耀 Radiant、挥砍 Slashing、雷鸣 Thunder。"
                  },
                  "dice": {
                    "type": "string",
                    "maxLength": 20,
                    "description": "仅 quoted：与 quote 一致的骰子，例如 2d10 或 1d6+2。"
                  },
                  "feet": {
                    "type": "integer",
                    "minimum": 10,
                    "maximum": 500,
                    "description": "仅 falling：坠落尺数，10 的倍数。"
                  }
                }
              },
              "halfOnSuccess": {
                "type": "boolean",
                "default": false,
                "description": "仅豁免：成功时受一半伤害，而不是不受伤。"
              },
              "conditions": {
                "type": "array",
                "maxItems": 3,
                "items": {
                  "enum": [
                    "Blinded",
                    "Charmed",
                    "Deafened",
                    "Frightened",
                    "Incapacitated",
                    "Paralyzed",
                    "Poisoned",
                    "Prone",
                    "Restrained",
                    "Stunned",
                    "Unconscious"
                  ]
                }
              },
              "minutes": {
                "type": "integer",
                "minimum": 0,
                "maximum": 1440,
                "description": "状态持续的分钟数（1–1440）；倒地以外的状态必填。"
              },
              "exhaustion": {
                "type": "integer",
                "minimum": 0,
                "maximum": 2
              }
            }
          },
          "wholeParty": {
            "type": "boolean",
            "default": false,
            "description": "同一检定或豁免也要求在场每位活着的队友各自投掷，各自承担 onFailure。"
          },
          "teammates": {
            "type": "array",
            "maxItems": 5,
            "uniqueItems": true,
            "items": {
              "type": "string",
              "minLength": 1,
              "maxLength": 80
            },
            "description": "同一检定或豁免还波及的队友（party 中的 actorId），各自投掷、各自承担 onFailure。不与 wholeParty 同用。"
          },
          "finds": {
            "type": "boolean",
            "description": "这里有敌人藏着：这次过了，他就看出他们全部，写 true；开战后他们在他眼里不再藏着。查的是别的（脚印、箭羽、动静从哪来），过了也看不出他们，写 false。"
          }
        },
        "required": [
          "ability",
          "skill",
          "sourceId",
          "quote"
        ]
      }
    },
    {
      "name": "encounter_read",
      "description": "读取当前遭遇的主持私有信息：名单、位置、隐匿骰和每个人的发现。observations.unpresentedIds 是已经成立、还没交给本人的发现。readPreload.encounter 已提供时不必再读。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {},
        "required": []
      }
    },
    {
      "name": "encounter_prepare",
      "description": "建立或绑定当前场景的一场遭遇。建立：不填 encounterId，terrain=[]；rulesId 用 encounter_plan 中 playable 的怪物；给每个敌人写 name（他是什么：地精哨兵，名字由服务器起）和当前地图上的位置；躲藏的敌人填 hidingCover 和 hidingReason，服务器为每个躲藏者掷一次隐匿。绑定（实际开战时）：填原 encounterId，按原名单顺序给每个敌人在战术图上的新坐标，并给 terrain（以 0 起的格坐标）；不填 hiding 字段，不会新增敌人或重掷。被拒绝时按回执修正。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "required": [
          "mapId",
          "sourceId",
          "quote",
          "layoutReason",
          "enemies",
          "terrain"
        ],
        "properties": {
          "mapId": {
            "type": "string",
            "maxLength": 36
          },
          "sourceId": {
            "type": "string",
            "minLength": 1,
            "maxLength": 120
          },
          "quote": {
            "type": "string",
            "minLength": 1,
            "maxLength": 800
          },
          "layoutReason": {
            "type": "string",
            "minLength": 1,
            "maxLength": 500
          },
          "enemies": {
            "type": "array",
            "minItems": 1,
            "maxItems": 16,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": [
                "rulesId",
                "name",
                "tactic",
                "x",
                "y"
              ],
              "properties": {
                "rulesId": {
                  "type": "string",
                  "maxLength": 80
                },
                "name": {
                  "type": "string",
                  "minLength": 1,
                  "maxLength": 80
                },
                "tactic": {
                  "enum": [
                    "engage",
                    "ranged",
                    "withdraw"
                  ]
                },
                "x": {
                  "type": "number",
                  "minimum": 0,
                  "maximum": 1
                },
                "y": {
                  "type": "number",
                  "minimum": 0,
                  "maximum": 1
                },
                "hidingCover": {
                  "enum": [
                    "",
                    "three-quarters-cover",
                    "total-cover"
                  ]
                },
                "hidingReason": {
                  "type": "string",
                  "maxLength": 500
                }
              }
            }
          },
          "terrain": {
            "type": "array",
            "maxItems": 35,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": [
                "x",
                "y",
                "terrain"
              ],
              "properties": {
                "x": {
                  "type": "integer",
                  "minimum": 0,
                  "maximum": 31
                },
                "y": {
                  "type": "integer",
                  "minimum": 0,
                  "maximum": 31
                },
                "terrain": {
                  "enum": [
                    "blocked",
                    "difficult",
                    "half-cover",
                    "three-quarters-cover",
                    "gap",
                    "fire",
                    "topple"
                  ]
                }
              }
            }
          },
          "encounterId": {
            "type": "string",
            "minLength": 1,
            "maxLength": 80
          }
        }
      }
    },
    {
      "name": "encounter_engage",
      "description": "为已保存的运行时遭遇开始实际战斗，开启各玩家的先攻确认。surprisedActors 只列真正没察觉、且有仍然隐藏的敌人为依据的队员（2024 突袭 = 先攻劣势）。不用于威胁或搜索。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "required": [
          "encounterId",
          "reason",
          "surprisedActors"
        ],
        "properties": {
          "encounterId": {
            "type": "string",
            "maxLength": 80
          },
          "reason": {
            "type": "string",
            "minLength": 1,
            "maxLength": 500
          },
          "surprisedActors": {
            "type": "array",
            "maxItems": 6,
            "items": {
              "type": "string",
              "maxLength": 80
            }
          }
        }
      }
    },
    {
      "name": "combat_delegate",
      "description": "在先攻之前，把实际开始的整场战斗交给独立的战斗主持。填原 encounterId；reason 和 continuity 写动机、关系、原话和被打断的意图。需要遭遇布局已绑定、全员在战术图上、没有待确认的事。已经在打时，它接管同一场战斗。被拒绝时什么都不保存。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "before": {
            "type": "array",
            "maxItems": 12,
            "description": "先发给全桌看的叙事：敌人怎样出现、谁先动了手、为什么打起来；停在交手之前。它先出现在故事里，先攻随后才叫。",
            "items": {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "speaker": {
                  "type": "string",
                  "maxLength": 24,
                  "description": "这一段里开口的人，写他的名字：在场的人和敌人用 names.here、资料和棋子上的名字，新来的人从 names.spare 挑一个。不写行当、种族、甲乙丙丁或编号。你自己跳出故事对玩家说话，写「主持」。没人开口就不写这一项。"
                },
                "text": {
                  "type": "string",
                  "minLength": 1,
                  "maxLength": 600,
                  "description": "一段正文，动作、神态和说出口的话顺着写在一起，话放在“”里（巴克头也没抬，“不打？”）；接话接得快时可以只有一句“话”，页面会标出是谁说的。speaker 是「主持」时，直接写你要对玩家说的话。"
                }
              },
              "required": [
                "text"
              ]
            }
          },
          "unseen": {
            "type": "boolean",
            "description": "对面还没发觉队伍、队伍就动手时填 true：引擎替没掷过隐匿的人掷一次，和每个敌人的被动察觉比，没察觉的遭突袭。"
          },
          "asleep": {
            "type": "array",
            "maxItems": 8,
            "description": "睡着的敌人，写名字，一群全都是的写他们是什么（红标帮恶霸）：他们更难听见动静，没醒的开打时仍昏睡，挨了打或轮到自己才醒。",
            "items": {
              "type": "string",
              "maxLength": 80
            }
          },
          "surprised": {
            "type": "array",
            "maxItems": 8,
            "description": "剧本写明自动遭到突袭、或根本不可能有防备的敌人（门被撞开时正埋头赌钱的醉汉），写名字，一群全都是的写他们是什么（红标帮恶霸）：不比隐匿，直接遭突袭。",
            "items": {
              "type": "string",
              "maxLength": 80
            }
          },
          "afflicted": {
            "type": "array",
            "maxItems": 8,
            "description": "开打前身上已经有状态的敌人，整场都带着：剧本写他们喝得烂醉（Poisoned）、被捆着（Restrained）。",
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": ["name", "condition", "cause"],
              "properties": {
                "name": { "type": "string", "maxLength": 80, "description": "名字；一群全都是的写他们是什么（红标帮恶霸）。" },
                "condition": { "enum": ["Poisoned", "Blinded", "Deafened", "Restrained"] },
                "cause": { "type": "string", "maxLength": 40, "description": "玩家看得见的原因，例如「喝得烂醉」。" }
              }
            }
          },
          "encounterId": {
            "type": "string",
            "minLength": 1,
            "maxLength": 160
          },
          "reason": {
            "type": "string",
            "minLength": 1,
            "maxLength": 1000
          },
          "continuity": {
            "type": "array",
            "maxItems": 8,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": [
                "kind",
                "text"
              ],
              "properties": {
                "kind": {
                  "enum": [
                    "observation",
                    "statement",
                    "promise",
                    "relationship",
                    "open_question"
                  ]
                },
                "text": {
                  "type": "string",
                  "minLength": 1,
                  "maxLength": 240
                }
              }
            }
          }
        },
        "required": [
          "before",
          "encounterId",
          "reason",
          "continuity"
        ]
      }
    },
    {
      "name": "combat_history_read",
      "description": "读取战斗经过。scope：sessions 列出可读的已结束战斗；events 公开结果和本人发现；discoveries 只读本人发现；inputs 本人的问答和笔记；units 最终单位结果；people、corrections 当前人物资料和更正。nextAfter 翻页。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "sessionId": {
            "type": "string",
            "format": "uuid"
          },
          "scope": {
            "enum": [
              "sessions",
              "events",
              "discoveries",
              "inputs",
              "units",
              "people",
              "corrections"
            ]
          },
          "after": {
            "type": "integer",
            "minimum": 0
          },
          "through": {
            "type": "integer",
            "minimum": 0
          },
          "limit": {
            "type": "integer",
            "minimum": 1,
            "maximum": 8
          }
        },
        "required": [
          "scope"
        ]
      }
    },
    {
      "name": "opening_commit",
      "description": "保存正式开场，全桌读到同一段。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "seen": {
            "type": "array",
            "maxItems": 12,
            "description": "公开正文里，此刻就在队伍眼前的人物：写 people 里的 id。服务器照它把人摆上地图。已经在图上的、自己造的路人不用写；没有就不填。",
            "items": { "type": "string", "maxLength": 80 }
          },
          "heard": {
            "type": "array",
            "maxItems": 12,
            "description": "公开正文里说出了名字的剧本人物和地点（谁讲起的都算）：人物写全名或 id，地点写剧本标题。玩家的页面从此用这个名字称呼它；没说出名字的不要写，否则就是泄底。",
            "items": { "type": "string", "maxLength": 80 }
          },
          "placeName": {
            "type": "string",
            "maxLength": 16,
            "description": "玩家还不知道这个地方叫什么，屏幕上写着「陌生的地方」。起一个站在这里一眼就叫得出的名字（「林间弯道」「积水的石室」），以后地图和记录都用它。剧本标题里的埋伏、陷阱、主人身份不写进去。"
          },
          "public": {
            "type": "array",
            "maxItems": 24,
            "description": "开场正文，一段一段排：每段一两句，有人开口的那一段写上 speaker，动作和话写在一起。",
            "items": {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "speaker": {
                  "type": "string",
                  "maxLength": 24,
                  "description": "这一段里开口的人，写他在 people 里的名字；资料没起名的从 names 里挑一个。不写行当、种族、甲乙丙丁或编号。没人开口就不写这一项。"
                },
                "text": {
                  "type": "string",
                  "minLength": 1,
                  "maxLength": 600,
                  "description": "一段正文，动作、神态和说出口的话顺着写在一起，话放在“”里（巴克头也没抬，“不打？”）；接话接得快时可以只有一句“话”，页面会标出是谁说的。"
                }
              },
              "required": [
                "text"
              ]
            }
          }
        },
        "required": [
          "public"
        ]
      }
    },
    {
      "name": "story_shared_read",
      "description": "读取玩家公开发表的话（包括转述）。那是说话者的说法，不是已证实的事实。nextAfter 翻页。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "after": {
            "type": "integer",
            "minimum": 0
          },
          "limit": {
            "type": "integer",
            "minimum": 1,
            "maximum": 8
          }
        },
        "required": []
      }
    },
    {
      "name": "map_select",
      "description": "选择当前场景的一张已发布玩家地图（id 和版本）。不移动单位；下一轮会附上新图，先看图再摆位。战斗中锁定的地图不能换。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "mapId": {
            "type": "string",
            "format": "uuid"
          },
          "mapVersion": {
            "type": "integer",
            "minimum": 1
          }
        },
        "required": [
          "mapId",
          "mapVersion"
        ]
      }
    },
    {
      "name": "ctx_search",
      "description": "剧情回忆：搜索公开交流和本人收到的私人历史。用 ctx_expand 读全文。nextOffset 翻页。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "query": {
            "type": "string",
            "maxLength": 240
          },
          "offset": {
            "type": "integer",
            "minimum": 0
          },
          "limit": {
            "type": "integer",
            "minimum": 1,
            "maximum": 8
          }
        },
        "required": [
          "query"
        ]
      }
    },
    {
      "name": "ctx_expand",
      "description": "展开一条历史原文：ref 取自历史或 ctx_search。沿 nextOffset 读到 null。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "ref": {
            "type": "string",
            "minLength": 12,
            "maxLength": 12
          },
          "offset": {
            "type": "integer",
            "minimum": 0
          },
          "limit": {
            "type": "integer",
            "minimum": 1,
            "maximum": 6000
          }
        },
        "required": [
          "ref"
        ]
      }
    },
    {
      "name": "combat_yield",
      "description": "让一个还站着的敌人不打了，投降或逃跑（flee=true）：劝降、威吓或交涉打动了他，或局势让他失去斗志。依据人物动机和刚结算的检定；剧本写了投降或逃跑条件的敌人，服务器会在他的回合开始时自己判定。投降者留在原地、不再行动、不再算作对手。逃跑的人从他自己的回合起往出口跑，走多远、挨不挨借机攻击由服务器结算，跑出地图才算逃掉，在那之前仍可以追打；没有路可逃就转身接着打。剩下的敌人都倒下、逃掉或投降时服务器判定胜利。只在没有人的反应或豁免等着、轮到玩家决定时使用。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "unitId": { "type": "string", "description": "不打了的敌方单位 id。" },
          "flee": { "type": "boolean", "description": "true：他逃跑；默认投降。" },
          "to": { "type": "string", "description": "逃跑时写他要去的地点 id（剧本正文列着这里的出口）；不写就走最近的出口。" },
          "reason": { "type": "string", "maxLength": 200, "description": "他为什么不打了：依据的话语、检定或局势。" },
          "more": { "type": "boolean", "description": "玩家这句话还有别的事没做完时填 true；默认做完这一步就结束。" }
        },
        "required": ["unitId", "reason"]
      }
    },
    {
      "name": "combat_condition",
      "description": "候选里没有的即兴做法让场上的人多了或没了一个状态：撒沙迷眼（Blinded）、扯下帷幔罩住、绊倒（Prone）、用绳子套住（Restrained）、挣开绳套。成不成由你按情理判断；有悬念时写 saveAbility 和 saveDc，服务器替目标掷豁免。占用当前玩家的动作就 action=true。until=turn 到目标下回合结束，stays 留到你解除。不改伤害和生命。只在轮到玩家决定时使用。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "unitId": { "type": "string", "description": "谁的状态变了。" },
          "condition": { "enum": ["Restrained", "Blinded", "Deafened", "Poisoned", "Frightened", "Charmed", "Incapacitated", "Prone"] },
          "present": { "type": "boolean" },
          "cause": { "type": "string", "minLength": 1, "maxLength": 60, "description": "玩家看得见的原因。" },
          "until": { "enum": ["turn", "stays"] },
          "action": { "type": "boolean" },
          "saveAbility": { "enum": ["strength", "dexterity", "constitution", "intelligence", "wisdom", "charisma"] },
          "saveDc": { "type": "integer", "minimum": 5, "maximum": 30 },
          "more": { "type": "boolean", "description": "玩家这句话还有别的事没做完时填 true；默认做完这一步就结束。" }
        },
        "required": ["unitId", "condition", "present", "cause"]
      }
    },
    {
      "name": "combat_truce",
      "description": "双方停手，战斗当场结束，没有胜负：对面接受了队伍的投降，或谈妥了放人、交换、各走各路。或者队员倒下后，对面有理由留活口（要赎金、要俘虏、只想赶人走）。活着的敌人还在原地；有队友站着时，倒地的人还没脱险，全队都倒下时算对面替他们止住了血。之后怎么处置由剧情主持接着演。只要你写了对面肯停手，就必须用它：不用的话，下一个回合他们照样攻击。对面不肯就不用。没有人的反应或豁免等着时使用。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": { "reason": { "type": "string", "minLength": 1, "maxLength": 200, "description": "对面为什么肯停手：依据的话语、检定或局势。条件写进接下来的正文。" } },
        "required": ["reason"]
      }
    },
    {
      "name": "combat_return",
      "description": "还没掷先攻时，把场面交回探索主持：玩家改了主意，要撤走、休息、谈判、赶路，或者根本打不起来。未投的先攻作废，敌人留在原处，之后仍可开战。已经掷过先攻就不能用，在战斗里撤离或劝降。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": { "reason": { "type": "string", "minLength": 1, "maxLength": 500, "description": "谁想做什么，写给探索主持接着办：例如「战士提议退回旅店，牧师要短休」。" } },
        "required": ["reason"]
      }
    },
    {
      "name": "dm_reference",
      "description": "内置 2024 主持速查：checks（DC）、objects（物件 AC 和生命）、traps、hazards、cr。只读。",
      "inputSchema": {
        "type": "object",
        "properties": {
          "topic": {
            "type": "string",
            "enum": [
              "checks",
              "objects",
              "traps",
              "hazards",
              "cr"
            ]
          }
        },
        "required": [
          "topic"
        ],
        "additionalProperties": false
      }
    },
    {
      "name": "encounter_plan",
      "description": "按队伍的实际等级规划遭遇：用 query 和 count 找符合经验预算的怪物，或评估给定的名单。playable=true 的怪物可以用于 encounter_prepare。只做规划，不创建遭遇。",
      "inputSchema": {
        "type": "object",
        "properties": {
          "difficulty": {
            "type": "string",
            "enum": [
              "low",
              "moderate",
              "high"
            ]
          },
          "query": {
            "type": "string",
            "maxLength": 120
          },
          "count": {
            "type": "integer",
            "minimum": 1,
            "maximum": 1000
          },
          "monsters": {
            "type": "array",
            "maxItems": 12,
            "items": {
              "type": "object",
              "properties": {
                "id": {
                  "type": "string"
                },
                "count": {
                  "type": "integer",
                  "minimum": 1,
                  "maximum": 1000
                }
              },
              "required": [
                "id",
                "count"
              ],
              "additionalProperties": false
            }
          },
          "offset": {
            "type": "integer",
            "minimum": 0
          },
          "limit": {
            "type": "integer",
            "minimum": 1,
            "maximum": 8
          }
        },
        "required": [
          "difficulty"
        ],
        "additionalProperties": false
      }
    },
    {
      "name": "treasure_generate",
      "description": "按挑战等级掷一份 2024 财宝。玩家搜身、翻找，而剧本没写这里有什么时用；剧本写了的以剧本为准。只掷不发，发放用 party_award。",
      "inputSchema": {
        "type": "object",
        "properties": {
          "challengeRating": {
            "type": "number",
            "minimum": 0,
            "maximum": 30
          },
          "kind": {
            "type": "string",
            "enum": [
              "individual",
              "hoard"
            ]
          },
          "creatures": {
            "type": "integer",
            "minimum": 1,
            "maximum": 1000
          },
          "theme": {
            "type": "string",
            "enum": [
              "random",
              "arcana",
              "armaments",
              "implements",
              "relics"
            ]
          }
        },
        "required": [
          "challengeRating"
        ],
        "additionalProperties": false
      }
    }
  ],
  "combat": [
    {
      "name": "context_read",
      "description": "补查本场战斗的情境（context）或本人完整角色卡（character）。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "scope": {
            "enum": [
              "context",
              "character"
            ]
          },
          "query": {
            "type": "string",
            "maxLength": 120
          },
          "offset": {
            "type": "integer",
            "minimum": 0
          },
          "limit": {
            "type": "integer",
            "minimum": 1,
            "maximum": 24
          }
        },
        "required": []
      }
    },
    {
      "name": "actions_propose",
      "description": "执行一个当前候选行动。只在候选的完整含义、范围和后果符合玩家意图时使用。返回结果，或进入等待玩家确认、投掷。做完就结束：结果当场显示给全桌，经过由服务器在回合过去后统一写成叙事。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "candidateId": {
            "type": "string",
            "maxLength": 64
          },
          "more": {
            "type": "boolean",
            "description": "玩家这句话还有下一步没做（先走过去再砍、砍完再退开、打完就结束回合、动手之外还要人回话）时填 true；默认做完这一步就结束。"
          }
        },
        "required": [
          "candidateId"
        ]
      }
    },
    {
      "name": "world_record",
      "description": "写下叙事，结束这一次。写一个回合的经过：tell.deeds 里每一件都按先后写到。回应玩家的话：写这句话引出的对答和反应；他这句话里刚做成的动作一并写进来，写过的服务器不再请你写，别人的动作不写。narrative 公共、privateMessages 私人，规则同“信息与受众”。complete=false 表示还要继续处理。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "narrative": {
            "type": "array",
            "maxItems": 24,
            "description": "给全桌看的正文，按先后一段一段排，读起来是连着的文字：有人开口的那一段写上 speaker，动作、神态和话写在一起。长短看事情，一句就够的只给一句（“门从里面闩死了。”）。人物说话像真人聊天，只说一个点，没讲过的东西顺口说明是什么。要对玩家本人说的（做不到、提醒、规则）用 speaker=「主持」另起一段。没有可写的就给空数组。",
            "items": {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "speaker": {
                  "type": "string",
                  "maxLength": 24,
                  "description": "这一段里开口的人，写他的名字：在场的人和敌人用 names.here、资料和棋子上的名字，新来的人从 names.spare 挑一个。不写行当、种族、甲乙丙丁或编号。你自己跳出故事对玩家说话，写「主持」。没人开口就不写这一项。"
                },
                "text": {
                  "type": "string",
                  "minLength": 1,
                  "maxLength": 600,
                  "description": "一段正文，动作、神态和说出口的话顺着写在一起，话放在“”里（巴克头也没抬，“不打？”）；接话接得快时可以只有一句“话”，页面会标出是谁说的。speaker 是「主持」时，直接写你要对玩家说的话。"
                }
              },
              "required": [
                "text"
              ]
            }
          },
          "complete": {
            "type": "boolean",
            "description": "默认 true，到此结束；false 表示中间记录，继续处理。"
          },
          "endsTurn": {
            "type": "boolean",
            "description": "玩家这句话是不是说了要结束自己的回合。说了就填 true：回合还没真的结束时，先用 actions_propose 选结束回合。"
          },
          "talk": {
            "type": "boolean",
            "description": "这句话只是队员之间说的（商量、提醒、玩笑），没有要做的事，也没有旁人会接话：填 true，narrative 留空，原话照样留在故事里。"
          },
          "left": {
            "type": "array",
            "maxItems": 8,
            "description": "谁的话是要等他自己的回合才能做的事（移动、攻击、施法）：写他的角色名，轮到他时服务器自动处理。这一轮只有这样的话时 narrative 留空。",
            "items": {
              "type": "string",
              "maxLength": 80
            }
          },
          "moved": {
            "type": "array",
            "maxItems": 8,
            "description": "场上每个人在写完这段之后各在哪里。standing 里的人一个不漏，在同一处的写在一条里；正文没让他挪动、也没把他写在别处的写 stays。正文说谁围着火堆、退回火边就是 fire，走到谁跟前就写那个人的名字；棋子照这里站。",
            "items": {
              "type": "object",
              "additionalProperties": false,
              "properties": {
                "who": { "type": "array", "minItems": 1, "maxItems": 12, "items": { "type": "string", "maxLength": 80 }, "description": "在那里的人的名字。" },
                "to": { "type": "string", "maxLength": 80, "description": "没挪动写 stays；走到某人身边写那个人的名字；挡在自己人前头、横在他们和对面之间写 front（退回来守着也算）；躲到自己人身后写 back；退开、和对面拉开距离写 away；到最近的火堆边写 fire；回自己原来守的位置写 post；回到队伍进来的入口写 entrance。" }
              },
              "required": ["who", "to"]
            }
          },
          "continuity": {
            "type": "array",
            "maxItems": 8,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": [
                "kind",
                "text"
              ],
              "properties": {
                "kind": {
                  "enum": [
                    "observation",
                    "statement",
                    "promise",
                    "relationship",
                    "open_question"
                  ]
                },
                "text": {
                  "type": "string",
                  "minLength": 1,
                  "maxLength": 240,
                  "description": "简短的公开连续性记录，保留说话者、否定和不确定。"
                }
              }
            }
          },
          "privateMessages": {
            "type": "array",
            "maxItems": 12,
            "items": {
              "type": "object",
              "additionalProperties": false,
              "required": [
                "recipientIds",
                "text"
              ],
              "properties": {
                "recipientIds": {
                  "type": "array",
                  "minItems": 1,
                  "maxItems": 6,
                  "uniqueItems": true,
                  "items": {
                    "type": "string",
                    "minLength": 1,
                    "maxLength": 80
                  }
                },
                "text": {
                  "type": "string",
                  "minLength": 1,
                  "maxLength": 1024
                },
                "discoveryIds": {
                  "type": "array",
                  "maxItems": 32,
                  "uniqueItems": true,
                  "items": {
                    "type": "string",
                    "minLength": 1,
                    "maxLength": 80
                  }
                }
              }
            }
          }
        },
        "required": [
          "narrative"
        ]
      }
    },
    {
      "name": "encounter_read",
      "description": "读取当前遭遇的主持私有信息：名单、位置、隐匿骰和每个人的发现。observations.unpresentedIds 是已经成立、还没交给本人的发现。",
      "inputSchema": {
        "type": "object",
        "additionalProperties": false,
        "properties": {},
        "required": []
      }
    }
  ]
}
""";
}
