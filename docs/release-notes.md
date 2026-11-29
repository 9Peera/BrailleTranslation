# Thai Braille Studio

แปล แก้ไข และพิมพ์อักษรเบรลล์ภาษาไทย ใช้ได้ใน Microsoft Word 2016–365, Notepad, Notepad++, NVDA และโปรแกรม Thai Braille Studio

## ไฟล์ที่ต้องดาวน์โหลด

| ไฟล์ | สำหรับ |
|---|---|
| `ThaiBrailleStudio-Windows-….zip` | ติดตั้งส่วนเสริม Word, Notepad++, โปรแกรม Thai Braille Studio และเมนู "ส่งไปยัง" |
| `thaiBrailleStudio-….nvda-addon` | ส่วนเสริม NVDA (ดับเบิลคลิกเพื่อติดตั้ง) |
| `tbs-win-x64-….zip` | ตัวแปลแบบบรรทัดคำสั่ง สำหรับผู้ดูแลระบบหรืองานอัตโนมัติ |
| `SHA256SUMS.txt` | ค่าตรวจสอบความถูกต้องของไฟล์ |

## วิธีติดตั้ง

1. ปิด Word และ Notepad++
2. แตกไฟล์ `ThaiBrailleStudio-Windows-….zip` แล้วดับเบิลคลิก `install.cmd` (ติดตั้งให้ผู้ใช้คนนี้ ไม่ต้องใช้สิทธิ์ผู้ดูแล)
   - ติดตั้งให้ทุกผู้ใช้: เปิด PowerShell แบบผู้ดูแลระบบ แล้วรัน `install.ps1 -AllUsers`
   - ถอนการติดตั้ง: `install.cmd -Uninstall`
3. ผู้ใช้ NVDA: ดับเบิลคลิกไฟล์ `.nvda-addon` แล้วเริ่ม NVDA ใหม่
4. ถ้าจะอ่าน PDF สแกนหรือภาพ ให้ตั้งค่า Typhoon OCR ตาม [คู่มือเชื่อมต่อ Typhoon OCR](https://github.com/9Peera/BrailleTranslation/blob/main/docs/typhoon-ocr.md)

รุ่น 0.x เป็นรุ่นทดลองใช้ ควรตรวจอักษรเบรลล์ก่อนพิมพ์จริงเสมอ
