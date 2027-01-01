#!/usr/bin/env python3
"""把一次真实的模型请求摊开来读：每段多大，哪些话说了不止一遍，哪些字段是空的，哪里漏出英文名。

  python3 scripts/qa/read-request.py                 最近 20 次请求
  python3 scripts/qa/read-request.py 6215            一次请求的概况和疑点
  python3 scripts/qa/read-request.py 6215 --full     连同全文
库默认是本机 5390 的，换别的用 --db。只读，不改任何东西。
"""
import argparse, collections, json, re, sqlite3

p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
p.add_argument("id", nargs="?", type=int)
p.add_argument("--full", action="store_true")
p.add_argument("--db", default=".local/live-web/data/model-requests.sqlite")
a = p.parse_args()
db = sqlite3.connect(f"file:{a.db}?mode=ro", uri=True)
if a.id is None:
    for row in db.execute("select id, campaignId, requestBytes from requests order by id desc limit 20"): print(*row)
    raise SystemExit
row = db.execute("select requestBody from requests where id=?", (a.id,)).fetchone()
if row is None: raise SystemExit("没有这次请求")
body = json.loads(row[0])

def parsed(text):
    try: return json.loads(text)
    except (TypeError, ValueError): return text
# (哪一段, 内容)：Gemini 和 OpenAI 两种格式都认。
parts = []
system = body.get("systemInstruction") or body.get("system_instruction")
if system: parts += [("system", x.get("text", "")) for x in system["parts"]]
for i, c in enumerate(body.get("contents") or []):
    for x in c["parts"]:
        call, reply = x.get("functionCall"), x.get("functionResponse")
        parts.append((f"{i}.{c['role']}" + (f" 调用 {call['name']}" if call else f" 回执 {reply['name']}" if reply else ""),
            parsed(x["text"]) if "text" in x else call["args"] if call else parsed(reply["response"].get("output")) if reply else {"(其他)": list(x)}))
for i, m in enumerate(body.get("messages") or []): parts.append((f"{i}.{m['role']}", parsed(m.get("content"))))
tools = [f for t in body.get("tools") or [] for f in t.get("functionDeclarations") or [t.get("function") or {}]]

size = lambda v: len(v if isinstance(v, str) else json.dumps(v, ensure_ascii=False))
said, empty, english = collections.defaultdict(list), [], []
def walk(v, path):
    if isinstance(v, dict):
        for k, x in v.items(): walk(x, f"{path}.{k}")
    elif isinstance(v, list):
        if not v: empty.append(path)
        for n, x in enumerate(v): walk(x, f"{path}[{n}]")
    elif v is None or v == "": empty.append(path)
    elif isinstance(v, str):
        for line in re.split(r"[\n。]", v):
            if len(line.strip()) >= 12 and re.search("[\u4e00-\u9fff]", line): said[line.strip()].append(path)
        if path.endswith((".name", ".label", ".title")) and re.search("[A-Za-z]{3}", v): english.append(f"{path} = {v}")

print("## 每段多大（字符）")
for name, value in parts:
    print(f"{size(value):>8}  {name}")
    if isinstance(value, dict) and size(value) > 2000:
        for k, x in sorted(value.items(), key=lambda kv: -size(kv[1]))[:8]: print(f"{size(x):>14}  {k}")
    if name != "system": walk(value, name)
print(f"{sum(map(size, tools)):>8}  tools（{len(tools)} 个）")
def show(title, rows):
    if rows: print(f"\n## {title}（{len(rows)}）"); print("\n".join(rows[:40]))
show("说了不止一遍", [f"{len(where)}× {line[:60]}\n     " + "\n     ".join(where[:5]) for line, where in sorted(said.items(), key=lambda kv: -len(kv[1]) * len(kv[0])) if len(where) > 1])
show("空字段", empty)
show("名字里有英文", english)
if a.full:
    for name, value in parts: print(f"\n######## {name}\n" + (value if isinstance(value, str) else json.dumps(value, ensure_ascii=False, indent=1)))
    for tool in tools: print("\n######## 工具 " + json.dumps(tool, ensure_ascii=False))
