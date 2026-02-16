# WindowsillNotes

WindowsillNotes is a WindowSill extension that provides a single custom notes view with:

- Local SQLite persistence in the plugin data folder
- Markdown editing
- Full-text search (SQLite FTS5)
- Infinite scrolling through note history
- Delete note support
- Keyboard shortcuts (`Ctrl+N`, `Ctrl+F`, `Ctrl+S`, `Delete` on selected note)
- Configurable page size and autosave delay via extension settings

## Main implementation files

- `NotesSill.cs` — extension entry point (`ISillActivatedByDefault` + `ISillSingleView`)
- `UI/NotesView.cs` — search, list, editor, autosave, infinite-load UI behavior
- `Data/NotesRepository.cs` — schema creation, CRUD, FTS search, keyset pagination

## Build and debug

1. Open the project in Visual Studio.
2. Ensure WindowSill is installed on your machine.
3. Press `F5` to run/debug the extension in WindowSill.

CLI `dotnet build` may require additional Windows App SDK/Visual Studio build components on some machines.

## One-click permanent install

From the project folder, run:

`./build-and-install.ps1`

Optional flags:

- `-Configuration Debug|Release` (default: `Debug`)
- `-SkipLaunch` (installs without starting WindowSill)

The script builds x64, creates a `.nupkg`, installs it into WindowSill's permanent plugins folder, and clears `EXTRAPLUGIN` so startup uses the permanent install.

## Documentation

- https://getwindowsill.app/doc/articles/introduction.html
- https://getwindowsill.app/doc/api/WindowSill.API.html
