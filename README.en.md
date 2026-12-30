# OtoShelf

[日本語](README.md) | [English](README.en.md)

[![Build](https://github.com/SagyouDarui900/OtoShelf/actions/workflows/build.yml/badge.svg)](https://github.com/SagyouDarui900/OtoShelf/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/SagyouDarui900/OtoShelf)](https://github.com/SagyouDarui900/OtoShelf/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

OtoShelf is a Windows desktop application that combines a library for finding, auditioning, and organizing audio materials with tools for cutting singing phonemes out of audio and managing them.

It is made for creators who cut short sounds for singing out of audio materials and accumulate them with attributes such as reading, phoneme, and pitch (for example, manual VOCALOID-style arrangements). Input is assumed to be vocals extracted in advance with tools such as UVR5; OtoShelf does not separate accompaniment.

One project holds one character: multiple registered singing sources, the phonemes cut from each source, and their assignments to lyrics. The app has three screens: Audio Cut, Lyric Table, and Audio List. Find and audition materials in Audio List, cut phonemes in Audio Cut, and search and assign phonemes in Lyric Table. Cut phonemes can be handed to a DAW by drag-and-drop.

- **Format**: Windows desktop application (.NET 8)
- **OS**: Windows 10 / 11 (64-bit)
- **Version**: v0.1.9
- **License**: MIT License

## Features

### Audio Cut

- A multi-row wrapped waveform timeline with left/right overlap bands, multi-lane display for overlapping phonemes, phoneme boundary guides, and a playback cursor. One row spans 0.5 to 30 seconds, adjustable with horizontal zoom in 1.25x steps (5 seconds by default). Amplitude can be scaled from 0.5x to 8x, and the same scale applies to the pitch preview in Audio List. Zoom levels and the splitter position at the top of the screen are saved and restored on the next launch.
- Select a range by dragging on the waveform. Drag the edges of the selection to fine-tune its start and end, and click to clear the selection. Right-click or `Space` plays the selected range.
- Registered phonemes are shown as bars on the waveform. Click a bar to select it, double-click or right-click to audition it, and drag its edges to re-edit its start and end boundaries.
- A selector at the top of the screen switches the source being edited. Selecting a phoneme switches the display to the lyrics corresponding to that phoneme.
- Enter lyrics in hiragana or katakana in the lyric field. "息" (breath) and "br" are also supported. Lyrics are parsed into Japanese morae, distinguishing palatalized sounds, "っ", "ん", long vowels, and breaths. Registration progress is displayed.
- English words in lyrics are converted to katakana readings and become mora sequences. For example, "Love you" becomes the four morae "ら ぶ ゆ ー". Conversion uses a built-in dictionary plus rule-based conversion, and the resulting morae carry consonants and vowels, so candidate recommendation and lyric assignment work the same as for Japanese lyrics. "br" is treated as a breath only as an independent token; inside a word such as "break" it does not become a breath. One English syllable may become several morae in katakana ("Love" is two morae). Fitting it to a single note assumes shortening the phonemes in the DAW. Words whose reading differs from the intent can be overridden per word from "英語の読み" (English readings) in Lyric Table. Overrides are saved in the project, and clearing the field restores the built-in dictionary and rule-based reading.
- Quick lyric conversion buttons (`+ 息`, `→ わ`, `→ お`, `→ を`, `Del`) insert a breath into the current mora or replace it.
- Register the selected range as a phoneme. Each phoneme stores its pronunciation, kind (V / CV / VC / VCV / Other), previous vowel, next consonant, pitch, cue position (seconds), use count, memo, and favorite flag. If the pitch is left empty, an estimated value is filled in at registration; the "音程推定" (pitch estimation) button shows the estimate.
- The selected range or the selected phoneme range can be exported as WAV at the bit depth set in the settings (menu "ファイル → 選択範囲をWAV書き出し…").

### Lyric Table

- Registered phonemes are shown in a table with columns for file name, number, pitch, pronunciation, consonant, vowel, previous vowel, next consonant, length, waveform, favorite, use count, memo, start/cue/end times, kind, and phonetic badges. Clicking a column header sorts ascending or descending. Column widths follow the UI font size. Long file names and memos are abbreviated, with the full text shown in a tooltip.
- There are two search rows. The first specifies file name, vowel, consonant, previous vowel, next consonant, and attributes (all, voiced consonants, voiceless consonants, devoiced (consonant only), "ん" allophones, vowels, breaths), with an exact-match option. The second row is a free search with `||`-separated OR search across romaji and hiragana, Hepburn and phonetic notations (`ch`, `ts`, `sh`, `f`, `dz`, `dj`).
- The phonetic badge column shows phoneme attributes (voiced, voiceless, devoiced, place-of-articulation marks such as "ん[m]", vowels such as "母音[o]", breaths).
- Favorites, use counts, and memos can be edited directly in the table. Auditioning is done by selecting a row ("行選択で試聴", enabled by default). Double-clicking a row, or pressing Space / Enter while the table has focus, also auditions. Double-click and Space / Enter auditioning work even when "行選択で試聴" is disabled. No auditioning happens while editing a cell.
- "現在モーラ候補" (current mora candidates) shows phoneme candidates matching the current lyric mora. Ranking is based on Japanese phonetics. For example, because the place of articulation of "ん" changes with the following sound ([m] in "さんぽ", [ŋ] in "さんか"), "ん" matching the following sound ranks higher. Phonemes with devoiced vowels (such as "す" in "すき") also match as devoiced consonants. Pronunciation match and approximation ("を" and "お", "ぢ" and "じ", "づ" and "ず"), kind, previous vowel, next consonant, favorites, and use counts are also considered. Setting a "目標ピッチ" (target pitch; MIDI note number 36 to 84, set with "ピッチ設定" and cleared with "ピッチ解除") for the current mora ranks phonemes whose pitch is closer to the target higher.

The target pitch is the pitch at which that mora is to be sung. In cut-and-paste work, the farther the source pitch is from the target melody, the more the sound degrades under pitch shifting in the DAW. With a target pitch set, sources with a closer pitch can be chosen first among candidates with similar pronunciation and context. Usage:

1. Confirm the lyrics and display candidates with "現在モーラ候補".
2. Compare with the pitch curve of the original song (the F0 shown in the waveform preview in Audio List) or the pitch in a transcribed MIDI, and enter the pitch of that mora in the "目標ピッチ" field. The note name (for example A4) is shown next to it.
3. Pressing "ピッチ設定" updates the candidate ranking. The ranking reason shows the signed difference from the target, such as "ピッチ差+32セント". The pitch difference gives the maximum bonus within 25 cents and no bonus beyond 500 cents. Phonemes without an estimated pitch receive no bonus and are shown as "ピッチ未推定".
4. "選択候補を割当" assigns the candidate and moves to the next mora. Target pitches are saved in the project per mora position.

Morae without a target pitch are ranked by pronunciation and context only. If the lyrics change and the mora count changes, the target pitch sequence is adjusted to the new mora count, but positions may shift. Set target pitches after confirming the lyrics. "選択候補を割当" assigns the selected candidate to the current mora and moves to the next mora; assignment increments the use count by 1. "候補解除" clears the candidate display.

### Audio List (material browser)

- Register material folders and list the audio files in them as materials. Folders registered with "フォルダー追加" are scanned including subfolders and shown as a tree. The tree shows the number of sources. "再スキャン" reloads the registered folders. Audio files and folders can also be added by dragging them onto the tree or the list.
- Changes in registered folders are monitored, and file additions, changes, deletions, and renames trigger an automatic rescan. A failed scan never deletes registered materials or phoneme data.
- The material list shows material name, format, length, sample rate (Hz), bit depth (bit), channel count (ch), phoneme count, favorite (star mark), status, matching phonemes, and waveform. Waveform thumbnails are generated asynchronously for displayed rows and kept in a size-limited cache. Clicking a column header sorts the list.
- The search field searches across materials and phonemes. Space-separated terms are AND, `||`-separated terms are OR, and `-term` is an exclusion. Search targets include material name, path, lyrics, tags, memo, format, length, sample rate, bit depth, channel count, favorite, and status, plus phoneme pronunciation, consonant, vowel, kind, surrounding sounds, memo, use count, times, and pitch. On rows matching a phoneme, "一致音素を開く" or a double-click shows the corresponding source and phoneme.
- Materials can be auditioned, with auto-play, loop, and continuous playback options, play/stop, waveform and F0 pitch curve display, seek by clicking and dragging on the waveform, and playback position display. The pitch graph and details pane can be collapsed. The boundaries between folders, list, and preview can be dragged to change widths, and the positions are saved.
- Each material can be marked as a favorite (star mark), and its tags and memo can be edited. Multiple materials can be selected to replace tags and memos in bulk. Tags and memos are searchable.
- Sources deleted from their folder remain in the list, keeping their phonemes and lyric assignments. Information about missing sources and their phonemes is never deleted automatically. Relink candidates are narrowed by file name, length, sample rate, and channel count. When a project is opened and when rescanning, a missing source with exactly one candidate is relinked automatically. With multiple candidates, no automatic choice is made and the candidate count is shown in the status column. "音源を再リンク" relinks a missing source to another file manually.
- Dragging a row of the material list to a DAW hands over the whole source file. This is separate from the drag-and-drop that hands over cut phoneme WAV files.
- Sources can be deleted from the list. The "音源を一覧から削除" button, the list context menu, or the `Delete` key deletes the selected sources (multiple selection supported). A confirmation dialog shows the target source names and the number of related phonemes. Only the list registration is deleted; the audio files themselves are not deleted. Related phonemes and lyric assignments are kept as missing, and adding the same source again restores the association with its phonemes. This operation cannot be undone with Undo. If a deleted source was open, the waveform display clears and a notice that the phonemes are kept is shown.
- Folder registration can be removed. Select a registered folder in the tree and use the "フォルダー登録を解除" button or the tree context menu. The folder is then excluded from monitoring and rescanning. Registered sources remain in the list and can be deleted individually. Audio files themselves are not deleted.

### Common

- Projects are saved and loaded in OtoShelf's own JSON format. Closing or switching projects with unsaved changes shows a save confirmation. Load and save errors are shown in dialogs.
- Undo and redo cover phoneme registration, update, and deletion; lyric and assignment editing; and source favorite, tag, and memo editing. The history holds up to 100 steps.
- Selecting a phoneme generates a cut WAV asynchronously (can be disabled in the settings). Cut WAV files include margins before and after (100 ms by default), short fades at both ends (2 ms by default), and boundaries snapped to zero crossings within ±2 ms. This reduces clicks when short-cut phonemes are spliced together. The output format can be 16-bit PCM (default), 24-bit PCM, or 32-bit float. Unneeded cut WAV files are cleaned up automatically on phoneme deletion, regeneration, and project saving. Manual cleanup is available from the menu "ツール → 切り出しWAVキャッシュを整理".
- Dragging the `.wav` icon in the left navigation to a DAW hands over the cut WAV of the selected phoneme. If no phoneme is selected or no cut WAV has been generated, the open source file is handed over. A completed drop increments the use count by 1.
- The menu "ツール → キャラクター分析 (音域・音節長)…" analyzes registered phonemes, for checking the vocal range of singing materials and how syllable lengths fit an assumed BPM. Filtering by favorites only, vowel, and source is available, with range analysis (MIDI cent and semitone distribution, KDE curve) and syllable-length analysis (millisecond histogram, note-value coverage per assumed BPM). There is no character-to-character comparison feature in this dialog.
- Recent projects (up to 10) are recorded. Window position, size, and maximized state are saved and restored on the next launch. Unexpected exceptions are recorded in the log.

## Operation

### Basic flow

1. Create a project from the menu "ファイル → 新しいキャラクター".
2. Register material folders and find materials by folder or search. Options include choosing an audio file with `Ctrl+F`, dragging audio files or folders onto Audio List, and registering folders with "フォルダー追加".
3. Audition materials in the material list while checking waveforms, lengths, and audio formats, and choose the materials to use.
4. Drag on the Audio Cut waveform to select a range, and register it as a phoneme with `Shift` (outside input fields) or `Ctrl+Enter`. Edit its pronunciation, kind, previous vowel, next consonant, pitch, memo, and other attributes.
5. Enter the lyrics in hiragana and continue cutting while checking the registration order of phonemes. Register breaths as needed. English lyrics can be entered as-is and are converted to katakana readings. Override readings of words that need correction from "英語の読み" in Lyric Table.
6. Search by both material name and phoneme attributes, and audition and edit the results. Display candidates for the current mora with "現在モーラ候補" in Lyric Table and assign them with "選択候補を割当".
7. Select a phoneme and drag the `.wav` icon on the left to a DAW. Save the project with `Ctrl+S`. If audio files have been moved or are missing, re-specify their locations in Audio List.

### Shortcuts and mouse operation

| Operation | Description |
|---|---|
| `Ctrl+F` | Add a source |
| `Ctrl+G` | Open a project (phoneme-DB-format JSON is also detected and imported automatically) |
| `Ctrl+S` | Save the project |
| `Ctrl+Z` / `Ctrl+Y` | Undo / Redo (except during text input) |
| `Shift` (outside input fields) / `Ctrl+Enter` | Register the selected range as a phoneme |
| `Space` | Play/stop the selected range (in Audio List, play/stop the selected source; except during text input) |
| `Escape` | Stop playback |
| `Ctrl+wheel` (on the Audio Cut waveform) | Horizontal zoom (changes one row span in 1.25x steps, keeping the screen position of the time under the mouse) |
| `Shift+wheel` (on the Audio Cut waveform) | Amplitude zoom (changes the scale in 1.25x steps) |
| `Ctrl++` / `Ctrl+-` (with focus on the Audio Cut waveform) | Zoom in / out horizontally (reference point in the order: selection center, playback position, display center) |
| `Ctrl+0` (with focus on the Audio Cut waveform) | Return one row span to 5 seconds |
| "-" / "+" buttons (top of the Audio Cut screen) | Change horizontal zoom and amplitude zoom one step at a time (shows the current row span and amplitude scale) |
| `Enter` (Audio List tree) | Move to the list |
| `Enter` (Audio List list) | Open the matching phoneme or Audio Cut |
| `Esc` (Audio List list) | Stop playback and return to the folder tree |
| `Delete` (Audio List list) | Delete the selected source from the list (with confirmation; phonemes are kept) |

Mouse operation:

- Audio Cut: Drag to select a range, drag edges to fine-tune, click to clear the selection, right-click to play. Click a phoneme bar to select it, double-click and right-click to audition, drag edges to re-edit boundaries. `Ctrl+wheel` for horizontal zoom, `Shift+wheel` for amplitude zoom. The "-" / "+" buttons at the top of the screen do the same.
- Lyric Table: Click column headers to sort. Edit favorite, use count, and memo cells directly.
- Audio List: Click column headers to sort. Drag a row to hand the original audio file to a DAW. Click and drag on the waveform and pitch graph to seek.

## Installation and Build

### Installation

- Latest version: v0.1.9 (see [CHANGELOG.md](CHANGELOG.md))
- Download a ZIP from [GitHub Releases](https://github.com/SagyouDarui900/OtoShelf/releases), extract it to any folder, and run `OtoShelf.exe`. Two ZIP variants are provided:
  - Self-contained (e.g. `OtoShelf-v0.1.9-win-x64.zip`): a single-file build that includes the .NET runtime, so it runs without any additional installation.
  - Framework-dependent (e.g. `OtoShelf-v0.1.9-win-x64-framework-dependent.zip`): `OtoShelf.exe` plus its DLLs. It requires the [.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0); download the Windows x64 build of ".NET Desktop Runtime 8.x" from that page and install it first.
  - If you are not sure which to choose, pick the self-contained ZIP, which needs no additional installation. If the .NET 8 Desktop Runtime is already installed, the smaller framework-dependent ZIP will also run.
- Requirements: Windows 10 / 11 (64-bit)
- FLAC loading requires FLAC decoding support in Windows Media Foundation. On Windows N editions, the Media Feature Pack is required.
- The executable is not code-signed, so Windows SmartScreen may show a warning on first launch. Select "More info" and then "Run anyway" to start the app.

### Build

Building requires the .NET 8 SDK.

```powershell
dotnet build .\OtoShelf.csproj
```

Tests:

```powershell
dotnet test .\tests\OtoShelf.Tests\OtoShelf.Tests.csproj --configuration Release
```

For developer real-material tests, set the path of a phoneme-DB-format JSON in the environment variable `ONSO_REAL_NATIVE_JSON` and run the following command. Source and JSON contents are not included in test results.

```powershell
dotnet test .\tests\OtoShelf.Tests\OtoShelf.Tests.csproj --configuration Release --filter Category=RealAudio
```

## Technical Notes

### Phoneme-DB JSON compatibility

OtoShelf's native project format is its own JSON. Separately, it has compatibility features for phoneme-DB-format JSON.

The phoneme DB is a tool for cutting and managing phonemes; its project files are JSON and its work screens are Audio Cut and Word List. OtoShelf is a reimplementation that respects the phoneme DB's screens and operability, and it can read and write phoneme-DB-format JSON. OtoShelf is implemented independently and has no affiliation or official relationship with the distributor of the phoneme DB.

- Import: Phoneme-DB-format JSON is imported read-only, from the menu "ファイル → 音素DB形式JSONをインポート…" or by automatic format detection from "プロジェクトを開く" (`Ctrl+G`). Imported content is the lyrics and phoneme assignments per audio file. Phoneme times are read as milliseconds. Phoneme kinds and other attributes are filled in from mora analysis of the imported lyrics. The original JSON file is not modified. Unsupported types or invalid time ranges are reported as import errors.
- Export: The menu "ファイル → 音素DB形式JSONで書き出し…" exports the current project in phoneme-DB-format JSON under a different name. Exporting over the import source file is not possible. Source paths are recorded as relative paths from the export destination folder where possible.

### Settings

The settings screen (menu "オプション → 設定…") has the following items. Values in parentheses are defaults.

General / Phoneme registration:

- Save projects automatically (off): Saves projects with a decided save location automatically when changed.
- Register all characters (symbols, kanji, etc.) (off): Includes symbols, kanji, and similar characters in lyric mora analysis.

Table / Search:

- Generate the table when switching tabs (on)
- Show only one consonant kind (on): Limits consonant display in Lyric Table to one kind.
- Show all data when the search field is empty (on)
- Audition automatically on Lyric Table row selection (on)

Audio output / Drag-and-drop:

- Generate cut WAV automatically on phoneme selection (on)
- Separate folders per project (on): Places cut WAV files in a project-name folder under the output destination.
- WAV file output path (`%LOCALAPPDATA%\OtoShelf\waves`)
- Margins before/after (ms) (100): Padding included before and after cut WAV files.
- Fades at both ends (ms) (2): Fade length applied to both ends of cut WAV files. 0 to 10 ms; if it exceeds half the clip length, it shrinks to half. 0 means no fade.
- Snap cut boundaries to zero crossings (on): Moves start and end positions to the nearest zero crossing within ±2 ms. If snapping would erase the range, it is not applied.
- Output format (16-bit PCM): Format of cut WAV files. 24-bit PCM and 32-bit float are also available.

Display:

- UI font size (9): Changes the text size of the whole screen in the range 9 to 14. Waveform row heights, table row heights, navigation, column widths, and other dimensions follow.

### Data locations

- Settings: `%LOCALAPPDATA%\OtoShelf\settings.json` (includes the settings screen items, Audio List playback settings, waveform horizontal and amplitude zoom, splitter positions, recent projects, and window state)
- Default cut WAV output: `%LOCALAPPDATA%\OtoShelf\waves` (changeable in the settings. When "Separate folders per project" is on, a source-name folder is created under the project-name folder and cut WAV files are placed inside)
- Project backups: Each project save leaves the previous save content as `<project file name>.bak` in the same folder.
- Logs: `%LOCALAPPDATA%\OtoShelf\logs\` (exceptions are recorded in per-date files; attach the log of the relevant day when reporting problems)

### Data handling

- Audio files stay in the user's folders. Projects store file locations and management information. Original audio files are never moved, deleted, or overwritten.
- Information about missing sources and their phonemes is never deleted automatically. Automatic relinking happens only with a single matching candidate; multiple candidates wait for an explicit user choice.
- Project saves write to a temporary file and replace the target, keeping the previous save as `.bak` on each save.
- Cut WAV files are generated as temporary files and then replaced. They never overwrite the source audio.
- A failed folder scan does not implicitly delete registered materials or user data.

### Limitations

- Supported audio formats are 8-bit, 16-bit, and 24-bit PCM WAV and FLAC, in mono or stereo. FLAC loads only in environments where Windows Media Foundation can decode it. Other formats are shown as unsupported in Audio List.
- Input is assumed to be separated vocal sources. Accompaniment separation is not performed.
- Pitch estimation is an auxiliary value combining the YIN method and normalized autocorrelation. It may misestimate for singing vibrato, consonants, and unvoiced sounds. Correct the MIDI note number as needed.
- Audio is handed over to a DAW by drag-and-drop and WAV export. There is no DAW-specific integration.
- Automatic relinking after source files or folders are moved happens only when exactly one candidate matches inside the registered folders. With multiple candidates, or after moving outside the registered folders, relink manually with "音源を再リンク" in Audio List.
- In character analysis, another project can be opened read-only to compare pitch distribution and syllable lengths. The comparison project is not modified.
- The Audio Cut waveform shows one source at a time.
- Katakana conversion of English lyrics is an approximation for singing English with Japanese phoneme materials. Because one English syllable becomes multiple morae, fitting it to a single note requires shortening in the DAW. Override words whose converted reading does not fit with "英語の読み". Replacing a mora derived from an English word with Audio Cut quick replacement replaces the whole word.
- Detailed waveform peaks number at most 524,288. A 0.5-second row displays 0.9 seconds including overlap; at a display width of 1,200 px, peaks per pixel are about 1.3 for 5 minutes of audio, about 0.65 for 10 minutes, and about 0.33 for 20 minutes. Audio up to about 5 minutes has at least 1 peak per pixel, but beyond 10 minutes the 0.5-second-row waveform becomes coarse. Larger row spans increase peaks per pixel.

## Notes

- This application was created with the support of generative AI. Support for environment-specific issues and feature requests may not be possible. Pull requests for bug fixes are welcome.
- The creator is not responsible for any damage or problems arising from the use of this software.
- When reporting problems, attach the log of the relevant day from `%LOCALAPPDATA%\OtoShelf\logs\`.

## Credits

- The material-browser operability (folder tree, material list, metadata, waveform preview, search, bookmarks, continuous audition) takes its cues from the publicly described features of [MUTANT](https://sonicwire.com/mutant). The screens are not a copy of MUTANT.

## License

OtoShelf is distributed under the MIT License. See [LICENSE](LICENSE) for the copyright notice and full license text (Copyright (c) 2026 🈂️行).

Copyright notices and licenses for bundled third-party software (NAudio, .NET Runtime) are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

OtoShelf is an independent implementation. It does not include source code or executables from existing software, and it is not affiliated with any existing product.
