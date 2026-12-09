# Game Translator

[Русский](README.md) · **English**

Game Translator translates games and manga on your Windows 11 screen. In a game, translations appear over the subtitles while the camera and background keep moving. In a manga reader, translations appear alongside the dialogue as you scroll.

## Read manga with continuous translation

Select the reading area in your browser or manga reader and press **Ctrl+Alt+T** once. Scroll through a long chapter or turn the page at your own pace. The session stays active and detects new dialogue as it enters the selected area. You only need to select the reading area once, even when a page contains several speech bubbles.

**Each line of dialogue keeps its place on the page.** In dialogue and comic mode, the app groups the lines of each detected passage and anchors its translation to the original text area inside the speech bubble. This helps you follow who is speaking when several characters share a panel. Vertical Japanese and Chinese text is supported, and you can set the reading direction manually. Save the reading area and settings in a profile for the next chapter.

## Translate game subtitles, menus and prompts

- **Dialogue over moving backgrounds.** Select the subtitle strip once. As the scene changes, the detector looks for new lines within that strip. For dialogue that appears one character at a time, you can have the app wait for the text to settle.
- **Several labels in one area.** In menus, the app detects labels, descriptions and values, then places each translation near its source. It checks memory and disk caches for previously translated phrases.
- **Per-game profiles.** Select one area for dialogue and another for item descriptions. A profile saves your regions, languages and overlay settings together.

Text recognition runs locally. Windows Graphics Capture captures the screen, the Paddle GPU detector locates text, and Tesseract reads it. Your chosen service translates the recognized text. Google, Azure and Yandex official APIs use your own credentials. Experimental web providers can be selected separately. The app works from screen pixels without accessing game memory.

## Quick start

1. Choose the source language, target language and translation provider in Settings. Check that the OCR language pack for your source language is installed.
2. Open a game or manga page, create a profile and select the subtitle strip or reading area.
3. Press **Ctrl+Alt+T** to start continuous translation. Press it again to pause. **Ctrl+Shift+F7** translates a single frame. **Ctrl+Alt+O** shows or hides the overlay.

For installation, first-run setup and region configuration, see the [user guide (Russian)](docs/user-guide.md).

## Project status

Development takes place on `main`. Published binary releases may lag behind the source. Textured backgrounds and decorative fonts can cause OCR errors. In some menus a translation may briefly disappear while the original label stays on screen. See the [implementation notes](docs/agents/menu-r15-status.md) and [overlay stability issue](https://github.com/Dementius-cell/Game-Translator/issues/59) for game-test results and remaining work.

## Development priorities

- **Reduce false text detections** on icons, decorative interface elements and textured backgrounds while preserving short lines, digits and punctuation.
- **Reduce CPU, GPU and memory use** during long translation sessions while keeping the overlay responsive when dialogue changes or a new page appears.

The current branch supports offline translation with Hy-MT3 and TranslateGemma 4B on CPU or GPU after the model is downloaded. [Offline translation setup (Russian)](docs/testing/hy-mt3-offline.md)

The [Mini Portable build guide](docs/testing/mini-portable-release.md) covers local builds, GitHub Actions, and the release ZIP layout.

<details>
<summary><strong>Build from source with the Paddle GPU detector</strong></summary>

You will need Windows x64, the .NET 9 SDK, 64-bit CPython 3.12.10 and an NVIDIA GPU with a driver compatible with the pinned Paddle GPU version. Initial dependency and model downloads require internet access. Run these commands from the repository root:

```powershell
.\tools\bootstrap-paddle-runtime.ps1 `
  -PythonRuntimeRoot "$env:LocalAppData\Programs\Python\Python312"

.\tools\verify-paddle-runtime.ps1 `
  -RuntimeRoot .\work\paddle-runtime-win-x64

.\tools\build-track-d-opt-in-release.ps1 `
  -BootstrapRuntimeRoot .\work\paddle-runtime-win-x64 `
  -ValidateRuntimeOnly

dotnet restore GameTranslator.sln -r win-x64
dotnet build GameTranslator.sln -c Release --no-restore
dotnet test GameTranslator.sln -c Release --no-build --no-restore

.\tools\build-track-d-opt-in-release.ps1 `
  -BootstrapRuntimeRoot .\work\paddle-runtime-win-x64 `
  -TesseractLanguagePacks eng,jpn,jpn_vert,chi_sim,chi_sim_vert,tha,kor `
  -SelfContained `
  -ReleaseName v0.1.0-local-paddle
```

The scripts verify the SHA-256 hashes of the detector model and all seven language packs. If you already have the language data in a separate directory, pass its path to the build or runtime verification script with `-TesseractSourceDirectory`.

</details>

[Documentation index](docs/README.md) · [Architecture](docs/02-architecture.md) · [Development roadmap](docs/04-implementation-roadmap.md)
