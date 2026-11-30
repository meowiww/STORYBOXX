# STORYBOX — Project Status

**Last verified:** 2026-11-25  
**Verified by:** direct file inspection + Debug build  
**Project root:** `C:\Users\Maibenben\Desktop\AishaProject\STORYBOX`  
**Current state:** builds successfully; documentation-only handoff. No application code was changed while producing this file.

> This document describes what is actually present in the repository, not what was planned in chat. Sections distinguish verified implemented behavior from gaps and unverified areas.

---

## 1. Goal

Turn the existing STORYBOX desktop application into a polished, fully functional local-first library for **books, films, and series** with:

- real local accounts and per-user data isolation;
- complete Russian/English localization with live language switching;
- real catalog metadata and artwork from legal public sources;
- embedded real video playback (LibVLCSharp) and a real EPUB/TXT reader;
- persistent library, favorites, bookmarks, history, progress, notes, and reviews;
- a Windows build suitable for publishing.

The product must never fabricate reviews, ratings, covers, or streaming availability. Missing sources and offline/API failures must be shown honestly.

---

## 2. Stack and technical constraints

| Area | Technology / version |
|---|---|
| Runtime | .NET 10 (`net10.0`) |
| SDK | 10.0.404 (pinned by `global.json`, `rollForward: latestFeature`) |
| UI | Avalonia 11.3.23 (Fluent theme) |
| MVVM | CommunityToolkit.Mvvm 8.4.2 |
| Database | SQLite via Microsoft.EntityFrameworkCore.Sqlite 10.0.15 |
| EF tooling | Microsoft.EntityFrameworkCore.Design 10.0.15 |
| DI | Microsoft.Extensions.DependencyInjection 10.0.15 |
| Video | LibVLCSharp.Avalonia 3.10.2 + VideoLAN.LibVLC.Windows 3.0.24 |
| EPUB | VersOne.Epub 3.3.6 |
| Images / covers | SkiaSharp 2.88.9 |
| Windows secret protection (legacy TMDB path) | System.Security.Cryptography.ProtectedData 10.0.0 |

**Hard constraints**

- No Java, Python, or PHP.
- No architecture rewrite and no page recreation.
- Keep the existing palette: ivory `#F5F0E8`, cream `#EAE1D5`, coffee `#382C25`, muted brown `#88786B`, bronze `#A1815D`, graphite `#292522`. No purple, neon, acid colors, heavy gradients, or heavy shadows.
- Keep the existing sidebar order and page set. The Reviews tab must **not** return to the sidebar.
- RU is the default language; EN must remain fully switchable at runtime.
- Do not delete or overwrite user data in `Data/`.

---

## 3. What is implemented (verified)

### 3.1 Application shell and navigation

- `MainWindow` with sidebar navigation in this order:
  `Home`, `Books`, `Movies`, `Series`, `My Library`, `Bookmarks`, `History`, `Profile`, `Settings`.
- `PageKey` contains only: `Home`, `Books`, `Movies`, `Series`, `Library`, `Bookmarks`, `History`, `Profile`, `Settings`, `Search`.
- No `Reviews` page key, factory branch, sidebar item, or icon remains.
- Global search field exists in the **shell header** and opens a search preview/results overlay. It is visible on every page (see deviation in §4).
- Online/offline indicator, profile menu, toast notifications, and keyboard search handling are present.
- The shell chrome, sidebar labels, and page titles are localized.

### 3.2 Authentication and accounts

- `AuthWindow` with Welcome, Sign In, and Create Account modes.
- Real local accounts stored in SQLite (`Accounts` table).
- Password hashing: PBKDF2-SHA256, 210,000 iterations, 16-byte salt, 32-byte hash.
- Registration signs the user in immediately by writing a session.
- Session persists in `Data/session.json`; the app restores it on launch and stays signed in until explicit sign-out.
- Sign out and change password are implemented (`DialogService.ChangePasswordAsync`).
- Validation and localized auth strings are present.
- The first account created adopts pre-account data with `Id = 1`.
- Per-user isolation is implemented through EF Core query filters on `OwnerId` for library, favorites, progress, bookmarks, notes, reviews, history, profile, and settings.

### 3.3 Home

- Greeting uses the profile name and a time-of-day greeting.
- Sections present:
  - Popular books / films / series;
  - New books / films / series;
  - Recommendations (books and films);
  - fresh-profile empty-state card.
- “See all” buttons navigate to the relevant section.
- “Load more” buttons are present and functional (they increase the requested count and reload).
- No Continue Reading / Continue Watching blocks on Home.
- No filters, high-ratings section, or genre-picks section yet (see §4).

### 3.4 Books

- Local book catalog with covers, metadata, rating, genres, and descriptions.
- Search by title/author (and filter model supports more).
- Sort options: Popularity, Rating, Title A–Z, Title Z–A, Newest, Oldest.
- Filters: genre chips, minimum rating, year from/to, language, clear/reset.
- Open Library online search and import:
  - metadata from Open Library;
  - real covers when available;
  - honest fallback generated cover when no cover exists;
  - description fallback explicitly says Open Library has no description.
- Import of user-owned EPUB and TXT files through `BookImportService` (size/type validation, safe copy into `Data/Books`, duplicate handling).
- Book details page with cover, metadata, description, library status, favorite, read action, bookmarks, notes, and the user’s own review.
- Reader supports TXT and EPUB, table of contents, in-book search, notes, bookmarks, reading position, font size, line height, text width, and Light/Sepia/Night themes.
- No pagination on the Books catalog; all matching cards are loaded.

### 3.5 Movies

- Local film catalog with posters, metadata, description, rating, genres, runtime, country, language, and cast/director where available.
- Search, sort (Popularity, Rating, Release Date, Title A–Z, Title Z–A), and filters (genre, minimum rating, year range, language, clear/reset).
- Movie details page with poster, metadata, description, progress, play, attach local video, library status, favorite, bookmarks, own review, and related titles.
- Local video attachment copies/validates a user-owned file into `Data/Videos`.
- TMDB discovery panel exists, but is gated by a TMDB key (see §4 and §6).

### 3.6 Series

- Series section and `SeriesPageViewModel` exist.
- TVMaze search is implemented.
- Importing a series stores the parent series (`IsSeries = true`) with poster, overview, year, genres, rating, popularity, status, network, and source URL.
- Series share the movie details page.
- Episode fetching exists in `ITvMazeService.GetEpisodesAsync`, but is **not called during series import**.
- Imported series therefore have zero episodes; the details page can show `HasNoEpisodes`.
- No seasons/episodes UI exists in `MovieDetailsPage.axaml`.

### 3.7 My Library

- Real persisted statuses via `LibraryRepository`.
- Category chips: All, Reading, Completed books, Want to read, Watching, Completed movies, Watching series, Favorites.
- Books, films, and series counts.
- Search, status editing, open, and remove.
- Favorites from books, films, and series are included.
- Notes tab and notes list are still present (conflicts with the latest brief — see §4).
- No separate `Books` / `Films` / `Series` category chips and no `Want to watch` chip; the current categories are status-oriented.

### 3.8 Bookmarks

- Bookmarks for books (reading position) and films/series (video timestamp).
- Categories/filter currently: All, Books, Films. Series bookmarks are included under Films.
- Per-page search.
- Open action returns to the saved book position or video timestamp.
- Delete action with confirmation/toast.
- Series bookmark rows are recognized (`ContentType.Series`).

### 3.9 History

- Reading and watching history persisted in SQLite.
- Period filter and All/Books/Films kind filter; series history is grouped under Films.
- Continue Reading / Continue Watching actions reopen the reader/player.
- Clear-history action with confirmation.
- History is not duplicated on Home, Books, or Movies.

### 3.10 Profile

- Real account name, email, registration date, and member-since text.
- Real statistics from library/progress data.
- Avatar upload/remove and name editing.
- Change password and sign-out actions.
- Elegant empty state for activity.
- Most XAML strings are localized; several ViewModel strings and dialogs remain hardcoded English (see §4).

### 3.11 Settings

- Sections present in the UI:
  - General;
  - Appearance;
  - Reading;
  - Language;
  - Playback;
  - Account & Security;
  - Reviews (own reviews management);
  - Storage;
  - About footer.
- Real persisted controls for theme, reader theme, font size, line height, text width, default volume, auto-resume, remember position, and language.
- Change password and sign out.
- Own-review list with edit/open and delete.
- Storage sizes, open data folder, compact database, clear history, clear all activity, reset settings.
- No TMDB key field is exposed in Settings.
- Backup service and backup-related ViewModel code exist, but **no backup controls are visible** in `SettingsPage.axaml`; the backup section was removed/never re-added.
- There is no distinct Privacy section; “Account & Security” and the About footer cover part of that requirement.

### 3.12 Reviews (own reviews)

- One review per user per item enforced by a unique index on `(OwnerId, ContentType, ContentId)`.
- 1–5 stars and text.
- Create/update/delete persisted in SQLite.
- Book details and movie details show the user’s own review at the bottom of the page.
- Settings shows the user’s reviews with open/delete.
- No external review aggregation (TMDB / Google Books / Open Library) and no separate “External vs STORYBOX Community” UI.

### 3.13 Playback and reader engines

- Real LibVLCSharp `VideoView` + `MediaPlayer` playback, not a fake player.
- Play/pause, seek, skip ±10 s, timeline, volume, mute, fullscreen, current time/duration.
- Resume position and progress persistence.
- Missing/corrupt/unsupported file errors are surfaced.
- Bookmark creation at the exact playback moment; bookmarks reopen at that moment.
- Video fills the available area.
- Controls are always visible; they do **not** auto-hide.
- No subtitle-track or audio-track selection UI.
- Reader supports chapters/TOC, search, notes, bookmarks, position, font size, line height, text width, and Light/Sepia/Night themes.

### 3.14 Demo catalog and assets

- 8 public-domain Gutenberg texts in `Assets/DemoBooks`:
  Alice in Wonderland, Pride and Prejudice, Frankenstein, The Time Machine, Sherlock Holmes, Dracula, The Great Gatsby, The Art of War.
- 12 films seeded in `SeedCatalog` (Nosferatu, Metropolis, The General, Sherlock Jr., The Kid, The Cabinet of Dr. Caligari, Night of the Living Dead, His Girl Friday, Charade, The Little Shop of Horrors, A Trip to the Moon, and Big Buck Bunny).
- Generated original typographic covers/posters in the STORYBOX palette; no commercial cover art is copied.
- Big Buck Bunny 10-second demo clip (CC BY 3.0) copied for the demo film.
- Demo items are labelled; no user activity, reviews, bookmarks, or history are seeded.
- No series or episodes are seeded.

### 3.15 Localization infrastructure

- `LocalizationService` contains **783 RU/EN key pairs**.
- RU is the default (`_language = "Russian"`).
- Live switching through `SetLanguage` + `LanguageChanged`.
- `{loc:Tr key}` markup extension binds to the live dictionary.
- `PageViewModel` implements `ILocaleAware`; `NotifyLocaleChanged()` refreshes `Title` and calls `OnLocaleChanged()`.
- `MainWindowViewModel` notifies the active page when the language changes.

---

## 4. What is unfinished / missing

### 4.1 Highest-priority functional gaps

1. **Movie details page is not localized and has no seasons/episodes UI.**
   - `MovieDetailsPage.axaml` is hardcoded English (Back, FILM, View source, progress, Attach video, Add to My Library, bookmarks, review, related, etc.).
   - No seasons list, episode list, or episode selection UI.
   - `MovieDetailsPageViewModel` already loads local episodes into `Episodes`, but the XAML never displays them.
   - Several ViewModel strings remain English (“Start”, bookmark errors, etc.).

2. **Series import does not fetch episodes.**
   - `SeriesPageViewModel.FetchAndStoreSeriesAsync` saves only the parent series.
   - `ITvMazeService.GetEpisodesAsync` exists but is unused.
   - Imported series have no episodes/seasons; details shows an empty state.

3. **Home is missing required discovery controls.**
   - No filters.
   - No high-ratings section.
   - No genre-picks section.
   - “Load more” exists and works, so the earlier “dead Load More” issue is not present.
   - Continue Reading/Watching are correctly absent from Home.

4. **Global search placement does not match the brief.**
   - The global search field is in the shell header and appears on every page.
   - The brief requires global search only on Home, wide and centered, with per-page search on Books/Movies/Series/Library/Bookmarks/History.
   - Per-page search fields do exist on those pages, so the current result is duplicated global search rather than the requested layout.

5. **TMDB key UX is inconsistent and violates the “users must not enter keys” requirement.**
   - `MoviesPage.axaml` still shows “TMDB key connected / not configured” and “Add your TMDB API key in Settings”.
   - `SettingsPage.axaml` has no TMDB key field, so the message points to a control that does not exist.
   - `TmdbService` still contains legacy user-key save/read/DPAPI methods.
   - No key is bundled, and the app remains honest about unavailable TMDB data.

6. **No external reviews.**
   - No Google Books service, no TMDB reviews, no Open Library reviews.
   - Product pages show only the user’s private review.
   - No “External reviews” vs “STORYBOX Community” separation.
   - No external review fetching/error states.

7. **Bookmarks and History do not have a separate Series category.**
   - Both expose All / Books / Films only.
   - Series records are folded into Films.
   - This is the main remaining gap in the Bookmarks/History feature area.

8. **Catalog pagination is missing.**
   - Books, Movies, and Series load all matching cards.
   - The brief requires substantial, paginated catalogs with retry/offline states.

9. **Series metadata fallbacks can be misleading.**
   - Imported series use `Director = "Unknown director"`, `Language = "English"` when TVMaze does not supply it, and `Genre = "Drama"` when no genre exists.
   - These are fallback values, not verified metadata.

10. **Internet Archive is not integrated, and Gutenberg is not a live catalog.**
    - Online book discovery uses Open Library only.
    - Project Gutenberg is represented by the 8 bundled demo texts, not by a live Gutenberg search/import service.
    - The brief mentions Open Library / Internet Archive / Project Gutenberg; only Open Library is wired as an online source.

### 4.2 Localization gaps

Verified hardcoded-English counts in XAML (rough scan of literal `Text`/`Content`/`Watermark` starting with a capital letter):

| View | Hardcoded strings |
|---|---:|
| `ReaderPage.axaml` | 24 |
| `MovieDetailsPage.axaml` | 20 |
| `PlayerPage.axaml` | 6 |
| `MoviesPage.axaml` | 3 |
| `BooksPage.axaml` | 3 |
| `SeriesPage.axaml` | 2 |
| `PlaceholderPage.axaml` | 2 |
| `BookDetailsPage.axaml` | 1 (“STORYBOX CLASSICS” label) |

ViewModel/service hardcoded English remains in:

- `ProfilePageViewModel` — title, “Member since”, load error, edit-name dialog, avatar validation, remove/sign-out dialogs, “Password changed”.
- `SettingsPageViewModel` — account-created line, load error, “Saving…”, latest-backup line, backup count/created text.
- `DialogService` — about 35 English literals (password dialog, prompts, confirmations).
- `PlayerPageViewModel` — playback errors, bookmark title/errors, some toasts.
- `ReaderPageViewModel` — likely some status/error strings (not exhaustively counted).
- `MovieDetailsPageViewModel` — some bookmark/source/error strings.

### 4.3 Library conflicts with the latest brief

- Latest brief: remove the Library **Notes** tab and the separate notes block.
- Current code still has:
  - a “Shelf / Notes” toggle;
  - a notes count card;
  - `ShowNotesOnly`;
  - a notes list with open/delete.
- Do not remove this until the user explicitly confirms the latest brief overrides the earlier requirement.

### 4.4 Other incomplete or unverified areas

- **No tests.** `tests/` exists but contains zero files/projects.
- **No publish output.** `Publish/` exists but contains zero files.
- **No release build verification.** Only Debug build was verified.
- **No end-to-end runtime smoke test after the latest edits.** The last log entries are from 2026-11-23; the current binary is from 2026-11-25.
- **Historical runtime error in the log (2026-11-22):** `SearchPageViewModel` had no suitable constructor when `CreateSearch` was called. The current `SearchPageViewModel` constructor does accept `string? query` first and `PageFactory.CreateSearch` passes it, so the code appears fixed, but it has not been re-tested at runtime.
- **Avatar refresh fix:** the avatar upload path exists, but the “avatar does not refresh” issue was not re-verified end-to-end in this pass.
- **Backup UI:** `IBackupService` and backup commands exist, but no visible Settings controls. Treat backup/restore as not exposed.
- **Reader persistence:** reading position is wired through progress/history repositories, but not re-tested end-to-end in this pass.
- **Settings “Privacy” section** is not present as a distinct section.
- **Settings “About”** is only a footer row, not a full section.
- **Player controls auto-hide** is not implemented.
- **Player subtitle/audio track selection** is not implemented.
- **Movie/Series country filter** is not present (Movies has genre/rating/year/language; Series has genre/rating/year/language).

---

## 5. Current task and exact stopping point

**Current task:** stop development and produce an accurate project-state handoff.

**What was done in this task:**

- Inspected the actual project structure, packages, pages, ViewModels, services, repositories, DbContext, migrations, localization, assets, build output, and data folder.
- Ran a Debug build to confirm the current compile state.
- Created this `PROJECT_STATUS.md`.

**What was not done:**

- No source file was edited.
- No page was rewritten.
- No file or user data was deleted.
- No feature was marked complete without inspection.

**Exact stopping point:** the codebase is at the last green Debug build, and this document is the only new artifact. Stop here and wait for the next instruction.

---

## 6. Known errors, limitations, and environment notes

### Build

- Last verified Debug build: **success**, **0 warnings**, **0 errors**.
- Output: `src/StoryBox.App/bin/Debug/net10.0/STORYBOX.dll`.
- `libvlc` native folders are present in the Debug output (`win-x64`, `win-x86`, `win-arm64`); `libvlc.dll` exists for `win-x64`.

### Runtime log

- Log file: `src/StoryBox.App/bin/Debug/net10.0/Data/Logs/storybox.log`.
- Last log write: 2026-11-23 21:36 (reader page counts).
- The only error entries found are the historical 2026-11-22 `SearchPageViewModel` constructor failures. The current constructor signature matches the factory call, but runtime behavior was not re-tested.
- Do not treat the old log as proof of a current failure.

### Network / external services observed

| Service | Observed state |
|---|---|
| Google | 200 OK |
| Open Library | 200 OK |
| Google Books | 429 rate-limited (and no integration exists) |
| TVMaze | timed out during verification |
| TMDB | unreachable during verification |

Because external services are unreliable, the UI must continue to show honest offline/API error states. Do not replace failures with fabricated data.

### Data folder and user data

Current Debug data folder: `src/StoryBox.App/bin/Debug/net10.0/Data/`

Contains:

- `storybox.db` (about 233 KB);
- `session.json` (15 bytes);
- `Covers/` with 20 generated cover files;
- `Books/` with the 8 demo TXT files;
- `Avatars/`, `Backups/`, `Logs/`, `Temp/`, `Videos/`.

**Do not delete this folder.** It is real local user/session state.

Data root resolution order (`AppPaths`):

1. `STORYBOX_DATA_DIR` environment variable, if set;
2. `AppContext.BaseDirectory/Data`, if writable;
3. `%LOCALAPPDATA%/STORYBOX`, as fallback.

### Source control

- The workspace is not a git repository.
- `git` is not available in `PATH` on this machine.
- All changes are uncommitted and exist only on disk.

### Tooling

- `tools/IconGen` is a small icon-generation utility project; it is not part of the main app build.
- `Publish/` is empty.
- `tests/` is empty.

---

## 7. Architecture and key file relationships

### Startup flow

```
Program.cs
  └─ App.axaml.cs
       ├─ builds AppPaths and DI container
       ├─ initializes SQLite schema + seed catalog
       ├─ restores session (AuthService)
       ├─ shows AuthWindow when signed out
       └─ shows MainWindow when signed in
            └─ MainWindowViewModel
                 ├─ sidebar PageKey navigation
                 ├─ global search / preview
                 ├─ toasts, online state, profile menu
                 └─ PageFactory
                      └─ creates page ViewModels
                           └─ App.axaml DataTemplates map VM → View
```

### Main projects and folders

```
STORYBOX/
├─ STORYBOX.sln?                    (not present; build targets the csproj directly)
├─ Directory.Build.props            nullable, implicit usings, latest C#
├─ global.json                      pins .NET SDK 10.0.404
├─ src/
│  └─ StoryBox.App/
│     ├─ STORYBOX.csproj            WinExe, net10.0, package versions
│     ├─ App.axaml / App.axaml.cs   DataTemplates + DI + startup/auth
│     ├─ Program.cs                 Avalonia entry point
│     ├─ app.manifest               Windows manifest
│     ├─ Assets/                    icons, fonts, demo books/video
│     ├─ Controls/                  shared controls
│     ├─ Data/                      DbContext, initializer, seed, migrations
│     ├─ Localization/              LocalizationService, TrExtension
│     ├─ Models/                    entities, filters, display records, enums
│     ├─ Repositories/              EF Core data access
│     ├─ Resources/                 palette, styles, icons
│     ├─ Services/                  auth, paths, catalogs, playback support, dialogs
│     ├─ ViewModels/
│     │  ├─ AuthViewModel.cs
│     │  ├─ MainWindowViewModel.cs
│     │  ├─ PageFactory.cs
│     │  ├─ PageKey.cs
│     │  ├─ LocalizedOption.cs
│     │  ├─ Pages/                  one VM per page
│     │  └─ Shared/                 card VMs, CardFactory, UserStateService
│     └─ Views/
│        ├─ AuthWindow.axaml
│        ├─ MainWindow.axaml
│        ├─ Controls/               BookCard, MovieCard, etc.
│        └─ Pages/                  one view per page
├─ tests/                           empty
├─ tools/IconGen/                   icon generator
└─ Publish/                         empty
```

### Key files

| File | Responsibility |
|---|---|
| `App.axaml.cs` | DI registrations, startup, schema init, auth/session flow |
| `ViewModels/MainWindowViewModel.cs` | Navigation, global search, shell state, locale propagation |
| `ViewModels/PageFactory.cs` | Creates section/reader/player/search page VMs |
| `ViewModels/PageKey.cs` | Page enum, sidebar order, localized labels |
| `ViewModels/Pages/PageViewModel.cs` | Base VM, `ILocaleAware`, error/busy helpers |
| `ViewModels/Pages/MovieDetailsPageViewModel.cs` | Film/series details, episodes collection, playback, library, bookmarks, own review |
| `Views/Pages/MovieDetailsPage.axaml` | Film/series details UI (still English, no episode list) |
| `ViewModels/Pages/SeriesPageViewModel.cs` | TVMaze search + parent-series import (no episode import) |
| `ViewModels/Pages/LibraryPageViewModel.cs` | Library categories, notes tab, statuses, favorites |
| `ViewModels/Pages/BookmarksPageViewModel.cs` | Book/film/series bookmarks (series under Films) |
| `ViewModels/Pages/HistoryPageViewModel.cs` | Reading/watching history (series under Films) |
| `ViewModels/Pages/PlayerPageViewModel.cs` | Real LibVLC playback, seek, volume, bookmarks, progress |
| `ViewModels/Pages/ReaderPageViewModel.cs` | TXT/EPUB reader, TOC, search, notes, bookmarks, themes |
| `Services/AppPaths.cs` | Data-root resolution and path safety |
| `Services/AuthService.cs` | PBKDF2 accounts, session persistence, password change |
| `Services/OpenLibraryService.cs` | Open Library search + metadata/cover import |
| `Services/TmdbService.cs` | TMDB client + legacy user-key/DPAPI storage (no UI) |
| `Services/TvMazeService.cs` | TVMaze search, series details, episode fetch, poster download |
| `Services/BookImportService.cs` | EPUB/TXT validation, copy, registration |
| `Services/BookContentService.cs` | TXT/EPUB parsing and page/chapter generation |
| `Services/CoverArtService.cs` | Original SkiaSharp covers/posters |
| `Services/BackupService.cs` | Backup + data-maintenance services |
| `Services/DialogService.cs` | Password/prompt/confirm dialogs (many English literals) |
| `Data/StoryBoxDbContext.cs` | 14 DbSets, ownership query filters, unique indexes |
| `Data/DatabaseInitializer.cs` | Migrations, demo seed, cover/text/video copy |
| `Data/SeedCatalog.cs` | 8 books + 12 films; no series/episodes |
| `Localization/LocalizationService.cs` | 783 RU/EN key pairs + live language state |
| `Localization/TrExtension.cs` | `{loc:Tr key}` binding |

### Data access

- Repositories use `IDbContextFactory<StoryBoxDbContext>`.
- All user-owned entities have `OwnerId`.
- EF Core global query filters restrict rows to `CurrentUserId`.
- `UserContext.Current` supplies the signed-in account ID.
- Unique indexes prevent duplicate library/favorite/progress/review rows per user and content.

---

## 8. Database and migrations

### DbContext

`src/StoryBox.App/Data/StoryBoxDbContext.cs`

DbSets:

- `Books`
- `Movies`
- `Accounts`
- `LibraryItems`
- `FavoriteItems`
- `ReadingProgress`
- `WatchingProgress`
- `Bookmarks`
- `Notes`
- `Reviews`
- `ReadingHistory`
- `WatchingHistory`
- `UserProfiles`
- `UserSettings`

Ownership filters are applied to all user-owned tables. `Reviews` has a unique index on `(OwnerId, ContentType, ContentId)`; library and favorites have analogous unique indexes.

### Migrations

`src/StoryBox.App/Data/Migrations/`

1. `20261120165048_InitialCreate`
2. `20261122125319_AccountsAndOwnership`
3. `20261122190925_SeriesContentColumns`
4. `StoryBoxDbContextModelSnapshot.cs`

Migration command:

```powershell
dotnet ef migrations add <Name> --project src/StoryBox.App/STORYBOX.csproj --output-dir Data\Migrations
```

### Seed behavior

- `DatabaseInitializer` applies migrations, then seeds only when the catalog is empty.
- Books receive generated covers and copied demo TXT files.
- Films receive generated posters; the Big Buck Bunny demo film receives the local demo MP4.
- No user-specific rows are seeded.

---

## 9. Build, run, and publish commands

### Build (verified)

```powershell
dotnet build src\StoryBox.App\STORYBOX.csproj -c Debug --nologo
```

### Run

```powershell
dotnet run --project src\StoryBox.App\STORYBOX.csproj
```

### Release build (not yet verified)

```powershell
dotnet build src\StoryBox.App\STORYBOX.csproj -c Release --nologo
```

### Publish (not yet performed; `Publish/` is empty)

A Windows publish still needs to be chosen and tested. Do not claim a publishable build until this succeeds, for example:

```powershell
dotnet publish src\StoryBox.App\STORYBOX.csproj -c Release -r win-x64 --self-contained false -o Publish\win-x64
```

Verify that `libvlc`, demo assets, fonts, and `app.manifest` are present in the published output before calling it release-ready.

### Stale process workaround

If the build fails with `MSB3021` / `MSB3026` because the app is running:

```powershell
Get-Process | Where-Object { $_.ProcessName -eq "STORYBOX" } | Stop-Process -Id $_.Id -Force
```

### Data-directory override

```powershell
$env:STORYBOX_DATA_DIR = "D:\STORYBOX-Data"
```

---

## 10. Last build result

**Command:**

```powershell
dotnet build src\StoryBox.App\STORYBOX.csproj -c Debug --nologo
```

**Result on 2026-11-25:**

- Build: **successful**
- Warnings: **0**
- Errors: **0**
- Output: `src/StoryBox.App/bin/Debug/net10.0/STORYBOX.dll`
- Elapsed: about 1.33 s

This is a compile result only. It does not prove runtime correctness of every page or external service.

---

## 11. Next priority (recommended order)

1. **Finish `MovieDetailsPage.axaml` localization** and add seasons/episodes UI:
   - season grouping;
   - episode list with title, number, runtime, still/poster if available;
   - selected episode state;
   - play selected episode;
   - localized labels, bookmarks, review, related, progress, errors.
2. **Wire TVMaze episode import** in `SeriesPageViewModel`:
   - call `GetEpisodesAsync` after saving the parent series;
   - create episode `Movie` rows with `SeriesId`, season, episode number, air date, runtime, overview, image;
   - avoid duplicates on re-import;
   - show honest empty/error state when TVMaze has no episodes.
3. **Fix Bookmarks/History Series category**:
   - add a distinct `Series` filter option;
   - keep book/film counts correct;
   - ensure series rows are not double-counted as films.
4. **Resolve the Home brief**:
   - add filters;
   - add high-ratings and genre-picks sections;
   - keep Continue Reading/Watching off Home;
   - decide whether to move global search to Home only or keep the shell search and document the deviation.
5. **Resolve TMDB key UX**:
   - remove user-facing key prompts, or add a supported developer-configured key/proxy path;
   - remove or quarantine legacy user-key methods;
   - keep honest unavailable states.
6. **Implement external reviews**:
   - TMDB reviews for films/series where permitted;
   - Google Books / Open Library reviews for books;
   - clearly separate External vs STORYBOX Community;
   - never fabricate reviews; show API/offline errors.
7. **Remove the Library Notes tab** only after explicit confirmation that the latest brief overrides the earlier notes requirement.
8. **Finish localization** for Reader, Player, Settings VM, Profile VM, DialogService, and remaining MovieDetails strings.
9. **Player polish**: controls auto-hide, subtitle/audio track selection, localized errors.
10. **Catalog pagination** for Books, Movies, Series; retry/offline states.
11. **Tests** and **release/publish verification**; then produce a publishable Windows build.

---

## 12. Requirements that must not be changed or removed

These are product constraints from the user and must survive any future refactor:

### Stack and architecture

- Keep C#/.NET 10, Avalonia 11.3.23, SQLite, EF Core 10, LibVLCSharp, CommunityToolkit.Mvvm, VersOne.Epub, SkiaSharp.
- Do not introduce Java, Python, or PHP.
- Do not recreate the project or rewrite pages from scratch.
- Do not change the existing architecture without a clear reason.

### Visual identity

- Palette: ivory `#F5F0E8`, cream `#EAE1D5`, coffee `#382C25`, muted brown `#88786B`, bronze `#A1815D`, graphite `#292522`.
- No purple, neon, acid colors.
- No excessive gradients or shadows.
- Keep the serif/sans pairing and restrained editorial feel.

### Navigation

- Sidebar: Home, Books, Movies, Series, My Library, Bookmarks, History, Profile, Settings.
- **Reviews must not return to the sidebar.**
- Own reviews stay in Settings.
- Product-page reviews stay at the bottom of product pages.

### Search

- Global search must not be duplicated.
- Per-page search must remain on Books, Movies, Series, Library, Bookmarks, History.
- The brief says global search belongs on Home only, wide, fixed-width, centered. Current shell-wide search is a known deviation; resolve deliberately, do not add a second global box.

### Home

- Greeting on the left, smaller, with the user’s full name.
- No date, tech labels, demo platter, stale blocks, or dead Load More.
- Mixed content.
- Sections: Popular books/films/series, New, High ratings, genre picks, Recommendations, Recently added.
- No Continue Reading/Watching on Home.
- One rating per item.
- Heart animation from soft to accent.
- Horizontal shelves with unobtrusive scrollbar.

### Books

- Real sources: Open Library / Internet Archive / Project Gutenberg.
- Real covers and metadata; no fake covers.
- Search title/author/ISBN.
- Filters genre/min rating/year/language/reset.
- Import EPUB/TXT.
- No duplicate search, duplicate ratings, or Continue Reading.

### Movies and Series

- TMDB/TVMaze metadata and images where permitted.
- Separate Movies and Series sections.
- Filters genre/year/country/language/rating/popularity/date; sorting; pagination.
- Real posters/backdrops.
- Detail pages with seasons/episodes for series.
- No fabricated data.
- Users must not enter TMDB API keys; no keys bundled; honest offline/API error states.

### Player

- Real LibVLCSharp playback.
- Play/pause, seek, ±10 s, timeline, volume, mute, fullscreen, time.
- Resume/progress persistence.
- Missing/corrupt handling.
- Subtitles/audio tracks.
- Video fills the area.
- Controls auto-hide.
- No fake Play buttons.
- Bookmarks save the exact moment and reopen there.

### Reader

- EPUB/TXT.
- Chapters/TOC.
- Page navigation.
- In-book search.
- Bookmarks and notes.
- Position persistence.
- Font size, line height, text width.
- Light/Sepia/Night themes.

### Reviews

- External reviews never fabricated.
- Separate External vs STORYBOX Community.
- One user review per item.
- 1–5 stars.
- Edit/delete.
- SQLite persistence.
- Enter submits; Ctrl+Enter inserts a newline.
- Own reviews managed in Settings.
- Product-page reviews at the bottom.

### Library

- Real status persistence.
- Categories as data allows: All, Books, Films, Series, Reading, Watching, Completed, Want to Read, Want to Watch, Favorites.
- No duplicate counters or buttons.
- Latest brief: remove the Notes tab and separate notes block (currently conflicting; confirm before changing).

### Bookmarks

- Book position and video timestamp bookmarks.
- Categories All / Books / Films / Series.
- Per-page search.
- Open at the saved position.
- Clear error when the source is gone.
- Rename/delete where useful.

### History

- Owns Continue Reading/Watching.
- Resume from saved position.
- Filters All / Books / Films / Series / period.
- Not on Home, Books, or Movies.

### Authentication

- Real local accounts: Welcome, Sign In, Create Account, Log Out, Change Password.
- Validation.
- Auto sign-in after registration.
- Stay signed in until logout.
- PBKDF2.
- Per-user isolation.
- No fake email confirmation or cloud sync.

### Profile

- Real stats.
- Avatar/name editing.
- Registration date.
- Change password.
- Logout.
- Unified state.
- Activity.
- Elegant empty state.
- Avatar refresh must work.

### Settings

- Sections: General, Appearance, Language, Reading, Playback, Account & Security, Reviews, Storage, Privacy, About.
- Real persisted controls.
- No internal paths, debug output, API keys, or technical diagnostics in the UI.
- Short confirmations.

### Catalogs and data

- Substantial, paginated, real catalogs.
- Real covers/posters.
- Caching, retry, offline states.
- Never fake content.
- Legal sources only.
- No DRM bypass.

### Product pages

- Banner/backdrop.
- Poster/cover.
- Key info.
- Description below.
- Reviews at the bottom.
- Working add/library/favorite/bookmark/read/play/review actions.

### Build discipline

- Build after each major stage.
- Do not declare a feature done without verification.

---

## 13. Explicit status: Bookmarks / History task

**The localization task for Bookmarks and History is complete.** Both pages have localized titles, labels, filters, empty states, actions, toasts, and confirmation dialogs, and they reload labels on language change.

**The overall Bookmarks/History feature is not fully complete.** The remaining gap is the required separate **Series** category:

- Bookmarks filter is All / Books / Films; series bookmarks are folded into Films.
- History filter is All / Books / Films; series history is folded into Films.

Everything else in the Bookmarks/History brief (per-page search, open at saved position, resume, clear error when source is gone, rename/delete where applicable, period filter, ownership, persistence) is present in code. The Series split is the outstanding item.

---

## 14. Verification notes and cautions for the next session

- This document was produced from direct inspection on 2026-11-25, plus a successful Debug build.
- Do not assume a feature works because a ViewModel property exists; several features are wired in code but not visible in XAML (episodes, backups).
- Do not assume the app runs correctly just because it compiles; the last runtime log predates the latest edits.
- Do not delete `Data/`, `Publish/`, or `tests/` contents without checking with the user.
- Do not remove the Library Notes tab until the conflict in §4.3 is resolved explicitly.
- Do not re-add a Reviews sidebar item.
- Do not add a second global search box.
- Do not expose TMDB API keys to users.
- Do not fabricate covers, posters, reviews, ratings, episodes, or streaming availability.
- If a build fails because STORYBOX is running, stop the process first (see §9).
