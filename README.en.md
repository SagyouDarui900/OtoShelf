# OtoShelf

[![Build](https://github.com/SagyouDarui900/OtoShelf/actions/workflows/build.yml/badge.svg)](https://github.com/SagyouDarui900/OtoShelf/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/SagyouDarui900/OtoShelf)](https://github.com/SagyouDarui900/OtoShelf/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

OtoShelf is a Windows desktop application that combines a library for finding, auditioning, and organizing audio materials with tools for cutting singing phonemes out of audio and managing them. It is made for creators who cut short sounds for singing out of audio materials and accumulate them with attributes such as reading, phoneme, and pitch (for example, manual VOCALOID-style arrangements). Input is assumed to be vocals extracted in advance with tools such as UVR5; OtoShelf does not separate accompaniment.

This English README is a summary. The Japanese [README.md](README.md) is the authoritative document.

One project holds one character: multiple registered singing sources, the phonemes cut from each source, and their assignments to lyrics. The app has three screens: Audio Cut, Lyric Table, and Audio List. Find and audition materials in Audio List, cut phonemes in Audio Cut, and search and assign phonemes in Lyric Table. Cut phonemes can be handed to a DAW by drag-and-drop.

The material-browser operability (folder tree, material list, metadata, waveform preview, search, bookmarks, continuous audition) takes its cues from the publicly described features of [MUTANT](https://sonicwire.com/mutant). The screens are not a copy of MUTANT.

## Download

- Latest version: v0.1.0 (see [CHANGELOG.md](CHANGELOG.md))
- Download a ZIP from [GitHub Releases](https://github.com/SagyouDarui900/OtoShelf/releases), extract it to any folder, and run `OtoShelf.exe`. Two ZIP variants are provided:
  - Self-contained (e.g. `OtoShelf-v0.1.0-win-x64.zip`): a single-file build that includes the .NET runtime, so it runs without any additional installation.
  - Framework-dependent (e.g. `OtoShelf-v0.1.0-win-x64-framework-dependent.zip`): `OtoShelf.exe` plus its DLLs. It requires the [.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0); download the Windows x64 build of ".NET Desktop Runtime 8.x" from that page and install it first.
  - If you are not sure which to choose, pick the self-contained ZIP, which needs no additional installation. If the .NET 8 Desktop Runtime is already installed, the smaller framework-dependent ZIP will also run.
- Requirements: Windows 10 / 11 (64-bit)
- FLAC loading requires FLAC decoding support in Windows Media Foundation. On Windows N editions, the Media Feature Pack is required.
- The executable is not code-signed, so Windows SmartScreen may show a warning on first launch. Select "More info" and then "Run anyway" to start the app.

## Features

- **Audio Cut**: A multi-row wrapped waveform timeline with overlap bands, multi-lane display for overlapping phonemes, boundary guides, and a playback cursor. Select a range by dragging, fine-tune its edges, and register it as a phoneme with `Shift` or `Ctrl+Enter`. Lyrics are parsed into Japanese morae (including palatalized sounds, っ, ん, long vowels, and breaths). English words in lyrics are converted to katakana readings (built-in dictionary plus rules) and become morae with consonants and vowels, so candidate ranking and assignment work the same as for Japanese lyrics; per-word readings can be overridden from the "英語の読み" button in Lyric Table. One English syllable may become several morae, so fitting it to a single note assumes shortening the phonemes in the DAW. Each phoneme stores its pronunciation, kind (V / CV / VC / VCV / Other), surrounding sounds, pitch, cue position, use count, memo, and favorite flag. Pitch is estimated automatically when left empty.
- **Lyric Table**: A table of registered phonemes with two-stage search (file name, vowel, consonant, previous vowel, next consonant, phonetic attributes, and free text with `||` OR search across romaji and kana variants). Phonetic badges mark voiced, voiceless, devoiced, nasal allophones, and breaths. Favorites, use counts, and memos can be edited in the table. The "current mora candidates" function ranks phonemes for the current lyric mora using pronunciation match, kind, surrounding sounds, the allophone of ん, favorites, and use counts, and assigns the selected candidate to the mora. A per-mora target pitch (MIDI note number) can be set so that candidates whose pitch is closer to the target rank higher, with the signed cent difference shown in the ranking reason.
- **Audio List (material browser)**: Register material folders and list the audio files in them as materials, with a subfolder tree, change monitoring with automatic rescans, and cross-search over material metadata and phonemes (space = AND, `||` = OR, `-term` = exclusion). Includes audition with auto-play, loop, and continuous playback, a waveform with an F0 pitch curve and seek, favorites, tags and memos with bulk editing, manual relinking of missing sources (automatic relinking when exactly one candidate matches, with the candidate count shown otherwise), and drag-and-drop of whole source files to a DAW (separate from cut-WAV drag-and-drop).
- **Common**: Projects are saved in OtoShelf's own JSON format, with a `.bak` backup of the previous save. Undo/redo covers phonemes, lyrics, assignments, and material favorites, tags, and memos (up to 30 steps). Selecting a phoneme generates a cut WAV (16-bit PCM, 100 ms margin by default) asynchronously. Drag the `.wav` icon in the left navigation to a DAW to hand over the cut WAV; each successful drop increments the use count. A character analysis dialog shows pitch distribution (MIDI cents and semitones with a KDE curve) and syllable-length distribution with note-value coverage per BPM, for checking a character's vocal range and how syllable lengths fit a target BPM. Another project can be opened read-only in the same dialog to compare pitch distribution and syllable lengths.
- **Phoneme-DB JSON compatibility**: OtoShelf's native project format is its own JSON. It can also import phoneme-DB-format JSON files read-only (lyrics and phoneme assignments per audio file, times in milliseconds, source file unchanged) and export the current project in that format under a different name. The phoneme DB is a phoneme cutting and management tool whose project files are JSON and whose work screens are Audio Cut and Word List. OtoShelf is a reimplementation that respects its screens and operability, implemented independently with no affiliation.

Supported audio: 8/16/24-bit PCM WAV and FLAC, mono or stereo. Pitch estimation is an auxiliary value. Audio is handed over to a DAW by drag-and-drop and WAV export; there is no DAW-specific integration. Moved files are relinked automatically only when exactly one candidate matches inside the registered folders; otherwise missing sources are relinked manually.

Data handling: audio files stay in the user's folders; OtoShelf never moves, deletes, or overwrites them. Information about missing sources and their phonemes is never deleted automatically. Automatic relinking happens only with a single matching candidate; multiple candidates wait for an explicit user choice. Project saves write to a temporary file and replace the target, keeping the previous save as `.bak`. Cut WAV files are generated as temporary files and then replaced, never overwriting the source audio. A failed folder scan does not delete registered materials or user data.

Settings are stored in `%LOCALAPPDATA%\OtoShelf\settings.json`. Cut WAV files go to `%LOCALAPPDATA%\OtoShelf\waves` by default and can be redirected in the settings. Logs are written to `%LOCALAPPDATA%\OtoShelf\logs\`.

## Build

Building requires the .NET 8 SDK.

```powershell
dotnet build .\OtoShelf.csproj
dotnet test .\tests\OtoShelf.Tests\OtoShelf.Tests.csproj --configuration Release
```

## License

OtoShelf is distributed under the MIT License. See [LICENSE](LICENSE) (Copyright (c) 2026 🈂️行). Copyright notices and licenses for bundled third-party software (NAudio, .NET Runtime) are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

OtoShelf is an independent implementation. It does not include source code or executables from existing software, and it is not affiliated with any existing product.
