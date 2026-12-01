# BrailleCore service protocol (v1)

`tbs serve` เปิดบริการ JSON-RPC 2.0 แบบ **หนึ่งข้อความต่อหนึ่งบรรทัด** (UTF-8, คั่นด้วย `\n`)

| การเชื่อมต่อ | ที่อยู่ |
| --- | --- |
| Windows named pipe (ค่าเริ่มต้น) | `\\.\pipe\ThaiBrailleStudio.Core.<ชื่อผู้ใช้>` — สร้างด้วย `CurrentUserOnly` ผู้ใช้อื่นเชื่อมต่อไม่ได้ |
| Linux/macOS (ทดสอบ) | Unix socket `/tmp/CoreFxPipe_<ชื่อ pipe>` |
| stdio | `tbs serve --stdio` — เหมาะกับปลั๊กอินที่เปิดโปรเซสลูกเอง (เช่น Notepad++ C++) |

ตำแหน่ง (`start`, `length`) ทุกตัวในคำตอบเป็นดัชนี UTF-16 ใน **ข้อความต้นฉบับที่ไคลเอนต์ส่งมา**
(คิดย้อนผ่านการปรับข้อความไทยและการตัด `#` หัวเรื่องแล้ว) จึงใช้เลื่อนเคอร์เซอร์ใน Word/Notepad++ ได้ตรง

## เมธอด

| เมธอด | params | result |
| --- | --- | --- |
| `info` | – | `protocol`, `version`, `liblouis`, `widechar`, `tables`, `words`, `userRules` |
| `segment` | `text`, `profile?`, `docRules?`, `useUserRules?` | `segments[]` (`start`, `length`, `text`, `kind`, `flags`, `ruleId`, `replacement`), `joined` |
| `translate` | `text`, `profile?`, `styles?`, `docRules?`, `useUserRules?`, `outputs?` (`unicode`/`brf`/`pef`), `title?`, `recordUses?`, `tables?`, `notes?` (`at`, `text`), `graphics?` (`at`, `path?`, `options?`, `caption?`: รูปภาพในเอกสารเป็นภาพนูน หรือเฉพาะคำอธิบายเมื่อไม่มี `path`) | `pages[]` → `lines[]` (`cells`, `spans[]`: `cell`, `cells`, `start`, `length`, `flags`, `ruleId`; `pageNumber`), `review[]`, `appliedRuleIds`, `stats`, `unicode`/`brf`/`pef` |
| `rules.add` | `word` + (`dots` \| `cells` \| `text`), `table?`, `scope?` (`User`/`Organization`), `note?`, `by?` | กฎที่บันทึก (ใช้ได้ทันทีทุกขอบเขต) |
| `rules.list` | `includeDisabled?` | กฎทั้งหมด |
| `rules.disable` / `rules.approve` | `id` | กฎหลังเปลี่ยนสถานะ |
| `rules.check` | `table?` | กฎเบรลล์แต่ละข้อ พร้อม `redundant` เมื่อตารางให้ผลเดียวกันแล้ว |
| `rules.export` / `rules.import` | `path` (ไฟล์ JSON) | `count` / `added`, `total` (นำเข้าเฉพาะกฎที่ยังไม่มี) |
| `team.status` | `folder` | `reachable`, `approved`, `proposals`, `path` |
| `team.list` | `folder` | กฎที่ทีมอนุมัติแล้ว (`team-rules.json`) |
| `team.propose` | `folder`, `who?`, `ids?` | `sent` — ส่งกฎของผู้ใช้ (ทั้งหมด หรือตาม `ids`) ไปที่ `proposals/<who>.json` |
| `team.proposals` | `folder` | กฎที่รออนุมัติ พร้อม `file`, `who`, `teamResult` (ค่าของทีมตอนนี้ หรือ null = คำใหม่) |
| `team.decide` | `folder`, `approve`, `by?`, `items[]` (จาก `team.proposals`) | `count` |
| `team.remove` | `folder`, `kind`, `source`, `table` | `removed` |
| `cells.fromDots` / `cells.toDots` | `dots` / `cells` | `cells` / `dots` |
| `cells.chord` | `keys` (เช่น `FDJK`), `lang?` | `cell`, `dots`, `spoken` ("จุด 1 2 4 5") |
| `shutdown` | – | `true` |

`profile`: `table` (`th-g0.utb`/`th-g1.utb`/`th-g2.ctb`), `width` (4–200), `lines` (1–200), `paper`, `indent`,
`spaceWords`, `reviewMarks`, `markdown`, `pageNumbers` (`None`/`BottomRight`/`TopRight`),
`teamFolder` (โฟลเดอร์คำแก้ร่วม: กฎที่ทีมอนุมัติใช้เป็นระดับองค์กร กฎของผู้ใช้เองชนะเสมอ)

`styles`: หนึ่งค่าต่อหนึ่งบรรทัดของข้อความ (`Body`, `Heading1`–`Heading3`) — Word Add-in ส่งจากสไตล์ Heading ของย่อหน้า

`docRules`: กฎระดับเอกสาร/ครั้งนี้ที่ไคลเอนต์เก็บไว้กับไฟล์ (รูปแบบ JSON เดียวกับ `tbs rules export`) — บริการไม่เก็บกฎเหล่านี้

## ข้อผิดพลาด

| code | ความหมาย |
| --- | --- |
| -32700 | JSON ไม่ถูกต้อง |
| -32600 | คำขอไม่ถูกต้อง |
| -32601 | ไม่มีเมธอดนี้ |
| -32602 | พารามิเตอร์ไม่ถูกต้อง (เช่น ไม่มี `text`, ตารางไม่รู้จัก, ความกว้างผิด) |
| -32001 | ไม่ได้กำหนดคลังคำแก้ของผู้ใช้ |
| -32000 | ข้อผิดพลาดภายใน |

## ตัวอย่าง

```text
→ {"jsonrpc":"2.0","id":1,"method":"translate","params":{"text":"ไปกินข้าว","profile":{"table":"th-g2.ctb","width":40}}}
← {"jsonrpc":"2.0","id":1,"result":{"pages":[{"number":1,"lines":[{"cells":"⠀⠀⠱⠯⠛⠃⠝⠅⠰⠲","spans":[...]}]}], ...}}
```

## import

นำเข้าเอกสารเป็นข้อความสำหรับแปล (หัวเรื่องเป็น `#` ให้แปลด้วย `profile.markdown = true`)

```json
{"jsonrpc":"2.0","id":7,"method":"import","params":{"path":"C:\\เอกสาร\\หนังสือ.pdf",
  "ocr":{"engine":"auto","url":"","model":"","apiKey":"","tesseract":"","langs":"tha+eng","force":false}}}
```

ผลลัพธ์: `{title, format, text, pageCount, warnings[], ocrPages[], unreadPages[]}`
รองรับ TXT, MD, HTML, EPUB, DAISY 2.02/3 (โฟลเดอร์, ncc.html, .opf, zip), DTBook, DOCX, PDF และภาพ (OCR)
