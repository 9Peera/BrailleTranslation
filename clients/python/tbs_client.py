# -*- coding: utf-8 -*-
"""BrailleCore client for the NVDA add-on (Python 3.11, standard library only).

Talks JSON-RPC 2.0, one message per line, to the service started with ``tbs serve``.
On Windows it opens the per-user named pipe ``\\\\.\\pipe\\ThaiBrailleStudio.Core.<user>``;
on Linux/macOS (.NET's Unix-socket pipes) it connects to ``/tmp/CoreFxPipe_<name>`` (used for testing).

Example::

    from tbs_client import BrailleCoreClient
    with BrailleCoreClient(server_exe=r"C:\\Program Files\\ThaiBraille Studio\\tbs.exe") as c:
        r = c.translate("นักเรียนตาบอดอ่านหนังสือเบรลล์", table="th-g2.ctb", width=40)
        for line in r["pages"][0]["lines"]:
            print(line["cells"])
"""
from __future__ import annotations

import getpass
import json
import os
import subprocess
import sys
import threading
import time

__all__ = ["BrailleCoreClient", "BrailleCoreError", "default_pipe_name", "dots_to_speech"]


class BrailleCoreError(Exception):
	def __init__(self, code: int, message: str):
		super().__init__(message)
		self.code = code


def default_pipe_name() -> str:
	return "ThaiBrailleStudio.Core." + getpass.getuser()


def dots_to_speech(cell: str, thai: bool = True) -> str:
	"""'⠛' -> 'จุด 1 2 4 5' (for NVDA speech while typing six-key corrections)."""
	bits = ord(cell) - 0x2800
	if not 0 <= bits <= 0xFF:
		raise ValueError("not a braille cell")
	if bits == 0:
		return "ช่องว่าง" if thai else "blank"
	dots = " ".join(str(d + 1) for d in range(8) if bits & (1 << d))
	return ("จุด " if thai else "dots ") + dots


# Perkins-style six-key entry: F=1 D=2 S=3 J=4 K=5 L=6 (A=7, ;=8).
CHORD_KEYS = {"f": 1, "d": 2, "s": 4, "j": 8, "k": 16, "l": 32, "a": 64, ";": 128}


def chord_to_cell(keys: str) -> str:
	bits = 0
	for k in keys.lower():
		if k not in CHORD_KEYS:
			raise ValueError(f"'{k}' is not a braille key")
		bits |= CHORD_KEYS[k]
	return chr(0x2800 + bits)


class BrailleCoreClient:
	def __init__(self, pipe_name: str | None = None, server_exe: str | None = None, timeout: float = 4.0):
		self.pipe_name = pipe_name or default_pipe_name()
		self.server_exe = server_exe
		self.timeout = timeout
		self._io = None
		self._sock = None
		self._buf = b""
		self._id = 0
		self._lock = threading.Lock()

	# ---------- connection ----------
	def _try_connect(self) -> bool:
		try:
			if sys.platform == "win32":
				self._io = open(r"\\.\pipe" + "\\" + self.pipe_name, "r+b", buffering=0)
			else:
				import socket
				s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
				s.connect(os.path.join("/tmp", "CoreFxPipe_" + self.pipe_name))
				self._sock = s
			return True
		except OSError:
			self._io = self._sock = None
			return False

	def connect(self) -> None:
		if self._io or self._sock:
			return
		if self._try_connect():
			return
		if not self.server_exe:
			raise BrailleCoreError(-1, f"BrailleCore service is not running (pipe {self.pipe_name})")
		flags = 0x08000000 if sys.platform == "win32" else 0  # CREATE_NO_WINDOW
		subprocess.Popen([self.server_exe, "serve", "--pipe", self.pipe_name],
			stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, creationflags=flags)
		deadline = time.monotonic() + max(self.timeout, 8.0)
		while time.monotonic() < deadline:
			if self._try_connect():
				return
			time.sleep(0.2)
		raise BrailleCoreError(-1, f"started {self.server_exe} but could not connect to {self.pipe_name}")

	def close(self) -> None:
		for h in (self._io, self._sock):
			try:
				if h:
					h.close()
			except OSError:
				pass
		self._io = self._sock = None
		self._buf = b""

	def __enter__(self):
		self.connect()
		return self

	def __exit__(self, *exc):
		self.close()

	# ---------- transport ----------
	def _send(self, data: bytes) -> None:
		if self._io:
			self._io.write(data)
		else:
			self._sock.sendall(data)

	def _recv_line(self) -> bytes:
		while b"\n" not in self._buf:
			chunk = self._io.read(65536) if self._io else self._sock.recv(65536)
			if not chunk:
				self.close()
				raise BrailleCoreError(-1, "BrailleCore service closed the connection")
			self._buf += chunk
		line, self._buf = self._buf.split(b"\n", 1)
		return line

	def call(self, method: str, params: dict | None = None):
		with self._lock:
			self.connect()
			self._id += 1
			req = {"jsonrpc": "2.0", "id": self._id, "method": method}
			if params is not None:
				req["params"] = params
			self._send((json.dumps(req, ensure_ascii=False) + "\n").encode("utf-8"))
			resp = json.loads(self._recv_line().decode("utf-8"))
			if "error" in resp:
				raise BrailleCoreError(resp["error"].get("code", -32000), resp["error"].get("message", "error"))
			return resp.get("result")

	# ---------- API ----------
	def info(self) -> dict:
		return self.call("info")

	def import_document(self, path: str, ocr: dict | None = None) -> dict:
		"""TXT, MD, HTML, EPUB, DAISY 2.02/3, DOCX, PDF, images. ocr: {"engine": "none|auto|typhoon|tesseract", "url", "model", "apiKey"}.
		Returns {title, format, text, warnings, ocrPages, unreadPages, pageCount}; translate text with markdown=True."""
		params = {"path": path}
		if ocr:
			params["ocr"] = ocr
		return self.call("import", params)

	def back_translate(self, cells: str | None = None, path: str | None = None, table: str = "th-g1.utb") -> dict:
		"""Braille → Thai print: cells (Unicode braille) or a .brf/.pef/.txt file. Returns {text}."""
		params = {"table": table}
		if path:
			params["path"] = path
		else:
			params["cells"] = cells or ""
		return self.call("backtranslate", params)

	def segment(self, text: str, **profile) -> dict:
		return self.call("segment", {"text": text, "profile": profile})

	def translate(self, text: str, doc_rules: list | None = None, outputs: list | None = None, **profile) -> dict:
		"""profile keys: table, width, lines, paper, indent, spaceWords, reviewMarks, markdown, pageNumbers, printPages,
		margins, format (Auto/Original/Custom), formatRules, formatOverrides [{key, kind}], runningHead, runningHeadFirstPage."""
		params = {"text": text, "profile": profile}
		if doc_rules:
			params["docRules"] = doc_rules
		if outputs:
			params["outputs"] = outputs
		return self.call("translate", params)

	def add_braille_correction(self, word: str, dots: str, table: str, scope: str = "User", note: str | None = None) -> dict:
		p = {"word": word, "dots": dots, "table": table, "scope": scope}
		if note:
			p["note"] = note
		return self.call("rules.add", p)

	def add_text_correction(self, word: str, text: str, scope: str = "User") -> dict:
		return self.call("rules.add", {"word": word, "text": text, "scope": scope})

	def rules(self, include_disabled: bool = False) -> list:
		return self.call("rules.list", {"includeDisabled": include_disabled})

	@staticmethod
	def source_at(line: dict, cell: int) -> int:
		"""Routing key: source offset for a cell on a translated line, or -1."""
		for s in line["spans"]:
			if s["cell"] <= cell < s["cell"] + max(1, s["cells"]):
				return s["start"]
		return -1
