// Thai Braille Studio plugin for Notepad++ (x64 / x86, Unicode builds of Notepad++ 7.x and 8.x).
// The plugin is deliberately small: it hands the current selection (or the whole document) to
// ThaiBrailleStudio.exe, which owns the translator, dialogs, corrections and embossing, and then moves the
// caret to the word the user picked in the braille preview.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shlobj.h>
#include <string>
#include <vector>

// ---- Notepad++ / Scintilla interface (values from Notepad_plus_msgs.h, PluginInterface.h, Scintilla.h)
#define NPPMSG (WM_USER + 1000)
#define NPPM_GETCURRENTSCINTILLA (NPPMSG + 4)
#define RUNCOMMAND_USER (WM_USER + 3000)
#define NPPM_GETFULLCURRENTPATH (RUNCOMMAND_USER + 1)
#define NPPM_GETFILENAME (RUNCOMMAND_USER + 3)
#define SCI_GETCURRENTPOS 2008
#define SCI_GETLENGTH 2006
#define SCI_GETCODEPAGE 2137
#define SCI_GETSELECTIONSTART 2143
#define SCI_GETSELECTIONEND 2145
#define SCI_SETSEL 2160
#define SCI_SCROLLCARET 2169
#define SCI_GETCHARACTERPOINTER 2520
#define SCI_REPLACESEL 2170

struct NppData { HWND _nppHandle; HWND _scintillaMainHandle; HWND _scintillaSecondHandle; };
struct ShortcutKey { bool _isCtrl; bool _isAlt; bool _isShift; UCHAR _key; };
typedef void(__cdecl* PFUNCPLUGINCMD)();
struct FuncItem { wchar_t _itemName[64]; PFUNCPLUGINCMD _pFunc; int _cmdID; bool _init2Check; ShortcutKey* _pShKey; };

static NppData npp;
static const int kCommands = 16;
static FuncItem funcs[kCommands];
static ShortcutKey keyPreview = { true, true, true, 'B' };   // Ctrl+Alt+Shift+B
static ShortcutKey keyPrintPage = { true, true, true, 'P' }; // Ctrl+Alt+Shift+P (change in Settings > Shortcut Mapper)
static ShortcutKey keyHeader = { true, true, true, 'H' };    // Ctrl+Alt+Shift+H

static HWND CurrentScintilla()
{
    int which = -1;
    SendMessageW(npp._nppHandle, NPPM_GETCURRENTSCINTILLA, 0, (LPARAM)&which);
    return which == 1 ? npp._scintillaSecondHandle : npp._scintillaMainHandle;
}

static std::wstring Widen(const char* s, size_t n, UINT cp)
{
    if (n == 0) return std::wstring();
    int len = MultiByteToWideChar(cp, 0, s, (int)n, nullptr, 0);
    std::wstring w(len, L'\0');
    MultiByteToWideChar(cp, 0, s, (int)n, &w[0], len);
    return w;
}

static std::string Narrow(const wchar_t* s, size_t n, UINT cp)
{
    if (n == 0) return std::string();
    int len = WideCharToMultiByte(cp, 0, s, (int)n, nullptr, 0, nullptr, nullptr);
    std::string a(len, '\0');
    WideCharToMultiByte(cp, 0, s, (int)n, &a[0], len, nullptr, nullptr);
    return a;
}

static std::wstring RegString(HKEY root, const wchar_t* key, const wchar_t* name)
{
    wchar_t buf[MAX_PATH * 2]; DWORD size = sizeof(buf);
    if (RegGetValueW(root, key, name, RRF_RT_REG_SZ, nullptr, buf, &size) == ERROR_SUCCESS) return buf;
    return std::wstring();
}

static bool Exists(const std::wstring& p) { DWORD a = GetFileAttributesW(p.c_str()); return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY); }

static std::wstring KnownFolder(REFKNOWNFOLDERID id)
{
    PWSTR p = nullptr; std::wstring r;
    if (SUCCEEDED(SHGetKnownFolderPath(id, 0, nullptr, &p))) r = p;
    CoTaskMemFree(p);
    return r;
}

static std::wstring FindStudio()
{
    std::wstring c[] = {
        RegString(HKEY_CURRENT_USER, L"Software\\ThaiBrailleStudio", L"StudioPath"),
        RegString(HKEY_LOCAL_MACHINE, L"Software\\ThaiBrailleStudio", L"StudioPath"),
        KnownFolder(FOLDERID_LocalAppData) + L"\\ThaiBrailleStudio\\studio\\ThaiBrailleStudio.exe",
        KnownFolder(FOLDERID_ProgramFiles) + L"\\ThaiBrailleStudio\\studio\\ThaiBrailleStudio.exe",
    };
    for (auto& p : c) if (!p.empty() && Exists(p)) return p;
    return std::wstring();
}

static std::wstring TempDir()
{
    wchar_t buf[MAX_PATH]; GetTempPathW(MAX_PATH, buf);
    std::wstring d = std::wstring(buf) + L"ThaiBrailleStudio";
    CreateDirectoryW(d.c_str(), nullptr);
    return d;
}

static void WriteUtf8(const std::wstring& path, const std::wstring& text)
{
    std::string u = Narrow(text.data(), text.size(), CP_UTF8);
    HANDLE h = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_TEMPORARY, nullptr);
    if (h == INVALID_HANDLE_VALUE) return;
    DWORD w = 0; if (!u.empty()) WriteFile(h, u.data(), (DWORD)u.size(), &w, nullptr);
    CloseHandle(h);
}

static std::string ReadAll(const std::wstring& path)
{
    std::string s;
    HANDLE h = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) return s;
    char buf[4096]; DWORD r = 0;
    while (ReadFile(h, buf, sizeof(buf), &r, nullptr) && r > 0) s.append(buf, r);
    CloseHandle(h);
    return s;
}

static std::wstring Quote(const std::wstring& a)
{
    std::wstring r = L"\"";
    size_t bs = 0;
    for (wchar_t ch : a)
    {
        if (ch == L'\\') { bs++; continue; }
        if (ch == L'"') { r.append(bs * 2 + 1, L'\\'); r += L'"'; bs = 0; continue; }
        r.append(bs, L'\\'); bs = 0; r += ch;
    }
    r.append(bs * 2, L'\\');
    return r + L"\"";
}

/// Runs the studio and waits, keeping Notepad++ painted but disabled (like a modal dialog).
static bool RunStudio(const std::wstring& args)
{
    std::wstring exe = FindStudio();
    if (exe.empty())
    {
        MessageBoxW(npp._nppHandle, L"ไม่พบ ThaiBrailleStudio.exe — ติดตั้ง Thai Braille Studio ใหม่ (install.cmd)", L"Thai Braille Studio", MB_ICONWARNING);
        return false;
    }
    std::wstring cmd = Quote(exe) + L" " + args + L" --owner " + std::to_wstring((long long)(INT_PTR)npp._nppHandle);
    STARTUPINFOW si{}; si.cb = sizeof(si); PROCESS_INFORMATION pi{};
    std::vector<wchar_t> buf(cmd.begin(), cmd.end()); buf.push_back(0);
    if (!CreateProcessW(exe.c_str(), buf.data(), nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi))
    {
        MessageBoxW(npp._nppHandle, L"เปิด Thai Braille Studio ไม่ได้", L"Thai Braille Studio", MB_ICONWARNING);
        return false;
    }
    EnableWindow(npp._nppHandle, FALSE);
    for (;;)
    {
        DWORD r = MsgWaitForMultipleObjects(1, &pi.hProcess, FALSE, INFINITE, QS_ALLINPUT);
        if (r == WAIT_OBJECT_0) break;
        MSG m;
        while (PeekMessageW(&m, nullptr, 0, 0, PM_REMOVE)) { TranslateMessage(&m); DispatchMessageW(&m); }
    }
    EnableWindow(npp._nppHandle, TRUE);
    SetForegroundWindow(npp._nppHandle);
    CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
    return true;
}

struct Snapshot { HWND sci; UINT cp; intptr_t baseByte; std::wstring text; std::wstring path; std::wstring title; bool selection; };

static Snapshot Capture(bool selectionOnly)
{
    Snapshot s;
    s.sci = CurrentScintilla();
    s.cp = SendMessageW(s.sci, SCI_GETCODEPAGE, 0, 0) == 65001 ? CP_UTF8 : CP_ACP;
    intptr_t a = SendMessageW(s.sci, SCI_GETSELECTIONSTART, 0, 0), b = SendMessageW(s.sci, SCI_GETSELECTIONEND, 0, 0);
    intptr_t len = SendMessageW(s.sci, SCI_GETLENGTH, 0, 0);
    s.selection = b > a;
    if (!s.selection) { a = selectionOnly ? a : 0; b = selectionOnly ? a : len; }
    const char* doc = (const char*)SendMessageW(s.sci, SCI_GETCHARACTERPOINTER, 0, 0);
    s.baseByte = a;
    if (doc && b > a) s.text = Widen(doc + a, (size_t)(b - a), s.cp);
    wchar_t path[MAX_PATH * 2] = L""; SendMessageW(npp._nppHandle, NPPM_GETFULLCURRENTPATH, MAX_PATH * 2, (LPARAM)path);
    wchar_t name[MAX_PATH] = L""; SendMessageW(npp._nppHandle, NPPM_GETFILENAME, MAX_PATH, (LPARAM)name);
    s.path = Exists(path) ? path : L"";
    s.title = name;
    return s;
}

static void Run(const wchar_t* mode, bool needText)
{
    Snapshot s = Capture(!needText);
    if (needText && s.text.empty()) { MessageBoxW(npp._nppHandle, L"ไม่มีข้อความให้แปล", L"Thai Braille Studio", MB_ICONINFORMATION); return; }
    std::wstring dir = TempDir(), input = dir + L"\\npp-input.txt", result = dir + L"\\npp-result.txt";
    WriteUtf8(input, s.text);
    DeleteFileW(result.c_str());
    std::wstring args = L"--mode " + std::wstring(mode) + L" --input " + Quote(input) + L" --title " + Quote(s.title.empty() ? L"Notepad++" : s.title);
    if (!s.path.empty()) args += L" --source " + Quote(s.path);
    if (wcscmp(mode, L"correct") == 0) args += L" --word " + Quote(s.text);
    if (wcscmp(mode, L"preview") == 0) args += L" --result " + Quote(result);
    if (!RunStudio(args)) return;

    // "goto START LENGTH": UTF-16 offsets into the text that was sent → byte positions in this document.
    std::string r = ReadAll(result);
    long long start = -1, length = 0;
    if (sscanf_s(r.c_str(), "goto %lld %lld", &start, &length) == 2 && start >= 0 && start <= (long long)s.text.size())
    {
        if (start + length > (long long)s.text.size()) length = (long long)s.text.size() - start;
        intptr_t from = s.baseByte + (intptr_t)Narrow(s.text.data(), (size_t)start, s.cp).size();
        intptr_t to = from + (intptr_t)Narrow(s.text.data() + start, (size_t)length, s.cp).size();
        SendMessageW(s.sci, SCI_SETSEL, from, to);
        SendMessageW(s.sci, SCI_SCROLLCARET, 0, 0);
    }
    SetFocus(s.sci);
}

// Inserts a marker returned by a Studio dialog at the cursor: "printpage" → [[หน้า n]], "header" → [[หัวกระดาษ …]],
// "tactile" → [[ภาพนูน …]] (the tactile graphics tool).
// Studio gets the text before the cursor to suggest the next page / the running head in force.
static void InsertMarker(const wchar_t* mode)
{
    HWND sci = CurrentScintilla();
    UINT cp = SendMessageW(sci, SCI_GETCODEPAGE, 0, 0) == 65001 ? CP_UTF8 : CP_ACP;
    intptr_t caret = SendMessageW(sci, SCI_GETSELECTIONSTART, 0, 0);
    const char* doc = (const char*)SendMessageW(sci, SCI_GETCHARACTERPOINTER, 0, 0);
    std::wstring before = doc && caret > 0 ? Widen(doc, (size_t)caret, cp) : L"";
    std::wstring dir = TempDir(), input = dir + L"\\npp-before.txt", result = dir + L"\\npp-marker.txt";
    WriteUtf8(input, before);
    DeleteFileW(result.c_str());
    if (!RunStudio(std::wstring(L"--mode ") + mode + L" --input " + Quote(input) + L" --result " + Quote(result))) return;
    std::string r = ReadAll(result);
    if (r.rfind("insert ", 0) == 0)
    {
        std::wstring marker = Widen(r.data() + 7, r.size() - 7, CP_UTF8);
        while (!marker.empty() && (marker.back() == L'\r' || marker.back() == L'\n')) marker.pop_back();
        std::string bytes = Narrow(marker.data(), marker.size(), cp);
        SendMessageW(sci, SCI_REPLACESEL, 0, (LPARAM)bytes.c_str());
    }
    SetFocus(sci);
}

static void __cdecl CmdPrintPage() { InsertMarker(L"printpage"); }
static void __cdecl CmdHeader() { InsertMarker(L"header"); }
static void __cdecl CmdTactile() { InsertMarker(L"tactile"); }

// Problem report: the selection (if any) goes along; Studio asks what happened and opens the filled-in e-mail.
static void __cdecl CmdReport()
{
    HWND sci = CurrentScintilla();
    UINT cp = SendMessageW(sci, SCI_GETCODEPAGE, 0, 0) == 65001 ? CP_UTF8 : CP_ACP;
    intptr_t a = SendMessageW(sci, SCI_GETSELECTIONSTART, 0, 0), b = SendMessageW(sci, SCI_GETSELECTIONEND, 0, 0);
    const char* doc = (const char*)SendMessageW(sci, SCI_GETCHARACTERPOINTER, 0, 0);
    std::wstring sel = doc && b > a ? Widen(doc + a, (size_t)(b - a), cp) : L"";
    std::wstring dir = TempDir(), input = dir + L"\\npp-report.txt";
    WriteUtf8(input, sel);
    RunStudio(L"--mode report --app Notepad++ --input " + Quote(input));
}

static void __cdecl CmdPreview() { Run(L"preview", true); }
static void __cdecl CmdCorrect() { Run(L"correct", false); }
static void __cdecl CmdEmboss() { Run(L"emboss", true); }
static void __cdecl CmdInk() { Run(L"ink", true); }
static void __cdecl CmdSaveBrf() { Run(L"save-brf", true); }
static void __cdecl CmdSavePef() { Run(L"save-pef", true); }
static void __cdecl CmdSettings() { RunStudio(L"--mode settings"); }
static void __cdecl CmdBook() { RunStudio(L"--mode book"); }
static void __cdecl CmdAbout() { RunStudio(L"--mode about"); }
static void __cdecl CmdBatch() { RunStudio(L"--mode batch --app Notepad++"); }
static void __cdecl CmdTeam() { RunStudio(L"--mode team"); }
static void __cdecl CmdHelp() { RunStudio(L"--mode help"); }

static void Set(int i, const wchar_t* name, PFUNCPLUGINCMD f, ShortcutKey* key = nullptr)
{
    lstrcpynW(funcs[i]._itemName, name, 64);
    funcs[i]._pFunc = f; funcs[i]._init2Check = false; funcs[i]._pShKey = key;
}

extern "C" __declspec(dllexport) BOOL isUnicode() { return TRUE; }
extern "C" __declspec(dllexport) const wchar_t* getName() { return L"Thai Braille Studio"; }

extern "C" __declspec(dllexport) void setInfo(NppData data)
{
    npp = data;
    Set(0, L"แปลและแสดงตัวอย่างอักษรเบรลล์", CmdPreview, &keyPreview);
    Set(1, L"แทรกหน้าอ้างอิงตาดี...", CmdPrintPage, &keyPrintPage);
    Set(2, L"แทรกหัวกระดาษ...", CmdHeader, &keyHeader);
    Set(3, L"ภาพนูน...", CmdTactile);
    Set(4, L"แก้คำแปล...", CmdCorrect);
    Set(5, L"พิมพ์อักษรเบรลล์...", CmdEmboss);
    Set(6, L"พิมพ์เครื่องพิมพ์ปกติ", CmdInk);
    Set(7, L"บันทึก BRF...", CmdSaveBrf);
    Set(8, L"บันทึก PEF...", CmdSavePef);
    Set(9, L"หนังสือ (ปก สารบัญ แบ่งเล่ม)...", CmdBook);
    Set(10, L"แปลและพิมพ์ทั้งโฟลเดอร์...", CmdBatch);
    Set(11, L"คำแก้ร่วมของทีม...", CmdTeam);
    Set(12, L"ตั้งค่า...", CmdSettings);
    Set(13, L"แจ้งปัญหา...", CmdReport);
    Set(14, L"วิธีใช้ (คู่มือ)", CmdHelp);
    Set(15, L"เกี่ยวกับ", CmdAbout);
}

extern "C" __declspec(dllexport) FuncItem* getFuncsArray(int* count) { *count = kCommands; return funcs; }
extern "C" __declspec(dllexport) void beNotified(void*) {}
extern "C" __declspec(dllexport) LRESULT messageProc(UINT, WPARAM, LPARAM) { return TRUE; }

BOOL APIENTRY DllMain(HMODULE, DWORD, LPVOID) { return TRUE; }
