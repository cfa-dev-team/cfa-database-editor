# CFA Database Editor

Desktop application for editing the [CFA (Cardfight!! Area)](https://github.com/uniquekid/cfa-texts) card database. Built with Avalonia UI and .NET 8.

**Version 1.3.0 beta** | Developed by Sieg, 2026

## Features

- **Card Editor** - Edit all card properties (name, text, grade, power, shield, nation, clan, triggers, persona ride, token generators, search effects, arms, legality, and 50+ more fields)
- **Card List** - Browse all 15,000+ cards with search (by name, text, or ID) and filtering (by nation, clan, grade, or absence of nation/clan). Scroll-to-top/bottom buttons for quick navigation
- **Custom Clans & Nations** - Full support for CFA's custom factions system. Create and manage custom clans/nations via a visual dialog, add cards to them with smart ID allocation (configurable start ID, max 31999), and edit custom card IDs. Reads and writes `Custom Overrides.txt` automatically
- **Duplicate Name Detection** - Warns when a card name is already used by another card (CFA engine limitation) with a one-click fix that appends trailing spaces
- **Image Management** - View card images, replace/add images with automatic resizing to 300px (CardSprite) JPEG. `CardSpriteMini2` thumbnails are not written: the Autoupdater derives them from the CardSprite originals on the client
- **In-Game Text Preview** - Live preview of card text rendered with the CFA client's icon and formatting pipeline, with correctly sized in-text sprites
- **Auto-preformat** - One-click button to convert wiki/official card text formatting into CFA-compatible syntax (bracket cleanup, circle bullets, ability keywords, zone abbreviations, etc.)
- **Git Integration** - Built-in fetch, pull, push, commit, and branch checkout. Branch name and dirty state shown in the status bar
- **Recent Folders** - Quickly reopen previously loaded databases from the File menu
- **EN Database Sync** - Scrape official English card data from en.cf-vanguard.com, match to CFA cards by artwork similarity (perceptual hashing), and update names/images
- **JP Card Archive** - Scrape card images from the JP "Today's Card" archive and bulk-import them as new cards with nation/clan assignment
- **MD5 Checksums** - Automatic regeneration of `CardSprite.md5sums` on save (custom card images are excluded)
- **Deploy to Local CFA** - One-click deploy of the loaded database to a local CFA install. Copies the `Text/` folder, copies new sprites, and optionally updates older sprites based on file timestamps. Includes a "Launch CFA" prompt after deploy
- **Unicode Support** - Built-in files are read and written as UTF-8 (no BOM). Custom faction files support both UTF-8 and Windows-1251, controlled by the `global.CustomFactionUTF8` flag in `Custom Overrides.txt` and switchable from **Tools > Custom Factions Use Unicode (UTF-8)**
- **Windows-1251 Charset Validation** - The in-game font only covers the Windows-1251 repertoire, so encoding issue warnings and automatic apostrophe sanitization on save remain in place regardless of file encoding

## Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) or later
- macOS or Windows

## Setup

```bash
# Clone the repository (if not already done)
git clone https://github.com/uniquekid/cfa-texts.git
cd cfa-texts

# Navigate to the editor project
cd CfaDatabaseEditor

# Restore NuGet packages
dotnet restore

# Build
dotnet build

# Run
dotnet run --project CfaDatabaseEditor
```

### Publishing

```bash
# Windows (x64) — produces a single .exe
dotnet publish CfaDatabaseEditor/CfaDatabaseEditor.csproj -c Release -r win-x64

# macOS — produces a .app bundle (auto-detects arm64/x64)
./publish-macos.sh

# macOS — specify architecture explicitly
./publish-macos.sh arm64
./publish-macos.sh x64
```

Output is in `CfaDatabaseEditor/bin/Release/net8.0/<rid>/publish/`.

## Usage

### Loading the Database

Click `File` -> `Open Database...` (Ctrl+O) to open the folder containing CFA database. Previously opened folders appear under `File` -> `Recent Folders` for quick access.

### Editing Cards

1. Use the **search box** or **nation/clan filters** in the left panel to find a card
2. Click a card to select it - its properties appear in the center panel and image on the right
3. Edit any field - changes are tracked per-file
4. Click **Save All** (or Ctrl+S) to write all modified files

### Adding New Cards

Use **Card > New Card** in the menu and select the target file. The editor will auto-assign the next CardStat number and update `global.AllCard` in NoUse.txt. Custom faction targets also appear in this menu when custom factions are defined.

### Custom Clans & Nations

Open **Tools > Custom Factions...** to manage custom clans and nations. The editor reads and writes `Custom Overrides.txt` in the `Text/` folder.

- **Adding factions** — When adding the first custom faction, you'll be prompted for a starting card ID (default 25000). New cards are assigned IDs from this value up to 31999.
- **Faction types** — Custom nations use their ID in the `DCards` field; custom clans use their ID in `CardInClan`. Use faction IDs 100+ to avoid conflicts with built-in factions.
- **Editable card IDs** — Custom cards have editable Card IDs in the editor (validated for uniqueness).
- **File names** — Each faction maps to a `.txt` file in the `Text/` folder. Subfolder paths are supported (e.g. `MyFolder/Custom Clan.txt`).

On save, the editor writes faction definitions, `global.MaxCustomFaction`, `global.CustomCardStartId`, `global.AllCard`, and `global.CustomFactionUTF8` to `Custom Overrides.txt`. Other lines in the file are preserved.

### Custom Faction Encoding

Built-in `Text/*.txt` files are always UTF-8. Custom faction files are **Windows-1251 by default** — the CFA engine reads them per `global.CustomFactionUTF8` in `Custom Overrides.txt` (see `factions_custom_load.gml`), and an absent flag evaluates to `0` because the project has `zero_uninitialized_vars=1`.

Toggle **Tools > Custom Factions Use Unicode (UTF-8)** to switch between them. The flag is written to `Custom Overrides.txt` immediately (creating the file if needed), and the database is reloaded afterwards, so the toggle is unavailable while there are unsaved edits.

- **Switching ON** — Files that already decode as valid UTF-8 (including pure ASCII, which is identical in both encodings) are left untouched. If any file is still Windows-1251, you are prompted before it is converted. Declining leaves everything as it was.
- **Switching OFF** — All custom faction files *and* `Custom Overrides.txt` are scanned first. If any of them contain a character Windows-1251 cannot represent, the switch is refused with *"Cannot convert to Windows-1251 encoding, defaulting back to Unicode"* and the offending files and characters are listed. Otherwise the faction files are converted and the flag is set to `false`.

`Custom Overrides.txt` is scanned but **never re-encoded**: `TextLoad.gml` reads it with `file_read_utf8()` unconditionally, so it stays UTF-8 in both modes. New custom factions created from scratch default to UTF-8.

### Line Endings

Every file the editor writes — card files, `NoUse.txt`, `Custom Overrides.txt` and `CardSprite.md5sums` — is terminated with **CRLF** on all platforms, matching cfa-texts' `*.txt text eol=crlf` rule. This is enforced explicitly rather than via `Environment.NewLine`, which would produce LF when the editor runs on macOS or Linux.

### EN Database Sync

1. Open **Tools > EN Database Sync**
2. Paste a URL like `https://en.cf-vanguard.com/cardlist/cardsearch/?expansion=248`
3. Click **Scrape** - the tool downloads card images and names from all pages
4. Cards are matched to CFA entries by artwork similarity (perceptual hash)
5. Review matches, edit names if needed (encoding issues are highlighted in red)
6. **Approve** entries individually or in bulk, then click **Apply Approved**
7. **Save All** in the main window to persist changes

### Replacing Card Images

Select a card, then click **Replace Image** in the right panel. The image is automatically resized to both 300px and 75px variants.

### Deploy to Local CFA

The **Deploy** menu pushes the loaded database to a local CFA install:

- **Deploy** — copies `Text/`, then copies any sprites missing at the destination. If "Update Old Sprites" is enabled, sprites whose source is newer than the destination are also copied (mtime comparison, like `xcopy /d`). Prompts for `Vanguard.exe` on first use and remembers its folder.
- **Choose Local CFA...** — pick (or re-pick) `Vanguard.exe` to set the deploy target.
- **Update Old Sprites** — checkbox (on by default, persisted to `config.json`). When off, only brand-new sprites are deployed.

After a successful deploy, a popup offers to launch CFA.

### Keyboard Shortcuts

| Shortcut | Action |
|----------|--------|
| Ctrl+O | Open database folder |
| Ctrl+S | Save all modified files |
| Ctrl+D | Duplicate selected card |
| Ctrl+R | Reload database from disk |
| Ctrl+F | Focus search box |

### Git Integration

The **Git** menu appears automatically when the loaded database folder is a git repository. It provides:

- **Fetch / Pull / Push** - Standard remote operations
- **Commit** - Stage and commit changes with a message dialog
- **Checkout Branch** - Switch branches (reloads the database automatically)
- **Refresh Status** - Update the branch/dirty indicator in the status bar

The current branch name and sync status are shown in the bottom-right status bar. Click it to open the branch checkout dialog.

## Project Structure

```
CfaDatabaseEditor/
  CfaDatabaseEditor/
    Models/          Card data model, clan/nation registry, custom overrides data
    Services/        GML parser/writer, database service, image matching,
                     web scraper, text preprocessor, card text renderer,
                     git operations, app config (config.json)
    ViewModels/      MVVM view models for main window, EN sync, JP archive
    Views/           Avalonia XAML views (main window, EN sync, JP archive,
                     custom factions dialog, git commit/branch dialogs)
    Controls/        Custom card text preview control
    Converters/      Value converters for UI bindings
    Helpers/         MD5 checksum generator
    Assets/Icons/    67 icon sprites extracted from the CFA client
```

## Dependencies

| Package | Purpose |
|---------|---------|
| Avalonia 11 | UI framework |
| Avalonia.Controls.DataGrid | DataGrid for EN sync tool |
| CommunityToolkit.Mvvm | MVVM source generators |
| AngleSharp | HTML parsing for web scraper |
| SkiaSharp | Image processing and text rendering |
| System.Text.Encoding.CodePages | Windows-1251 encoding support |

## Known Issues

- **Text preview** is an approximation of the CFA client rendering - actual result similarity might vary
