"""End-to-end test of clients/python/tbs_client.py against a real `tbs serve` process.
Usage: python test_client.py <path-to-tbs-executable>"""
import os, sys, tempfile, uuid

if hasattr(sys.stdout, "reconfigure"):
	sys.stdout.reconfigure(encoding="utf-8", errors="replace")  # Windows consoles default to cp1252
sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "..", "clients", "python"))
from tbs_client import BrailleCoreClient, BrailleCoreError, dots_to_speech, chord_to_cell

exe = sys.argv[1]
pipe = "tbs-py-" + uuid.uuid4().hex[:8]
db = os.path.join(tempfile.gettempdir(), f"tbs-py-{uuid.uuid4().hex}.db")
os.environ["TBS_TEST_DB"] = db
fails = 0
def check(name, cond):
	global fails
	print(("  ✓ " if cond else "  ✗ ") + name)
	fails += 0 if cond else 1

# server_exe auto-start path: the client launches `tbs serve --pipe <name>`
c = BrailleCoreClient(pipe_name=pipe, server_exe=exe)
c.connect()
check("auto-started service and connected", c.info()["liblouis"] == "3.39.0")
text = "นักเรียนตาบอด\r\nอ่านหนังสือเบรลล์ ถูกวาง"
r = c.translate(text, table="th-g1.utb", width=14, indent=0, outputs=["unicode"])
lines = [l for p in r["pages"] for l in p["lines"]]
check("lines fit width", all(len(l["cells"]) <= 14 for l in lines))
check("routing offset maps into original text", BrailleCoreClient.source_at(lines[1], 0) == text.index("อ่าน"))
check("review items flagged (ถูก, วาง)", [x["text"] for x in r["review"]] == ["ถูก", "วาง"])
check("unicode output", r["unicode"].count("\n") == len(lines))
seg = c.segment("ผู้พิการทางการเห็น")
check("segment joined", seg["joined"] == "ผู้พิการทางการเห็น")
doc_rules = [{"Kind": "Text", "Source": "ทางการได้ยิน", "Result": "ทาง|การ|ได้ยิน", "Scope": "Document", "Status": "Active", "Table": "*"}]
seg2 = c.call("segment", {"text": "คนพิการทางการได้ยิน", "docRules": doc_rules})
check("document rules travel with the request", seg2["joined"] == "คน|พิการ|ทาง|การ|ได้ยิน")
check("chord F D J K", chord_to_cell("fdjk") == "⠛" and dots_to_speech("⠛") == "จุด 1 2 4 5")
try:
	c.call("translate", {"text": "x", "profile": {"width": 2}})
	check("bad width rejected", False)
except BrailleCoreError as e:
	check("bad width rejected", e.code == -32602)
fixtures = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "fixtures", "import")
imp = c.import_document(os.path.join(fixtures, "sample.docx"))
check("import DOCX through the service", imp["format"] == "DOCX" and imp["text"].startswith("# อักษรเบรลล์ไทย"))
r2 = c.translate(imp["text"], markdown=True, width=30)
check("imported headings are centred", r2["pages"][0]["lines"][0]["cells"].startswith("\u2800"))
scan = c.import_document(os.path.join(fixtures, "scan-g4.pdf"), {"engine": "none"})
check("scanned page reported without OCR", scan["unreadPages"] == [1] and scan["warnings"])
c.call("shutdown")
c.close()
print(f"{'OK' if fails == 0 else 'FAILED'}: {fails} failure(s)")
sys.exit(fails)
