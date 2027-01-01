<p align="center">
  <img src="docs/screenshots/banner.png" alt="MegaDownloader Revival — the classic MEGA downloader for Windows, rebuilt" width="100%">
</p>

<h1 align="center">MegaDownloader Revival</h1>

<p align="center">
  <b>The classic MEGA downloader for Windows — rebuilt for today's links.</b><br>
  Paste a <code>mega.nz/file</code> or <code>mega.nz/folder</code> link, choose files, then download; resume and automatic quota recovery are built in.<br>
  Portable single-file EXE · Unofficial project, not affiliated with MEGA Ltd.
</p>

<p align="center">
  <a href="../../releases/latest"><img alt="Download latest release" src="https://img.shields.io/badge/Free%20download-Latest-FF6B1F?style=for-the-badge&logo=windows&logoColor=white"></a>
  <a href="docs/CHANGELOG.md"><img alt="Changelog" src="https://img.shields.io/badge/Changelog-2.7.0-2D333B?style=for-the-badge&logo=gitbook&logoColor=white"></a>
</p>

<p align="center"><sub><b>English</b> · <a href="docs/README.zh-CN.md">简体中文</a> · <a href="docs/README.ru-RU.md">Русский</a></sub></p>

<p align="center"><sub>If MegaDownloader helps you, <a href="https://github.com/a1175815821/MegaDownloader-Revival">give the project a ⭐</a> so more people can find it.</sub></p>

<p align="center">
  <a href="../../releases/latest"><img alt="Release" src="https://img.shields.io/github/v/release/a1175815821/MegaDownloader-Revival?style=flat-square&label=release&color=FF6B1F"></a>
  <a href="../../releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/a1175815821/MegaDownloader-Revival/total?style=flat-square&label=downloads&color=4E8BFF"></a>
  <img alt="Platform" src="https://img.shields.io/badge/platform-Windows%207%20SP1%2B-0078D4?style=flat-square">
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-3DA639?style=flat-square"></a>
  <a href="../../stargazers"><img alt="Stars" src="https://img.shields.io/github/stars/a1175815821/MegaDownloader-Revival?style=flat-square&label=stars&color=FFC107"></a>
</p>

## Get started in 30 seconds

1. Download `MegaDownloader.exe` and double-click it; no installer or admin rights needed.
2. Copy a MEGA link — the app detects it automatically.
3. Confirm the link → choose files → start the download.

> Version 2.7.0 opens the WPF transfer center by default. You can review a large share against a local folder before adding files to the queue.

<table>
<tr>
  <td align="center" width="50%"><b>1. Paste links</b><br><img src="docs/screenshots/workspace-add.png" alt="Add links window" width="100%"></td>
  <td align="center" width="50%"><b>2. Preview and choose files</b><br><img src="docs/screenshots/workspace-preflight.png" alt="File pre-flight and selection window" width="100%"></td>
</tr>
</table>

<p align="center"><sub>Screenshots use sample data to show the flow. If this helps, <a href="https://github.com/a1175815821/MegaDownloader-Revival">give the project a ⭐</a>; see “What it does” below for more.</sub></p>

---

## ✨ What’s new in 2.7.0

- **Transfer center.** See the last minute of transfer speed, queue progress and file segments. Choose **Finish this first** to give one transfer priority while preserving manual pauses.
- **Link inbox and collections.** Paste public shares, star favorites and check them later. Optional clipboard collection stores links encrypted for your Windows account. Adding downloads still takes confirmation.
- **File preview.** Filter by extension and size, undo a selection or compare relative paths and sizes against a local folder. **Select missing only** leaves conflicts for review. Matching sizes do not prove identical contents.
- **Consistent WPF pages.** Settings, account sign-in, cloud browsing, subscriptions, scheduling and tools follow the desktop theme. **Tools → Recommended window size** fits the desktop to your display. Launch with `--classic` to use the classic interface for one session.

## What was new in 2.6.9

- **Web remote 2.0** — the built-in browser page now speaks all 11 UI languages, fits phones (safe areas, 16px inputs, aria-live), updates the DOM incrementally, and adds link preview, a recent-log viewer, browser notifications and speed presets. Queue actions (pause/resume/retry/delete, retry-all-failed, clear completed, speed limit, quota retry) go through POST + CSRF. Sessions use HttpOnly/SameSite cookies, per-IP login lockout, an absolute lifetime cap and idle sliding expiry; security headers and no-store responses cover API and page traffic. Streaming-library pages load bundled jQuery/DataTables with no CDN.
- **`mega://` is opt-in now** — the app no longer writes the protocol registration silently at startup. On first launch it asks once with Register / Skip / Never ask; Settings has an explicit toggle, and the read/unregister path is HKCU-only.
- **Downloads & extraction** — stopping/disposing now wakes workers blocked in socket reads; changing the speed limit wakes throttled sleeps; throttle accounting is atomic; staged extraction files are length-checked, compound archives (`.tar.gz`, `.tgz`, `.tar.bz2`, `.tar.xz`, `.gz`, `.bz2`, `.xz`, `.zst`) go through 7-Zip, `.partN.rar` volumes parse correctly, and archives with different passwords are queued separately.
- **Hidden links & clipboard** — tokens are tracked per placeholder, undo/paste-back/cut/drag reorder restores the matching snapshot, every copy of a repeated URL is encoded, and clipboard text copied while a dialog is open is queued for replay instead of dropped.
- **Settings & subscriptions** — saving rolls back on error/early exit, backup recovery is announced once, ACL denial is distinguished from a transient lock, and an undecryptable web password asks for re-entry. A failing subscription item no longer aborts the scan round or consumes the daily slot; parent renames refresh delivered paths.
- **Cleanup & docs** — removed unused image resources, synced the three READMEs, release notes, changelog, Web-remote checklist and maintainer release steps.
- **Verified** — 79 regression cases, **1,784 assertions** and the UI-only suite (372 assertions) all pass. [Full changelog](docs/CHANGELOG.md).

## What was new in 2.6.8

- **Review-fix round (8 user-visible defects)** — reopening Settings no longer resurrects edits you cancelled; context-menu **Reset** now keeps resume progress for quota failures and skips permanent (dead-link) failures instead of wiping the partial file; deleting a task that is currently extracting actually stops the extraction and rolls its output back instead of leaving orphan files; closing the app mid-extraction no longer marks the task as failed (it resumes on next start, like a power cut); a cloud-subscription folder conflict no longer aborts the whole scheduled check round; the disk-space check no longer rejects small downloads that plainly fit; the same archive queued by two tasks with different passwords no longer loses the second password; and rapid clicks on “Check for updates” no longer stack up multiple result dialogs.
- **Streaming library management restored** — Save / Delete / Open VLC on the Manage page failed with “Forbidden”; they now go through POST + CSRF.
- **Public share links & subscriptions refined** — unencoded share links (modern, legacy `#F!`, `mega://`, folder-child) resolve through the anonymous listing so account downloads keep the real per-file key; a file renamed into a subscription's extension filter is treated as an update; subscription titles follow the share breadcrumb.
- **Failure handling aligned** — Retry All Failed matches the failure banner policy (skips permanent failures, preserves quota/delivered progress); EBLOCKED now reads “file unavailable” instead of a raw error code; “Remove all failed → delete .part” keeps delivered outputs.
- **Dialog Enter keys fixed** — Enter in the Settings and preflight search boxes runs the search instead of saving/adding by accident.
- **Verified** — 66 regression cases, **1,476 assertions** and the UI-only suite (372 assertions) all pass. [Full changelog](docs/CHANGELOG.md).

## 📦 Download options and requirements

Choose either file from [Releases](../../releases/latest):

| File | Choose it when… |
| --- | --- |
| **`MegaDownloader.exe`** (single file) | Download and run; embedded DLLs are verified and cached on disk before loading |
| **`MegaDownloader-Revival-win-x86.zip`** (portable folder) | Extract the complete archive; this separately built executable loads the supplied DLLs, with the account module in `native/x64` |
| **`SHA256SUMS.txt`** | Verify a downloaded file with `Get-FileHash` in PowerShell |

Requires Windows 7 SP1 or later and .NET Framework 4.8 (built into Windows 10 1903+; older systems are offered the installer). No installer or admin rights are needed.

Besides clipboard detection, links can be added by dragging them onto the window, using **Add Link** on the toolbar, or clicking a `mega://` protocol link in your browser.

---

## 🚀 What it does

**Download engine**

- **Multi-threaded** — several concurrent connections per file to saturate your bandwidth
- **Resume that actually works** — pause, resume, retry; survives restarts and recovers partial files
- **Folder downloads** — recursive parsing of shared folders, pick only the subfolders or files you need
- **Speed limits** — global, or per task for anonymous downloads
- **Failure self-healing** — failed tasks retry on a schedule, permanently dead ones are excluded (v2.5)
- **Quota circuit breaker** — when MEGA's quota runs out the app pauses with a countdown and resumes automatically; the legacy retry mode is still there, off by default (v2.5)
- **Automatic extraction** — RAR / 7Z / ZIP on completion, including multi-volume and password-protected archives, without overwriting existing files
- **Verified output** — when the link contains a MetaMAC, downloaded files are verified before they are marked complete (v2.5.9)
- **MEGA accounts** — sign in with one or more accounts, download public links through them, and rotate accounts when quota runs out (v2.6.5)

**Getting links in**

- **Four ways** — clipboard monitoring · drag and drop · manual paste · `mega://` protocol
- **Batch pre-flight** — inspect and choose files before committing a large share (v2.6)
- **ELC containers** — import and export encrypted link containers; `enc` / `enc2` / `fenc` / `fenc2` / `elc` all supported
- **Cloud drive** — browse your drive or shared folders, bind a folder to a local directory, and check for new or updated files (v2.6.5)
- **Folder subscriptions** — check bound cloud folders daily and queue new or changed files automatically (v2.6.6)
- **Public share subscriptions** — subscribe to a folder inside a public share from the preview; backfill existing files or follow only future updates, downloading with Anonymous or a chosen account (v2.6.7)

**Workbench**

- **Responsive startup** — background queue recovery and file-lock retries; no blocking WMI or performance-counter queries (v2.6.2)
- **Task search** — package, file and path with `Ctrl+F` (v2.6)
- **Scheduled downloads** — daily window or one-off appointment (v2.6)
- **Collapsible details** — queue stats, task list and details that yield space on narrow windows
- **Dark / light themes** — follows the system, or set manually
- **11 UI languages** — English · Español · 简体中文 · 繁體中文 · Русский · Français · Deutsch · Italiano · Português (BR) · Magyar · Română
- **Web interface 2.0** — built-in HTTP server with an 11-language, phone-friendly page; queue actions, speed limit, quota retry, recent log, link preview and notifications; enable LAN access to push downloads from your phone (v2.6.9)

**Extras**

- **Stream while downloading** — integrated VLC playback of files that aren't finished yet
- **Streaming library** — manage regular streaming sources visually
- **Steganography tools** — hide files inside images or video (F5)

<details>
<summary><b>All supported link formats</b></summary>

<br>

- New format: `mega.nz/file/ID#KEY`, `mega.nz/folder/ID#KEY` (v1.9+), including subfolder and single-file links inside a share
- Legacy: `mega.nz/#!ID!KEY`, `mega.co.nz/#F!ID!KEY`
- Encrypted: `mega://enc?…`, `mega://enc2?…`, `mega://fenc?…`, `mega://fenc2?…`, `mega://elc?…`

```
https://mega.nz/file/abcDEFgh#IjklMNopQRstUVwxYZ1234567890
https://mega.nz/folder/abcDEFgh#IjklMNopQRstUVwxYZ1234567890
https://mega.nz/#!abcDEFgh!IjklMNopQRstUVwxYZ1234567890
mega://enc?_xlPqemSILarh5VBKbhSTFyQQQ0
```

> Support for discontinued services was removed in v2.0: MegaCrypter, YouPaste, LinkCrypter, EncrypterMe.ga and goo.gl short links.

</details>

---

## 🖼️ Interface

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/workspace-dark.png">
  <img alt="Transfer center" src="docs/screenshots/workspace-light.png" width="100%">
</picture>

<table>
<tr>
<td align="center" width="50%"><b>Settings</b><br><img src="docs/screenshots/workspace-settings.png" alt="Settings" width="100%"></td>
<td align="center" width="50%"><b>Collections</b><br><img src="docs/screenshots/workspace-collection.png" alt="Collections" width="100%"></td>
</tr>
<tr>
<td align="center" width="50%"><b>Link inbox</b><br><img src="docs/screenshots/workspace-inbox.png" alt="Link inbox" width="100%"></td>
<td align="center" width="50%"><b>Cloud drive</b><br><img src="docs/screenshots/workspace-drive.png" alt="Cloud drive" width="100%"></td>
</tr>
</table>

<p align="center"><sub>The screenshots show sample data in the Simplified Chinese interface. The desktop and dialogs are available in eleven languages.</sub></p>

---

## 📖 Where this project came from

MegaDownloader is a MEGA download manager by Spanish developer **Andres Soliño**, known for being lightweight, stable and multi-threaded. Upstream maintenance stopped after v1.8, and MEGA has since changed its link formats (`mega.nz/file/...`, `mega.nz/folder/...`) — so the old version can't recognise new links and its core features stopped working.

This repository brings it back: v1.8 was decompiled to recover the source, and fixes and refactoring have continued on that basis — **200+ fixes and hardening** so far (crashes, silent data loss, security, compatibility), released regularly under semantic versioning.

| | Original v1.8 (abandoned 2018) | **This repo, v2.7.0** |
| --- | --- | --- |
| New `mega.nz/file` / `/folder` links | ❌ not recognised | ✅ supported since v1.9 |
| MEGA quota exhausted | hangs / errors out | ✅ auto pause + countdown resume (v2.5) |
| Failed tasks | manual retry only | ✅ scheduled self-healing (v2.5) |
| Adding a big share | paste and hope | ✅ batch pre-flight with folder tree (v2.6) |
| Finding a task | scroll the whole queue | ✅ search by package, file or path (v2.6) |
| Unattended downloads | — | ✅ daily window or one-off schedule (v2.6) |
| Signed-in MEGA downloads | — | ✅ multiple accounts, cloud drive, private resume (v2.6.5) |
| Startup | blocking first paint | ✅ window paints before background queue recovery (v2.6.2) |
| UI theme | system grey only | ✅ dark / light, follows system (v2.0) |
| Stability | — | ✅ 200+ crash / data-loss / security fixes |
| Maintenance | abandoned | ✅ active, Issues answered |

> ⚠️ **Legal notice**: This project is derived from the decompilation of third-party published software, with the sole purpose of fixing compatibility issues to restore its usability. If the original author believes this repository infringes upon their rights, please contact us via an Issue, and we will cooperate to resolve the matter.

---

## ❓ FAQ

**It says quota exceeded.**
MEGA limits free accounts and IPs. Since v2.5 the app pauses automatically and resumes after the countdown; if you can't wait, enable "quota breakthrough mode" in Settings to keep retrying.

**Where are my settings and download queue?**
In `%LOCALAPPDATA%\MegaDownloader\`. You can move or delete the program folder freely; back up that directory before reinstalling Windows.

**Do old-format links still work?**
Yes — old and new formats, `mega://` encrypted links and ELC containers are all supported (full list above).

**Does it need admin rights?**
No. It's portable and runs without elevation.

**Is there a Mac / Linux version?**
The desktop app uses WPF and WinForms on Windows. You can enable the built-in web interface to manage downloads from a browser on other devices.

**Does scheduling keep my PC awake?**
No. The app must be running; it doesn't register a wake timer or run as a service.

**Found a security issue?**
Please don't open a public issue — see [SECURITY.md](SECURITY.md).

---

## 🛠️ For developers

<details>
<summary><b>Building from source</b></summary>

<br>

**Requirements**: Visual Studio 2019 or 2022 · .NET Framework 4.8 developer pack · Windows 7 SP1+

```bash
git clone https://github.com/a1175815821/MegaDownloader-Revival.git
cd MegaDownloader-Revival
# Open MegaDownloader.sln in Visual Studio, then Ctrl+Shift+B
```

Command-line build:

```bash
msbuild MegaDownloader.sln /p:Configuration=Release /p:Platform=x86
```

Output goes to `bin/<Configuration>/MegaDownloader.exe`. Build configurations: `Debug` / `Release`.

Regression checks: run `.\Tests\Run-RegressionTests.ps1` in PowerShell (requires the .NET SDK). Tests use temporary files and a local HTTP server; no MEGA account is needed. See [Tests/README.md](Tests/README.md).

The default build embeds dependencies; `/p:EmbedDependencies=false` builds the portable folder edition with separate intermediate files. Both reuse the prebuilt x64 account module from `Native/MegaAccount/prebuilt/x64/`. See [release packaging](docs/guides/RELEASE-PACKAGING.zh-CN.md) and [native module rebuild instructions](Native/MegaAccount/README.md).

**Tech stack**: VB.NET · .NET Framework 4.8 · WPF / WinForms · BouncyCastle (crypto) · Newtonsoft.Json · ObjectListView · SharpCompress (decompression) · HttpServer/Fadd (web) · F5Lib (steganography)

</details>

<details>
<summary><b>Project structure</b></summary>

<br>

```
MegaDownloader/
├── Clases/                 # Core classes (crypto, download, config, theme, pre-flight, scheduling)
├── Controls/               # Custom controls
├── Forms/                  # Window hosts, command handlers and desktop pages
├── Workspace/              # WPF layouts, styles, dialogs and list views
├── HttpModule/             # Built-in web server modules & HTML templates
├── Stegano/                # Steganography forms
├── Resources/
│   ├── DLLs/               # Third-party DLL dependencies
│   ├── Language/           # Localization XML (11 languages)
│   └── Binaries/           # Bundled 7zr.exe
├── docs/                   # Docs and screenshots
├── Tests/                  # Download, extraction and streaming regression checks
└── MegaDownloader.sln
```

See [CONTRIBUTING](docs/CONTRIBUTING.md) for the contribution workflow, code style and release process.

</details>

---

## 📚 Documentation

| Documentation | Content |
| --- | --- |
| [CHANGELOG](docs/CHANGELOG.md) | Complete version history and per-version fix details (Simplified Chinese, authoritative) |
| [CONTRIBUTING](docs/CONTRIBUTING.md) | Contribution process, coding style, release process |
| [SECURITY](SECURITY.md) | How to report a vulnerability |
| [CODE OF CONDUCT](CODE_OF_CONDUCT.md) | Community expectations |
| [2.7.0 release notes (Chinese)](docs/RELEASE-2.7.0.zh-CN.md) | Desktop changes, compatibility and offline checks |
| [Release 2.7.0](https://github.com/a1175815821/MegaDownloader-Revival/releases/tag/v2.7.0) | Highlights, downloads and checksums for v2.7.0 |

The README is maintained in three languages; CONTRIBUTING exists in English and Simplified Chinese, the CHANGELOG in Simplified Chinese. If you update one, please update the others:

| Language | README | CHANGELOG | CONTRIBUTING |
| --- | --- | --- | --- |
| English | `README.md` (repo root) | `docs/CHANGELOG.md` | `docs/CONTRIBUTING.md` |
| Simplified Chinese | `docs/README.zh-CN.md` | `docs/CHANGELOG.md` | `docs/CONTRIBUTING.zh-CN.md` |
| Russian | `docs/README.ru-RU.md` | `docs/CHANGELOG.md` | `docs/CONTRIBUTING.md` |

---

## ⭐ Support this project

If MegaDownloader Revival helps you, here are the highest-impact ways to help back:

- ⭐ **Star this repo** — it's the main signal that keeps the project visible
- 🐛 [Report issues](../../issues) — many recent fixes came straight from user reports
- 🌍 Improve the [translations](docs/CONTRIBUTING.md) — 11 languages exist, native speakers wanted
- 🔗 Share it with someone still hunting for a working MEGA downloader

<a href="https://star-history.com/#a1175815821/MegaDownloader-Revival&Date">
 <picture>
   <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/svg?repos=a1175815821/MegaDownloader-Revival&type=Date&theme=dark" />
   <source media="(prefers-color-scheme: light)" srcset="https://api.star-history.com/svg?repos=a1175815821/MegaDownloader-Revival&type=Date" />
   <img alt="Star History Chart" src="https://api.star-history.com/svg?repos=a1175815821/MegaDownloader-Revival&type=Date" />
 </picture>
</a>

---

## Acknowledgments

- Original MegaDownloader author **Andres Soliño**
- Revival Project maintainer **Yingxue** (v2.0+), and everyone who filed issues or improved translations
- Open-source dependencies: [BouncyCastle](https://www.bouncycastle.org/) · [Newtonsoft.Json](https://www.newtonsoft.com/json) · [SharpCompress](https://github.com/adamhathcock/sharpcompress) · [ObjectListView](http://objectlistview.sourceforge.net/) · [7-Zip](https://www.7-zip.org/)

## License

Released under the [MIT License](LICENSE). Original copyright © 2018 Andres Soliño; copyright for the Revival Project fixes © 2026 MegaDownloader Revival Project contributors.

> Third-party DLLs in this repository are subject to their respective original licenses; users are responsible for verifying compliance.
