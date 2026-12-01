# ThaiBraille Studio — BrailleCore (ระยะ 1 + ส่วนกลางของระยะ 2)

แกนแปลอักษรเบรลล์ที่เข้าใจภาษาไทย ใช้ตาราง liblouis ของกองทุนอักษรเบรลล์ไทย (th-g0 / th-g1 / th-g2)
ร่วมกับตัวตัดคำไทยหลายชั้น เพื่อให้ **ตัดบรรทัดตรงขอบเขตคำ** และ **จดจำคำที่ผู้ใช้แก้ไว้ใช้ครั้งถัดไป**
ระยะนี้เป็นไลบรารี .NET + โปรแกรมบรรทัดคำสั่ง `tbs` ซึ่ง Word Add-in, Notepad++ และส่วนเสริม NVDA ในระยะถัดไปจะเรียกใช้

## สิ่งที่ทำได้แล้ว

| ส่วน | สถานะ |
| --- | --- |
| ปรับข้อความไทย (PUA จาก PDF, สระอำแตก, ลำดับวรรณยุกต์, เ+เ, อักขระล่องหน) พร้อมแผนที่กลับไปตำแหน่งเดิม | ✓ |
| ตัดคำหลายชั้น: พจนานุกรมโดเมน/คำแก้ → ICU → พจนานุกรม (ความเห็นที่สอง) → พยางค์ | ✓ |
| ทำเครื่องหมาย "ต้องตรวจ" เมื่อตัวตัดคำเห็นไม่ตรงกัน หรือคำไม่อยู่ในพจนานุกรม | ✓ |
| แปลด้วย liblouis 3.39.0 ต่อเนื่องทั้งย่อหน้า แล้วหาขอบเขตคำจาก inputPos | ✓ |
| จัดบรรทัด/หน้า: ตัดที่ช่องว่างและระหว่างคำไทยเท่านั้น คำยาวเกินบรรทัดตัดที่พยางค์ | ✓ |
| คลังคำแก้ (SQLite): คำ→จุด (พิมพ์ 6 จุด) และ คำ→คำที่ถูก (`ถูก\|วาง`), ขอบเขต ครั้งนี้/เอกสาร/ผู้ใช้/องค์กร, ประวัติ, นำเข้า/ส่งออก | ✓ |
| ส่งออก BRF, PEF, Unicode braille; เครื่องหมายจุด 7–8 สำหรับพรีวิว/เส้นเบรลล์ | ✓ |
| ชุดทดสอบภาษาไทย + ชุดทดสอบอัตโนมัติ 51 รายการ + ทดสอบ Python 9 รายการ (ผ่านทั้ง liblouis แบบ 2 และ 4 ไบต์) | ✓ |
| **ระยะ 2:** เลขหน้าเบรลล์ (ล่าง/บนขวา), หัวเรื่อง (`#` Markdown หรือสไตล์ที่ส่งมา) จัดกึ่งกลางพร้อมบรรทัดว่าง | ✓ |
| **ระยะ 2:** บริการ `tbs serve` (JSON-RPC 2.0 ผ่าน named pipe รายผู้ใช้ หรือ stdio) — ดู `docs/service-protocol.md` | ✓ |
| **ระยะ 2:** ไคลเอนต์ C# (C# 7.3 / netstandard2.0 สำหรับ VSTO Word) และ Python (สำหรับส่วนเสริม NVDA) | ✓ |
| **ระยะ 3 (ทำก่อน):** ส่วนเสริม NVDA — แปลจาก Notepad/Notepad++/Word/ทุกโปรแกรม, พรีวิวที่เส้นเบรลล์แสดงตรงทุกจุด, Enter/routing กลับไปคำต้นฉบับ, แก้คำด้วย 6 จุด, บันทึก BRF/PEF, ไทย/อังกฤษ | ✓ (ทดสอบนอก NVDA แล้ว รอทดสอบใน NVDA จริง) |
| **ระยะ 2:** ส่วนเสริม Word 2016 – Microsoft 365 (32/64 บิต): แท็บ "อักษรเบรลล์", ตัวอย่างพร้อมกลับไปคำต้นฉบับ, แก้คำด้วยเลขจุด/พิมพ์ 6 จุด/คำที่ถูกต้อง (ครั้งนี้/เอกสาร/ผู้ใช้/องค์กร), พิมพ์ออกเครื่อง Index โดยตรง, พิมพ์เครื่องพิมพ์ปกติพร้อมข้อความใต้บรรทัด, บันทึก BRF/PEF — ดู `docs/word-addin.md` | ✓ (CI ทดสอบการโหลดผ่าน COM แล้ว รอทดสอบใน Word จริง) |
| **ระยะ 2:** ปลั๊กอิน Notepad++ (32/64 บิต, UTF-8/ANSI) และโปรแกรม Thai Braille Studio สำหรับ Notepad/ไฟล์ข้อความ (ส่งไปยัง, เมนูเริ่ม) — ใช้หน้าต่างตัวอย่าง คำแก้ และการพิมพ์ชุดเดียวกับ Word | ✓ (CI ทดสอบการโหลดปลั๊กอินแล้ว รอทดสอบใน Notepad++ จริง) |
| **ระยะ 4:** นำเข้า PDF (ข้อความไทย ToUnicode/ActualText), PDF สแกนและภาพด้วย OCR ภาษาไทย (Typhoon OCR ผ่าน API หรือรันเอง, Tesseract ออฟไลน์), EPUB, DAISY 2.02/3, DOCX, HTML — `tbs import`, บริการ `import`, เปิดได้ในโปรแกรม Thai Braille Studio — ดู `docs/import.md` | ✓ |
| **ระยะ 5:** ซ่อมช่องว่างและตัวอักษรลอยภาษาไทยในข้อความจาก OCR/PDF (ระยะห่างจริง + พจนานุกรม; ลบช่องว่างเกิน 100%, ซ่อมตัวอักษรลอย 100% ในชุดวัด), อัปเดต OCR อัตโนมัติ (workflow รายสัปดาห์ + ตัวอัปเดตในเครื่อง), แปลกลับ BRF/PEF → ไทย (เกรด 0/1 100%, เกรด 2 99.85%), NVDA+Alt+O เปิดเอกสาร/ไฟล์อักษรเบรลล์ — ดู `docs/import.md`, `docs/back-translation.md` | ✓ |
| เครื่องพิมพ์ Index ทุกรุ่น (V2–V5, Blue-Bar): ค่ากระดาษตามรุ่น, ส่งขนาดหน้า/สองหน้า/จำนวนชุดให้ V3–V5, ตรวจความยาวบรรทัดก่อนพิมพ์ | ✓ |
| แปลและพิมพ์ทั้งโฟลเดอร์ (`tbs batch`, หน้าต่างคิวพิมพ์), เลือกหน้าที่จะพิมพ์ (พิมพ์ต่อ/พิมพ์ซ้ำหน้าที่เสีย), คำแก้ร่วมของทีมผ่านโฟลเดอร์แชร์พร้อมผู้อนุมัติ (`tbs team`), อัปเดตจาก GitHub Releases (ตรวจ SHA-256), MSI, สำรอง/นำกลับ (.tbsbackup), คู่มือภาษาไทยพร้อมฉบับอักษรเบรลล์ (F1) — ดู `docs/manual.md` | ✓ |

## เริ่มใช้งาน (Windows)

ต้องมี .NET 8 SDK และ Windows 10 (1903) ขึ้นไป — ICU (`icu.dll`) และ SQLite (`winsqlite3.dll`) มากับ Windows อยู่แล้ว
มีเพียง liblouis ที่สคริปต์ดาวน์โหลดรุ่นทางการ (`liblouis-w64.zip`) ให้

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build.ps1
dist\tbs\tbs.exe info
dist\tbs\tbs.exe translate -f samples\sample-th.txt --table th-g2.ctb --paper braille-11x11.5 -o out.brf
```

ส่วนเสริม Word, Notepad++ และโปรแกรม Thai Braille Studio (Notepad/ไฟล์ข้อความ): ดาวน์โหลด artifact
`thaibraille-studio-windows` จากแท็บ Actions แตกไฟล์ แล้วดับเบิลคลิก `install.cmd` (ไม่ต้องใช้สิทธิ์ผู้ดูแลระบบ)
— รายละเอียดใน `docs/word-addin.md` และ `docs/notepad.md`

ส่วนเสริม NVDA: `python nvda-addon/build_addon.py --out dist --core dist\tbs` แล้วติดตั้ง `dist\thaiBrailleStudio-0.1.0.nvda-addon`
(ต้องมี .NET 8 Runtime) หรือดาวน์โหลดไฟล์ที่ CI สร้างจากแท็บ Actions → artifact `thaibraille-studio-win-x64`

Linux (สำหรับนักพัฒนา): ติดตั้ง liblouis 3.39+, ICU, SQLite แล้ว `scripts/build.sh`
(ถ้าเข้า NuGet ไม่ได้ ตั้ง `TBS_OFFLINE=1` — จะ build ไคลเอนต์ C# เฉพาะ net8.0 แทน netstandard2.0)
(ตั้ง `TBS_LIBLOUIS=/path/liblouis.so.20` ได้ถ้า liblouis ไม่อยู่ใน library path)

## คำสั่ง `tbs`

```text
tbs info                                         รุ่น liblouis, จำนวนคำในพจนานุกรม
tbs segment -t "ข้อความ"                          ดูการตัดคำ: [?] ตัวตัดคำเห็นไม่ตรงกัน, [*] ไม่มีในพจนานุกรม, {แก้} ใช้คำแก้
tbs translate -f in.txt -o out.brf|.pef|.txt      แปลและจัดหน้า
      --table th-g0.utb|th-g1.utb|th-g2.ctb  --width 40 --lines 25 --paper a4|braille-11x11.5|letter|...
      --space-words  --indent 2  --review-marks  --rules-db db  --doc-rules rules.json
tbs rules add --word ตาก --dots 2345-16-1245 --table th-g1.utb    แก้เบรลล์ด้วยจุด
tbs rules add --word ถูกวาง --text "ถูก|วาง"                       แก้การตัดคำ
tbs rules add --word หนังสื --text "หนังสือ"                        แก้คำที่ OCR อ่านผิด
tbs rules list | export f.json | import f.json | disable <id> | approve <id> | history <id>
tbs rules check --table th-g2.ctb               หาคำแก้ที่ตารางรุ่นใหม่ทำได้เองแล้ว (ลบได้)
tbs chord FDJK   → ⠛ จุด 1 2 4 5                 ทดลองพิมพ์ 6 จุด (F D S J K L)
tbs corpus data/corpus/thai-core.json            รันชุดทดสอบภาษาไทย
tbs serve [--pipe ชื่อ] [--stdio]                 บริการสำหรับ Word / Notepad++ / NVDA
tbs translate -f bok.md --page-numbers bottom     ไฟล์ .md: บรรทัด # ## ### เป็นหัวเรื่อง
```

## โครงสร้าง

```text
src/BrailleCore/          ไลบรารี (ไม่มี NuGet dependency)
  Native/                 P/Invoke: liblouis, ICU, SQLite (Windows ใช้ icu.dll / winsqlite3.dll ของระบบ)
  Text/                   ThaiNormalizer, ThaiChars (กฎ cluster)
  Segmentation/           ThaiSegmenter (หลายชั้น), MaximalMatcher, WordTrie
  Translation/            BrailleTranslator (liblouis + inputPos), BrailleCells (จุด/พิมพ์ 6 จุด)
  Corrections/            CorrectionRule, CorrectionStore (SQLite), RuleSet (ลำดับความสำคัญ)
  Formatting/             BrailleProfile (กระดาษ), LineFormatter (บรรทัด/หน้า/routing)
  Output/                 BRF, PEF, Unicode
  BrailleEngine.cs        จุดเรียกใช้หลัก
  Service/                CoreService (JSON-RPC 2.0, named pipe รายผู้ใช้ / stdio)
src/BrailleCore.Cli/      โปรแกรม tbs
src/BrailleCore.Client/   ไคลเอนต์ C# ไฟล์เดียว (C# 7.3, ไม่มี dependency) สำหรับ Word Add-in
src/WordAddin/            ส่วนเสริม Word (COM add-in .NET Framework 4.8, ไม่ใช้ VSTO/PIA; Logic/ ทดสอบได้ทุก OS)
                          BrailleHost.cs + UI/ ใช้ร่วมกับ Studio; Logic/Embossers.cs = เครื่อง Index ทุกรุ่น
src/Studio/               โปรแกรม Thai Braille Studio (Notepad, ไฟล์ข้อความ, หน้าต่างของปลั๊กอิน Notepad++)
src/NppPlugin/            ปลั๊กอิน Notepad++ (C++, CMake, x64/x86)
clients/python/           tbs_client.py สำหรับส่วนเสริม NVDA (Python 3.7+, stdlib เท่านั้น)
tests/python/             ทดสอบไคลเอนต์ Python กับ tbs serve จริง
nvda-addon/               ส่วนเสริม NVDA (build_addon.py สร้าง .nvda-addon, tests/ ทดสอบโดยไม่ต้องมี NVDA)
.github/workflows/ci.yml  CI: Windows (liblouis-w64 ทางการ) + Linux
tests/BrailleCore.Tests/  ชุดทดสอบอัตโนมัติ (ตัวรันในตัว ไม่ต้องใช้ xUnit)
data/dict/                words_th.txt, syllables_th.txt (PyThaiNLP, CC0), words_extra_th.txt (คำโดเมน)
data/tables/              ตาราง liblouis 3.39.0 ที่ตารางไทยใช้ (16 ไฟล์, LGPL-2.1+)
data/corpus/              ชุดทดสอบภาษาไทย
scripts/                  fetch-liblouis.ps1, build.ps1, build.sh, collect_tables.py, install.ps1/.cmd
```

## การตัดสินใจทางเทคนิคที่สำคัญในระยะนี้

1. **แปลต่อเนื่อง ไม่แทรกช่องว่างระหว่างคำ** — ตาราง th-g2 มีคำย่อระดับวลีที่ข้ามหลายคำ (เช่น โดยเฉพาะอย่างยิ่ง, พระราชดำเนิน)
   และจัดช่องว่างรอบคำย่อเอง การแทรก ZWSP ระหว่างคำทำให้กฎเหล่านี้ไม่ทำงาน จึงแปลทั้งย่อหน้าแบบต่อเนื่องตามที่ผู้จัดทำตารางออกแบบ
   แล้วใช้ inputPos ของ liblouis จับคู่ช่องเบรลล์กลับไปที่คำ ขอบเขตคำที่ตกอยู่กลางคำย่อจะไม่ถูกใช้ตัดบรรทัด
   ผลแปลจึงตรงกับ liblouis เดิมทุกช่อง (มีชุดทดสอบยืนยันทั้ง 3 ตาราง)
2. **หาจุดตัดพยางค์จากตำแหน่งต้นฉบับของแต่ละช่อง** — เบรลล์ไทยสลับลำดับสระบางตัว (เจ้า → ⠚⠖⠲ พยัญชนะก่อนสระ) จึงตัดได้เฉพาะจุดที่
   ช่องก่อนหน้ามาจากพยางค์ก่อนทั้งหมด
3. **ไม่มี NuGet dependency** — ทั้ง ICU และ SQLite มากับ Windows; build ได้แบบออฟไลน์ (`NuGet.config` ล้าง source)
4. **ค่าเริ่มต้นที่ยังรอยืนยัน**: เขียนคำไทยติดกันตามต้นฉบับ (`--space-words` เพื่อเว้น), ย่อหน้าเยื้อง 2 ช่อง, ตาราง th-g1, ไม่มีเครื่องหมายต่อคำเมื่อตัดคำยาว

## ข้อจำกัดที่ทราบ

- ผลเบรลล์ใน `data/corpus/thai-core.json` เป็น golden จากตารางปัจจุบัน (`verified: false`) — **ยังไม่มีผู้เชี่ยวชาญรับรอง** (จุดตรวจผ่าน G1)
- เมื่อตัวตัดคำทั้งสองตัวผิดเหมือนกัน ระบบจับไม่ได้ (เช่น คนพิการทาง**การ**ได้ยิน → ทางการ) — แก้ด้วยพจนานุกรมโดเมนหรือคำแก้
- การแปลกลับ (เบรลล์ → อักษรไทย), หัวกระดาษซ้ำ (running head) และเลขหน้าต้นฉบับ ยังไม่ทำ
- รูปแบบเลขหน้า/หัวเรื่องเบรลล์ไทย (ตำแหน่ง, บรรทัดว่าง, การจัดกึ่งกลาง) เป็นค่าตั้งต้นที่ต้องให้ผู้เชี่ยวชาญยืนยัน
- ยังไม่ได้ทดสอบบน Windows จริง (ทดสอบบน Linux กับ liblouis ทั้งแบบ 2 และ 4 ไบต์ ซึ่งแบบ 4 ไบต์ตรงกับรุ่น Windows ทางการ)

## สัญญาอนุญาตของส่วนประกอบ

- liblouis และตาราง: LGPL-2.1-or-later (เรียกแบบ dynamic link) — ตารางไทย © กองทุนอักษรเบรลล์ไทย/มูลนิธิช่วยคนตาบอดแห่งประเทศไทยฯ
- words_th.txt, syllables_th.txt: CC0 (PyThaiNLP) — ดู `data/dict/LICENSE-pythainlp-corpus.md`
- ICU, SQLite: ใช้รุ่นที่มากับระบบปฏิบัติการ
- โค้ดของโครงการนี้: GNU GPL v2 (ดู `LICENSE`)

[![CI](https://github.com/9Peera/BrailleTranslation/actions/workflows/ci.yml/badge.svg)](https://github.com/9Peera/BrailleTranslation/actions/workflows/ci.yml)

ผู้พัฒนา: Peera Pilarit

> **ตั้งค่า Typhoon OCR ด้วย API key:** ดู [วิธีเชื่อมต่อ Typhoon OCR](docs/typhoon-ocr.md) — ขั้นตอนละเอียด ตั้งแต่ขอ key จนทดสอบการเชื่อมต่อ

> **กระดาษ ระยะขอบ เลขหน้า และหน้าอ้างอิงตาดี:** ดู [หน้ากระดาษและหน้าอ้างอิงตาดี](docs/layout.md)

> **แจ้งปัญหาการใช้งาน:** ปุ่ม "แจ้งปัญหา..." ใน Word, Notepad++, หน้าต่างตัวอย่าง, เมนูเริ่ม และ NVDA+Alt+Shift+R — ดู [วิธีแจ้งปัญหา](docs/report.md)

> **จัดรูปแบบอักษรเบรลล์อัตโนมัติ และหัวกระดาษ:** ดู [การจัดรูปแบบอักษรเบรลล์อัตโนมัติ](docs/formatting.md)
