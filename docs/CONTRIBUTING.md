# Contributing Guide

First of all, thank you for contributing to the MegaDownloader Revival project! This document walks you through the contribution workflow.

## Code of conduct

Please be friendly and respectful to all participants. We welcome any contribution related to the project's goal (making MegaDownloader usable again) — whether that's fixing bugs, adding features, improving translations, or refining documentation.

## What can I contribute?

| Type | Description |
| --- | --- |
| 🐛 Bug fixes | Fix link parsing, download failures, UI issues, and so on |
| ✨ New features | Support new crypters, new link protectors, new protocols, etc. |
| 🌐 Translation | Improve existing translations or add a language in `Resources/Language/` |
| 📚 Documentation | Improve README, CHANGELOG, and code comments |
| 🎨 UI/UX | Improve WinForms layout, icons, and usability |
| 🔧 Refactoring | Raise code quality without changing behaviour |

## Development environment

- Visual Studio 2019 / 2022
- .NET Framework 4.8 SDK
- Git

## Project structure

The current directory layout, build configurations and test commands are maintained in the root [README](../README.md). In short: core classes live in `Clases/`, WinForms UI in `Forms/`, the built-in web server in `HttpModule/`, the native MEGA account bridge in `Native/MegaAccount/`, and executable regression checks in `Tests/`.

## Contribution workflow

### 1. Fork and clone the repository

```bash
# After forking the repository to your own GitHub account:
git clone https://github.com/<your-username>/MegaDownloader-Revival.git
cd MegaDownloader-Revival
git remote add upstream https://github.com/a1175815821/MegaDownloader-Revival.git
```

### 2. Create a feature branch

```bash
# Branch off the latest main
git checkout main
git pull upstream main
git checkout -b feature/your-feature-name
# or: fix/bug-description, docs/topic, i18n/language-improvement
```

### 3. Develop and test locally

- Open `MegaDownloader.sln` in Visual Studio
- Build with the `Debug` configuration
- Run `bin/Debug/MegaDownloader.exe` to verify your changes

Run the executable regression checks from the project root in PowerShell (.NET SDK required):

```powershell
.\Tests\Run-RegressionTests.ps1
```

The runner builds Release and checks the actual application assembly using temporary files and a loopback HTTP server. It does not load real MEGA accounts or download queues. Use `-Configuration Debug` to run the same checks against Debug. Scope and requirements are in [Tests/README.md](../Tests/README.md).

**Test cases (please cover these):**

- Legacy link: `https://mega.nz/#!abcDEF!ghijklmnop`
- New link: `https://mega.nz/file/abcDEF#ghijklmnop`
- Folder link: `https://mega.nz/folder/abcDEF#ghijklmnop`
- Encrypted link: `mega://enc?...`
- Clipboard auto-detection
- Drag & drop of links

### 4. Commit your changes

Follow the [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/) specification:

```
<type>(<scope>): <subject>

<optional body>

<optional footer>
```

Common types:

- `feat`: new feature, e.g. `feat(url): support mega.nz/embed/ links`
- `fix`: bug fix, e.g. `fix(clipboard): restore broken clipboard monitoring`
- `docs`: documentation, e.g. `docs: fill in the zh-CN translation`
- `refactor`: refactoring, e.g. `refactor(conexion): simplify proxy configuration`
- `i18n`: translation, e.g. `i18n(zh-CN): complete untranslated entries`

```bash
git add .
git commit -m "feat(url): support mega.nz/embed/ links"
```

### 5. Push and open a PR

```bash
git push origin feature/your-feature-name
```

Open a Pull Request against `main` on GitHub. In the description, explain:

- What does this PR change?
- Why is the change needed? (reference the Issue number)
- How can it be tested?
- Does it affect existing functionality?

### 6. Review and merge

A maintainer will review your PR and may request changes. Please be patient — every change is in service of the project's long-term maintainability.

## Code style conventions

- The VB.NET project has `Option Strict On`, `Option Explicit Off`, and `Option Infer On` enabled — **new code must satisfy these constraints**
- File encoding: **UTF-8 with BOM**
- Indentation: **4 spaces**
- Naming:
  - Classes and methods: PascalCase, e.g. `ExtraerFileID`
  - Private fields: camelCase or an underscore prefix, e.g. `_ProxyIP`
  - Local variables: camelCase, e.g. `fileInfo`
- Comments:
  - Non-obvious logic needs a `'` single-line comment
  - Public APIs use `''' <summary>` XML doc comments
- The original project uses Spanish names such as `Clases`, `Configuracion`, `Fichero`. **New code may use English names** to stay consistent, but do not mass-rename existing identifiers

## Adding a new Crypter / Link Protector

Link protectors are **not** one file per crypter — they are handled centrally.
Follow the existing `enc` / `enc2` / `fenc` / `fenc2` support in
[`Clases/URLExtractor.vb`](../Clases/URLExtractor.vb):

1. In [`Clases/URLExtractor.vb`](../Clases/URLExtractor.vb):
   - Add a prefix constant next to `ENCODEDPREFIX` / `ENCODEDPREFIX2` /
     `FOLDERENCODEDPREFIX` / `FOLDERENCODEDPREFIX2`
   - Add a matching regex to `patternMEGAURI()`, keeping the named groups
     `BASIC_ENCODE` and `ENCODED_FILEID`
   - In `CheckFileIDAndFileKey`, extend the prefix branch so the payload is
     stripped and decrypted before `ExtraerFileID` / `ExtraerFileKey` run
2. Put the crypto primitives in
   [`Clases/Criptografia.vb`](../Clases/Criptografia.vb)
   (`Criptografia.AES_EncryptString` / `AES_DecryptString`) instead of a new class
3. Server-encoded links (`mega://elc?…`) are handled separately by
   [`Clases/ServerEncoderLinkHelper.vb`](../Clases/ServerEncoderLinkHelper.vb)
   (`ServerEncode` / `ServerDecode`), matched by `patternELCUri` /
   `patternElcConfig`
4. `Conexion.ObtenerInformacionFichero` in
   [`Clases/Conexion.vb`](../Clases/Conexion.vb) is the single shared entry
   point for fetching file info — it is not per-crypter
5. Wire up the UI in `Forms/Main.vb` if needed

## Documentation and translation

This project maintains **two independent multilingual systems** — one for documentation and one for the app UI. Contributions to either are welcome.

### Documentation languages (README / CHANGELOG / CONTRIBUTING)

Documentation is translated by hand — there is no automatic translation pipeline:

- README is hand-maintained in three languages (`README.md`, `docs/README.*.md`); CONTRIBUTING in English and Simplified Chinese only. **CHANGELOG is maintained in Simplified Chinese only** (`docs/CHANGELOG.md`) — do not create translated copies; non-Chinese readers can use machine translation
- When you update README or CONTRIBUTING, please update all maintained language versions to keep them in sync
- To improve wording, edit the file of the corresponding language directly, or open a PR
- To add a language, copy the English (or Chinese) document to the new language file, then update the language navigation links at the top of each document and the language table

### App UI languages

UI strings live in `Resources/Language/<locale>-Language.xml`, one file per language.

To improve a translation:

1. Find the XML for the target language (e.g. `zh-CN-Language.xml`)
2. Edit the CDATA content of the `<Text>` nodes — **do not change the `key` attribute**
3. If you add a key, make sure `en-US-Language.xml` also has a key with the same name (it serves as the fallback baseline)

### Adding a new UI language

1. Copy `Resources/Language/en-US-Language.xml` to `<locale>-Language.xml`
2. Set the root `id` to a valid culture code (e.g. `ru-RU`) and `name` to the language display name; then translate the CDATA content of every `<Text>` node
3. Register the embedded resource in `MegaDownloader.vbproj`:

```xml
<EmbeddedResource Include="Resources\Language
u-RU-Language.xml" />
```

4. Rebuild and run the app, then select the new language under **Settings → Language**

> When testing changes to an existing language, the disk file at `%LOCALAPPDATA%\MegaDownloader\Language\<locale>.xml` takes priority over the embedded resource. Back it up and temporarily move it aside before restarting, or test in an isolated user account; do not overwrite a user’s custom translations.

> Language key lookup falls back in three stages: disk file → embedded resource → `en-US` → the key itself. So even if some keys are missing, the app will not crash — it just shows English or the raw key.

## Reporting bugs

When filing a bug, please include the following in the Issue:

- **MegaDownloader version** (see About → Version)
- **Windows version**
- **Link type** (paste a full example link; you may redact sensitive parts)
- **Steps to reproduce**
- **Expected behaviour** vs **actual behaviour**
- **Error log** (if any — located in `%LOCALAPPDATA%\MegaDownloader\Log\`)

## Release process (maintainers only)

1. Confirm both `Debug` and `Release` build, and run `.\Tests\Run-RegressionTests.ps1`
2. Update `docs/CHANGELOG.md` (Simplified Chinese only) with the new version section
3. Update `AssemblyVersion` and `AssemblyFileVersion` in `My Project/AssemblyInfo.vb`, plus `ApplicationVersion` in `MegaDownloader.vbproj`; synchronize the current-version highlights in all three READMEs (root English, Simplified Chinese, Russian)
4. Update `VERSION_MEGADOWNLOADER` and `VERSION_UPDATE` in `Resources/InternalConfig.xml` (Base64-encoded)
5. Update `<Version>` in `docs/version.xml`
6. Prepare the release notes in `docs/RELEASE-<version>.zh-CN.md` using the structure below. CI generates initial notes; paste the prepared notes into the GitHub Release page after publishing
   Refresh the native UI screenshots if the interface changed; use the isolated presentation fixtures described in [Tests/README.md](../Tests/README.md).
7. Create and push a Git tag — CI builds the artifacts and creates the GitHub Release automatically:

```bash
git tag -a v<version> -m "Release v<version>"
git push origin main
git push origin v<version>
```

On a `v*` tag, CI automatically:
- Builds Release twice: the single EXE and `/p:EmbedDependencies=false` portable folder edition, using separate intermediate directories
- Runs `Tests\Stage-ReleaseAssets.ps1 -TestStartup`: checks both dependency manifests and payloads, verifies four WPF views, SDK initialization, sign-in dialog and isolated main-form construction in separate .NET Framework processes; user settings are not loaded
- Packages the zip and uploads it to the GitHub Release

The ZIP uses an explicit file list: its separately compiled EXE, config, 15 managed DLLs, four native DLLs in `native/x64`, SDK license and SHA256SUMS.txt (23 files). Its executable must differ from the single-file asset, and must contain no embedded DLL payloads. Logs, PDBs, user configuration, screenshots and tooling are excluded. Asset names remain `MegaDownloader.exe` and `MegaDownloader-Revival-win-x86.zip`. See [packaging commands and signing order](guides/RELEASE-PACKAGING.zh-CN.md).

### Writing the release notes

The release page is the only documentation most users read carefully. Organize it from conclusion to detail, so someone who reads only the first ten lines can still download and upgrade:

1. **Download & upgrade** (blockquote): who should pick which of the two assets; upgrade the single-file edition by replacing the exe, or the ZIP edition by replacing its application files — settings and the download queue live in `%LOCALAPPDATA%\MegaDownloader\` and survive; system requirements (Windows 7 SP1+ · .NET Framework 4.8)
2. **One-sentence summary**: the 3–5 most important changes of this release
3. **What symptom does this fix**: 3–6 user-visible, symptom-style descriptions ("downloads failed every ~2 minutes → fixed") rather than lists of technical nouns
4. **Full details**: sections per area (downloads / decompression / UI / i18n), developer-level depth welcome
5. End with the **Full Changelog** compare link

> For a test pre-release, use a tag with a hyphen (e.g. `v2.7.0-rc.1`); CI marks it as a prerelease. After verification, push a stable tag (e.g. `v2.7.0`) for the full release.

## Contact

- Filing an Issue: GitHub Issues
- Security-related matters: please do not discuss them in a public Issue — contact the maintainers by email instead

---

Thank you again for contributing! Let's bring MegaDownloader back to life. 🚀
