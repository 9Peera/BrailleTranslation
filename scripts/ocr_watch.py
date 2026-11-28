#!/usr/bin/env python3
"""Checks upstream OCR engines and updates data/ocr/engines.json (+ the Typhoon OCR prompt) when they change.

Run weekly by .github/workflows/ocr-watch.yml, which opens a pull request with the changes. Standard library only.
Sources:
  Tesseract releases ............ github.com/tesseract-ocr/tesseract, UB-Mannheim/tesseract (Windows installer)
  Tesseract models .............. github.com/tesseract-ocr/tessdata_best (tha, eng: git blob SHA + size)
  Typhoon OCR package/prompt .... pypi.org/project/typhoon-ocr, github.com/scb-10x/typhoon-ocr (ocr_utils.py PROMPTS_SYS)
  Typhoon OCR models ............ huggingface.co/typhoon-ai (models with "ocr" in the name)
Usage: ocr_watch.py [--write] [--manifest data/ocr/engines.json]
"""
import argparse, datetime, hashlib, json, os, re, sys, urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
UA = {"User-Agent": "ThaiBrailleStudio-ocr-watch"}


def get(url, binary=False, api=False):
	headers = dict(UA)
	if api:
		headers["Accept"] = "application/vnd.github+json"
		if os.environ.get("GITHUB_TOKEN"):
			headers["Authorization"] = "Bearer " + os.environ["GITHUB_TOKEN"]
	with urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=60) as r:
		data = r.read()
	return data if binary else data.decode("utf-8")


def gh(path):
	return json.loads(get("https://api.github.com/" + path, api=True))


def version_of(tag):
	m = re.search(r"(\d+\.\d+\.\d+)", tag or "")
	return m.group(1) if m else tag


def extract_prompt(source):
	"""Newest versioned prompt in PROMPTS_SYS ("v1.5": lambda ...: f\"\"\"...\"\"\") as Python would build it."""
	block = source[source.index("PROMPTS_SYS"):]
	found = {}
	for m in re.finditer(r'"(v\d+(?:\.\d+)*)"\s*:\s*lambda[^:]*:\s*f"""(.*?)"""', block, re.S):
		found[m.group(1)] = m.group(2).replace("{{", "{").replace("}}", "}")
	if not found:
		raise ValueError("no versioned prompt found")
	key = max(found, key=lambda k: [int(x) for x in k[1:].split(".")])
	return key, found[key]


def main():
	ap = argparse.ArgumentParser()
	ap.add_argument("--manifest", default=os.path.join(ROOT, "data", "ocr", "engines.json"))
	ap.add_argument("--write", action="store_true", help="write changes (default: report only)")
	a = ap.parse_args()
	with open(a.manifest, encoding="utf-8") as f:
		m = json.load(f)
	old = json.dumps(m, sort_keys=True)
	changes, errors = [], []

	def step(name, fn):
		try:
			fn()
		except Exception as e:  # report and keep going: one source down must not hide the others
			errors.append(f"{name}: {e}")

	tess = m.setdefault("tesseract", {})

	def release():
		r = gh("repos/tesseract-ocr/tesseract/releases/latest")
		new = {"version": version_of(r["tag_name"]), "tag": r["tag_name"], "url": r["html_url"]}
		if tess.get("release") != new:
			changes.append(f"Tesseract release {new['tag']}")
			tess["release"] = new

	def windows():
		r = gh("repos/UB-Mannheim/tesseract/releases/latest")
		assets = [x for x in r.get("assets", []) if x["name"].lower().endswith(".exe") and ("w64" in x["name"].lower() or "x64" in x["name"].lower())]
		new = {"version": version_of(r["tag_name"]), "tag": r["tag_name"], "url": assets[0]["browser_download_url"] if assets else r["html_url"]}
		if tess.get("windows") != new:
			changes.append(f"Tesseract for Windows {new['tag']}")
			tess["windows"] = new

	def tessdata():
		td = tess["tessdata"]
		for name in list(td["files"]):
			info = gh(f"repos/{td['repo']}/contents/{name}?ref={td.get('branch', 'main')}")
			new = {"sha": info["sha"], "size": info["size"]}
			if td["files"][name] != new:
				changes.append(f"Tesseract model {name} ({info['sha'][:10]})")
				td["files"][name] = new

	typ = m.setdefault("typhoon", {})

	def package():
		v = json.loads(get("https://pypi.org/pypi/typhoon-ocr/json"))["info"]["version"]
		if typ.get("package", {}).get("version") != v:
			changes.append(f"typhoon-ocr package {v}")
			typ["package"] = {"name": "typhoon-ocr", "version": v}

	def prompt():
		src = get("https://raw.githubusercontent.com/scb-10x/typhoon-ocr/HEAD/packages/typhoon_ocr/typhoon_ocr/ocr_utils.py")
		key, text = extract_prompt(src)
		data = text.encode("utf-8")
		sha = hashlib.sha256(data).hexdigest()
		pr = typ.setdefault("prompt", {})
		if pr.get("sha256") != sha or pr.get("name") != key:
			changes.append(f"Typhoon OCR prompt {key} ({sha[:10]})")
			pr.update({"name": key, "sha256": sha, "file": "typhoon-ocr-prompt.txt",
			           "url": "https://raw.githubusercontent.com/9Peera/BrailleTranslation/main/data/ocr/typhoon-ocr-prompt.txt"})
			if a.write:
				with open(os.path.join(os.path.dirname(a.manifest), "typhoon-ocr-prompt.txt"), "wb") as f:
					f.write(data)

	def models():
		items = json.loads(get("https://huggingface.co/api/models?author=typhoon-ai&search=ocr&sort=lastModified&direction=-1&limit=50"))
		ids = [x["id"] for x in items if "ocr" in x["id"].lower()]
		mm = typ.setdefault("models", {})
		if ids and mm.get("huggingface") != ids:
			changes.append("Typhoon OCR models on Hugging Face: " + ", ".join(ids[:5]))
			mm["huggingface"] = ids

	for name, fn in [("tesseract release", release), ("tesseract windows", windows), ("tessdata", tessdata),
	                 ("typhoon package", package), ("typhoon prompt", prompt), ("typhoon models", models)]:
		step(name, fn)

	changed = json.dumps(m, sort_keys=True) != old
	if changed:
		m["checked"] = datetime.date.today().isoformat()
		if a.write:
			with open(a.manifest, "w", encoding="utf-8") as f:
				json.dump(m, f, ensure_ascii=False, indent=2)
				f.write("\n")
	report = ["## OCR upstream check", ""] + (["Changes:"] + [f"- {c}" for c in changes] if changes else ["No changes."])
	if errors:
		report += ["", "Could not check:"] + [f"- {e}" for e in errors]
	print("\n".join(report))
	if os.environ.get("GITHUB_STEP_SUMMARY"):
		with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as f:
			f.write("\n".join(report) + "\n")
	if os.environ.get("GITHUB_OUTPUT"):
		with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as f:
			f.write(f"changed={'true' if changed else 'false'}\n")
	# all sources failing means the check itself is broken
	return 1 if len(errors) == 6 else 0


if __name__ == "__main__":
	sys.exit(main())
