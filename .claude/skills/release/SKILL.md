---
name: release
description: Publish a new TuckIn version to GitHub Releases (the installer and the portable exe), then prepare the Microsoft Store update for the user to submit. Use when the user asks to release / publish a TuckIn version, e.g. "0.4.0 をリリースして" or "/release 0.4.0". Drafts release notes, waits for the user's approval, then tags, uploads and publishes.
---

# Publishing a TuckIn release

Publishes `vX.Y.Z` on https://github.com/nihongi/tuckin/releases with exactly two files built on this PC:
`dist/TuckIn-X.Y.Z-setup.exe` (installer) and `dist/TuckIn-X.Y.Z-portable.exe` (portable).
The names must stay exactly like this: the update check in TuckIn looks for these two names in the latest release.

The repository has **immutable releases** enabled, and a ruleset ("Protect v* tag") stops `v*` tags from being moved or deleted:
once a release is published, its files and tag can never be changed. So everything is checked while the release is still a draft,
and a mistake after publishing is fixed by releasing a new version.

## Rules

- **Never publish without the user's explicit approval of the release notes in this conversation.** Approval of an earlier version does not carry over.
- Push the tag only after the notes are approved: a pushed `v*` tag cannot be moved or deleted.
- Upload only the two exe files above. Never upload anything else (no MSIX, no zips, no files from other folders).
- Never change the files of a published release, never delete or re-upload one, and never move or delete tags. The notes of a published release may be edited only after the user approves the new text in this conversation.
- The Microsoft Store update is submitted by the user in Partner Center. Never sign in to Partner Center or submit anything there; only prepare the package and the text (step 5). The user decides when: for example, they may wait until an earlier submission's certification has finished.
- If any check fails, stop and tell the user what failed. Do not work around it.
- Do not paste or ask for tokens in the chat. `gh` is signed in with a fine-grained token that can write Contents of `nihongi/tuckin` but cannot change repository settings.
- Tests never use the real settings: run TuckIn with `--data-dir <scratch folder>`.

## Steps

### 1. Check that the version is ready

Run in `tuckin/` (Bash):

- `<Version>` in `src/TuckIn/TuckIn.csproj` is `X.Y.Z`.
- `git status --short` is empty, and `main` is pushed (`git log origin/main..main` is empty).
- No tag or release exists yet: `git ls-remote --tags origin vX.Y.Z` prints nothing, and `gh release view vX.Y.Z` fails with "release not found".

### 2. Build and check the files

- Build from the clean commit: `powershell -ExecutionPolicy Bypass -File tools/Build-Release.ps1` (a few minutes; needs Inno Setup 6). It prints both files with their SHA-256.
- Both files in `dist/` must be newer than `git log -1 --format=%cI`.
- Smoke test: copy the portable exe to a new scratch folder, start it with `--data-dir <scratch>\data`, confirm it is still running after about 10 seconds, then close it.
- If the user wants to try the exe files first, show them `dist/` and wait.

### 3. Draft the release notes and ask for approval

Collect the changes since the previous release: `git log --format='%h %s%n%b' vPREV..HEAD` (the commit bodies list the changes) and, if useful, the README diff.

Write the notes to `obj/release-X.Y.Z.md` (obj is not committed) — **Japanese first, then the same content in English** — in the shape of the earlier releases (`gh release view vPREV --json body -q .body`):

```markdown
## 新しい機能
- **機能の名前** — できるようになったことと、その場所(メニュー)。1〜2文。

## 変更 / 修正
- ...(なければ省く)

## ダウンロード(Windows)
| ファイル | 種類 | SHA-256 |
|---|---|---|
| TuckIn-X.Y.Z-setup.exe | 64 ビット版 Windows 10 / 11 用のインストーラー(.NET を含む) | `{SETUP_SHA256}` |
| TuckIn-X.Y.Z-portable.exe | 64 ビット版 Windows 10 / 11 用の実行ファイル1つ(インストール不要、.NET を含む) | `{PORTABLE_SHA256}` |

コード署名をしていないので、Windows の SmartScreen が警告を出すことがあります。そのときは「詳細情報」→「実行」を選んでください。
(Store についての1文)

---

## What's new
...
## Downloads (Windows)
...
```

Writing style: plain words for end users, Japanese UI names in 「」 as they appear in the menus; keep it short.
The hashes are filled in by a script from the files themselves (never typed by hand).
Show the full Japanese part in the chat (title: `TuckIn X.Y.Z`), say where the full file is, and ask the user to approve or request changes. Wait.

### 4. After approval: tag, draft, verify, publish

1. Fill in the hashes (a short Python script reading both files) and write `obj/release-X.Y.Z-final.md`; check that no `{` placeholder is left.
2. Tag the commit the files were built from and push the tag:
   `git tag -a vX.Y.Z -m "TuckIn X.Y.Z" && git push origin vX.Y.Z`
3. Create a draft:
   ```bash
   gh release create vX.Y.Z --draft --verify-tag --title "TuckIn X.Y.Z" --notes-file obj/release-X.Y.Z-final.md dist/TuckIn-X.Y.Z-setup.exe dist/TuckIn-X.Y.Z-portable.exe
   ```
4. Check the draft (drafts are not returned by `releases/tags/...`, so use the list):
   ```bash
   gh api repos/nihongi/tuckin/releases --jq '.[] | select(.tag_name=="vX.Y.Z") | {draft, name, assets: [.assets[] | {name, size, digest}]}'
   ```
   Exactly two assets with the names above, and each `digest` equals `sha256:<local hash>`. If not, stop (the draft can be deleted with the user's OK and recreated).
5. Publish: `gh release edit vX.Y.Z --draft=false --latest`
6. Confirm:
   - `gh api repos/nihongi/tuckin/releases/tags/vX.Y.Z --jq '{immutable, draft, html_url}'` → `immutable: true`, `draft: false`.
     If `immutable` is false, tell the user that release immutability is off in the repository settings (Settings → General → Releases).
   - `gh api repos/nihongi/tuckin/releases/latest --jq .tag_name` is `vX.Y.Z` (this is what the update check in TuckIn reads).
   - Download both files again into a new temporary folder (`gh release download vX.Y.Z -D <dir>`) and compare their SHA-256 with the local files.
7. Report the release URL and the two hashes to the user.

### 5. Prepare the Microsoft Store update (the user submits it)

Only when the user wants this version on the Store now.

1. Build the package: `powershell -ExecutionPolicy Bypass -File tools/Build-Msix.ps1` → `dist/TuckIn-X.Y.Z-x64.msix` (package version X.Y.Z.0).
2. Optionally check it with developer-mode registration (`Add-AppxPackage -Register obj\msix\layout\AppxManifest.xml`), starting it with `Invoke-CommandInDesktopPackage ... -Args "--data-dir <scratch>"` so the real settings are not used; Help → About must say "Microsoft Store 版" and Help must have no update check. Remove the package afterwards.
3. Draft the Store's 「この版の新機能」 / "What's new in this version" (up to 1,500 characters each) in Japanese and English from the approved notes, leaving out what does not apply to the Store version (the update check, the installer, the portable version, SmartScreen). Include versions skipped since `Store に出ている版` in `store/listing.md`. Update the rest of `store/listing.md` if a listed feature changed.
4. Reveal the `.msix` in File Explorer and tell the user how to submit (in Japanese): Partner Center → TuckIn → update submission → Packages (upload, check the version, remove the old package) → Store listings ja-JP and en-US (paste the text; paste text goes in code blocks in the chat) → runFullTrust justification if asked (in `store/listing.md`) → Submit.
5. When the user reports that certification passed, set `Store に出ている版` in `store/listing.md` (commit only when asked).
