# File Organization

How Jump Start names files, builds folders and handles sidecars. Safety mechanics (journal, collisions, rollback) are in [FILE_OPERATION_SAFETY.md](FILE_OPERATION_SAFETY.md).

---

## 1. Roots

Each category has its own configured root. Nothing is assumed.

| Root          | Contains                                        | Required                                              |
| ------------- | ----------------------------------------------- | ----------------------------------------------------- |
| Movies root   | Movies, movie versions, movie extras            | For movie organization                                |
| TV root       | Series, seasons, episodes, specials             | For series organization                               |
| Anime root    | Anime series and films                          | Optional; falls back to TV / Movies roots             |
| Specials root | Season 0 content, if the user wants it separate | Optional; default is inside the series as `Season 00` |
| Extras root   | Extras that cannot be attached to a title       | Optional                                              |
| Inbox root    | Incoming files, outside every library           | Optional (recommended for automation)                 |

Implemented validation at save time: each configured root must be absolute and cannot contain a `..` segment; surrounding whitespace is removed. The root must exist when a planning scan starts. The executor probes write permission before a move, and inbox overlap is checked when planning and again when executing. Warnings about Jellyfin library folders are still open (dashboard phase).

> Implemented state: Movies, TV, Anime and one Inbox root can be configured. The Specials and Extras roots do not exist yet.

### Inbox routing

Files in the inbox are planned into a library root, never to another place in the inbox:

| Classified as                                    | Destination |
| ------------------------------------------------ | ----------- |
| Episode or special                               | TV root     |
| Movie                                            | Movies root |
| Anime episode or film, when an Anime root is set | Anime root  |

- The item is blocked, without any provider request, when the target root is not configured or does not exist, or when it overlaps the inbox (either folder inside the other). With an overlap, organized files would be scanned again as new arrivals.
- A file counts as anime when TMDB lists the film, or the episode's series, under the Animation genre and its original language is Japanese. Chinese and Korean animation stays in the TV or Movies root. Without an Anime root, anime follows the first two rows. With an Anime root that does not exist or that overlaps the inbox, the anime item is blocked and its reason says so; nothing falls back silently to another root.
- For an episode whose series is known by an ID tag in its name, the series is looked up once more only when an Anime root is set, to read its genre and language.
- An inbox mixes movies and episodes, so a file counts as an episode only with an explicit marker (`S01E02`, `1x02`), a date, or a season folder. A bare number is not enough: `The.Matrix.1999` is a movie, and an absolute anime number such as `Show - 153` is not recognized as an episode here.

An episode named by date (`Show.2021.01.04`) has no season or episode number in its name. The series candidates are checked for an episode on that day, and the planner takes the season and episode number from the one episode TMDB lists as first aired that day. TMDB is asked for the last season that started on or before the day and the season before it; specials are not searched. When no episode, or more than one, aired that day, the file goes to review.

Jellyfin's `StackResolver` groups recognized movie parts (for example `cd1` and `cd2`). The planner keeps each part as a separate file and uses `{Part}` in the default movie filename so parts cannot target the same path.

---

## 2. Templates

### Defaults

| Template                      | Default                                                                    |
| ----------------------------- | -------------------------------------------------------------------------- |
| Movie folder                  | `{Title} ({Year})`                                                         |
| Movie file                    | `{Title} ({Year})[ - Part {Part:00}][ - {Edition}][ - {Resolution}]`       |
| Series folder                 | `{SeriesTitle} ({Year})`                                                   |
| Season folder                 | `Season {SeasonNumber:00}`                                                 |
| Episode file                  | `{SeriesTitle} - S{SeasonNumber:00}E{EpisodeNumber:00}[ - {EpisodeTitle}]` |
| Anime season folder           | `Season {SeasonNumber:00}`                                                 |
| Anime episode (absolute mode) | `{SeriesTitle} - {AbsoluteNumber:000}[ - {EpisodeTitle}]`                  |
| Specials folder               | `Specials` for anime, `Season 00` otherwise (Jellyfin recognizes both)     |

`{Resolution}` in the movie file template only renders when the folder holds more than one version or the user enables "always include resolution".

### Tokens

| Token              | Meaning                              | Example                          |
| ------------------ | ------------------------------------ | -------------------------------- |
| `Title`            | Display title (metadata language)    | `Avengers Endgame`               |
| `OriginalTitle`    | Original-language title              | `千と千尋の神隠し`               |
| `Year`             | Release year / first-air year        | `2019`                           |
| `SeriesTitle`      | Series title                         | `Breaking Bad`                   |
| `SeasonNumber`     | Season number                        | `1` → `{SeasonNumber:00}` → `01` |
| `EpisodeNumber`    | First episode number                 | `2`                              |
| `EpisodeNumberEnd` | Last episode in a multi-episode file | `3`                              |
| `AbsoluteNumber`   | Absolute episode number (anime)      | `153`                            |
| `EpisodeTitle`     | Verified episode title               | `Cat's in the Bag...`            |
| `Edition`          | Detected edition                     | `Director's Cut`                 |
| `Resolution`       | Parsed or probed                     | `2160p`                          |
| `Quality`          | Source + resolution                  | `WEB-DL 1080p`                   |
| `Source`           | BluRay, WEB-DL, HDTV, …              | `BluRay`                         |
| `Codec`            | Video codec                          | `x265`                           |
| `AudioCodec`       | Audio codec                          | `EAC3`                           |
| `Part`             | Multi-part number                    | `2`                              |
| `ProviderID`       | Jellyfin-style ID tag                | `[tmdbid-299534]`                |

### Syntax

```
{Token}              value, or empty
{Token:00}           zero-padded integer format (any .NET numeric format, invariant culture)
[ - {Token}]         conditional section: rendered only if EVERY token inside is non-empty
```

- Multi-episode files render `S01E01-E03` automatically when `EpisodeNumberEnd` differs from `EpisodeNumber`.
- Unknown tokens, unbalanced brackets or nested sections are template errors reported at save time.
- **Episode titles are never invented.** No verified title means the conditional section disappears: `Breaking Bad - S01E01`.

### Validation at save time

A template is accepted only if:

1. it parses;
2. it uses only known tokens;
3. the movie template contains `{Title}`, and the episode template contains `{SeasonNumber}` + `{EpisodeNumber}` (or `{AbsoluteNumber}` in absolute mode), so two different items cannot render to the same name;
4. rendering a built-in sample set (including hostile samples like `../../etc`, `CON`, a 300-character title, emoji and RTL text) produces valid, contained paths.

---

## 3. Sanitization

Applied to every **token value before substitution**, then to every rendered path component:

| Rule                                                                                               | Action                                                                               |
| -------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------ |
| `/` `\` in a value                                                                                 | Replaced with `-` (prevents the value from creating folders)                         |
| Characters invalid on any supported OS: `< > : " \| ? *` and control chars 0–31                    | `:` → ` -`, others removed                                                           |
| `.` and `..` as whole components                                                                   | Rejected                                                                             |
| Leading/trailing spaces and trailing dots                                                          | Trimmed (Windows silently strips them, which would break round-tripping)             |
| Windows reserved names (`CON`, `PRN`, `AUX`, `NUL`, `COM0–9`, `LPT0–9`, with or without extension) | Suffixed with `_`                                                                    |
| Component longer than 255 **bytes** in UTF-8                                                       | Truncated at a grapheme boundary, keeping the extension and any `SxxEyy` / year part |
| Unicode                                                                                            | Normalized to NFC (macOS NFD names would otherwise create apparent duplicates)       |
| Repeated spaces / dangling separators (`Title -  - 1080p`)                                         | Collapsed                                                                            |

The rule set is the union of Windows and Linux rules on every platform, so a library that moves between OSes stays valid.

---

## 4. Folder strategy

### Movies

```
Movies/
└── Interstellar (2014)/
    ├── Interstellar (2014).mkv
    ├── Interstellar (2014).en.srt
    └── extras/                       ← Jellyfin-recognized extras folder
        └── Making Of.mkv
```

**Multiple versions** use Jellyfin's version naming, so Jellyfin groups them as one movie:

```
Movie Name (2024)/
├── Movie Name (2024) - 1080p.mkv
├── Movie Name (2024) - 2160p.mkv
└── Movie Name (2024) - Director's Cut.mkv
```

Two files are treated as versions of one movie when they resolve to the same external ID with confidence ≥ High and differ in resolution or edition. If they also share resolution and edition, they are a **duplicate candidate**, reported and never merged automatically.

> Implemented state (2026-12-18): within one plan, items identified with confidence of at least 80 (High) that share the TMDB subject (movie, or series with season and episode), the last episode of a multi-episode file, the resolution, the edition and the part are duplicate candidates. Resolution and edition are compared without regard to case, and a missing value matches only another missing value; stacked parts never match each other. A planned item is also a duplicate candidate when its destination folder already holds a video with the planned name and another extension (for example `The Matrix (1999) - 1080p.mp4` next to a planned `.mkv`). Each candidate lists the other paths (`DuplicateCandidates`), gets a reason and is `RequiresReview`, so automatic mode never treats it as ready; its steps stay, so a person can approve the copy to keep. Nothing is merged or deleted. Duplicates of files that are elsewhere in the library, outside the plan and the destination folder, are not found.

**Multi-part movies** keep a part suffix Jellyfin stacks: `Movie Name (2024) - part1.mkv`, `- part2.mkv`.

### Series

```
TV Shows/
└── Breaking Bad (2008)/
    ├── Season 01/
    │   ├── Breaking Bad - S01E01 - Pilot.mkv
    │   └── Breaking Bad - S01E02 - Cat's in the Bag....mkv
    └── Season 00/
        └── Breaking Bad - S00E01 - Good Cop Bad Cop.mkv
```

### Anime

| Numbering mode         | Folder                                                                                                       | File                  |
| ---------------------- | ------------------------------------------------------------------------------------------------------------ | --------------------- |
| Season-based (default) | `Season 01/`                                                                                                 | `Anime Name - S01E01` |
| Absolute               | `Season 01/` (single season)                                                                                 | `Anime Name - 001`    |
| Provider-specific      | Follows the selected provider's ordering (TVDB aired/absolute, AniList per-cour entries, TMDB episode group) |                       |

Absolute and season numbers are **never** assumed interchangeable. Mapping absolute 153 to S07E12 requires an explicit provider mapping (TVDB absolute order or a TMDB episode group). Without one, the item goes to manual review.

Anime films go to the Anime root as `Anime Film (2024)/Anime Film (2024).mkv` if configured, otherwise to the Movies root.

### Existing-folder detection

Before planning a new folder, the planner:

1. looks for a folder whose identity matches: same external ID in an NFO or `[tmdbid-…]` tag, or a Jellyfin item at that path with the same provider ID. Name similarity alone is not enough;
2. reuses an existing correctly identified folder even if its name differs slightly from the template, and offers a separate "rename folder" step instead of creating a second folder;
3. skips the file entirely if its current path already equals the target path (status: _Already organized_).

---

## 5. Sidecars

### Recognized types

| Kind      | Extensions                                                                                                                                                                  |
| --------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Subtitles | `.srt`, `.ass`, `.ssa`, `.sub` + `.idx` (a pair moves together), `.vtt`, `.sup`, `.smi`                                                                                     |
| Metadata  | `.nfo`                                                                                                                                                                      |
| Artwork   | `.jpg`, `.jpeg`, `.png`, `.webp`, `.tbn` with Jellyfin names (`poster`, `folder`, `fanart`, `backdrop`, `logo`, `banner`, `clearart`, `thumb`, `landscape`, `<stem>-thumb`) |
| Chapters  | `.xml` / `.txt` chapter files named after the video stem                                                                                                                    |
| Other     | `.edl`, trickplay folders (`<stem>.trickplay/`)                                                                                                                             |

### Association rules

A sidecar belongs to a video when its name starts with the video's **stem** followed by `.` or `-`, in the same folder (or a `Subs/` / `Subtitles/` subfolder). Confidence:

| Situation                                                                  | Association                                    |
| -------------------------------------------------------------------------- | ---------------------------------------------- |
| `movie.en.forced.srt` next to `movie.mkv`                                  | High: exact stem                               |
| `movie.srt` in a folder with exactly one video                             | High                                           |
| `English.srt` in `Subs/` with exactly one video in the parent              | Medium → moved only after approval             |
| `movie.srt` with two videos `movie.mkv` and `movie.2160p.mkv`              | Ambiguous → left untouched, flagged for review |
| Folder-level artwork (`poster.jpg`, `fanart.jpg`) in a single-movie folder | High (moves with the folder)                   |

> Implemented state (Phase 7): folder-level artwork attaches to the folder's single video and keeps its own name at the destination; ambiguous sidecars are planned and move only when the approved review item executes; `<stem>.trickplay/` folders are skipped with reason `TrickplayFolder` (directory trees are not moved yet).

Low-confidence sidecars are never moved automatically.

### Renaming

The stem is replaced. Everything after the stem is preserved byte-for-byte:

```
movie.en.forced.srt   →  Movie (2024).en.forced.srt
movie.id.sdh.srt      →  Movie (2024).id.sdh.srt
movie-thumb.jpg       →  Movie (2024)-thumb.jpg
movie.idx + movie.sub →  Movie (2024).idx + Movie (2024).sub
```

- Language codes, `forced`, `sdh`, `hi`, `cc`, `default` and free-text suffixes are kept as-is, so they stay Jellyfin-compatible.
- File **contents** are never touched.
- An existing sidecar at the destination is a collision handled like any other: no overwrite.
- Sidecars move in the **same journaled operation** as their video. If a sidecar step fails, the operation rolls back to a consistent state (see safety doc).

### Choosing a match by hand (PRD I-4)

When a movie or an episode is below the confidence threshold, has no match, or has the wrong one, a person can choose the match on the Organize tab (**Choose match** in the item's details).

- The search uses TMDB: movies for a movie, series for an episode or special. Without a typed title it uses the title and year read from the file name.
- Choosing a TMDB ID plans that one item again as if the file name carried `[tmdbid-…]`: the ID replaces any ID in the file name, and for an episode it is the series' ID. The match counts as verified (confidence 100), so the item is Ready unless something else stops it, such as a collision.
- The ID is first looked up on TMDB. An ID TMDB does not know is refused, so the planner never falls back to a title search behind the person's back.
- The other items of the plan keep their destinations, so a chosen match that targets one of them is a plan conflict. A new duplicate is marked on both items; a duplicate warning the old match caused stays, which can only ask for more review.
- The plan keeps its ID; the item still moves only after approval, and the executor checks everything again.
- Refused: a file of unknown kind or an extra (it needs a clearer name), a TMDB ID that is not a positive number, an item that is no longer where the plan found it, and organizer folders that changed since the plan was made.
- Code: `OrganizationPlanner.SearchMatchesAsync` and `PlanWithChosenMatchAsync`; tests in `ManualMatchTests` and `OrganizationControllerTests`.

---

## 6. Worked examples

| Source                                                         | Identified as                                                       | Destination                                                                                                                                                                |
| -------------------------------------------------------------- | ------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Downloads/Avengers.Endgame.2019.1080p.WEB-DL.mkv`             | Movie, TMDB 299534, confidence 97                                   | `Movies/Avengers Endgame (2019)/Avengers Endgame (2019).mkv`                                                                                                               |
| `Downloads/Interstellar_2014.mkv` + `Interstellar_2014.en.srt` | Movie, 96                                                           | `Movies/Interstellar (2014)/Interstellar (2014).mkv` + `.en.srt`                                                                                                           |
| `Downloads/movie_final_1080p.mkv`                              | No title signal, confidence 12                                      | **Not moved** → manual review                                                                                                                                              |
| `Downloads/breaking_bad_s01e02.mkv`                            | Episode, series TVDB 81189, 93                                      | `TV Shows/Breaking Bad (2008)/Season 01/Breaking Bad - S01E02 - Cat's in the Bag....mkv`                                                                                   |
| `Downloads/Show.S01E01E02.mkv`                                 | Multi-episode                                                       | `Show (2020)/Season 01/Show - S01E01-E02 - Title.mkv` (title included only if the provider has a combined title)                                                           |
| `Movies/Dune/Dune.mkv`                                         | Two strong candidates (1984, 2021), no year                         | The file's playing time is compared with each runtime. If it matches one (for example 155 min, the 2021 film), that one is chosen; otherwise **not moved** → manual review |
| `Downloads/The.Daily.Show.2021.01.04.mkv`                      | Episode named by date; the one episode TMDB lists as aired that day | `TV Shows/The Daily Show/Season 26/The Daily Show - S26E45 - Title.mkv`. With no episode that day, or two, **not moved** → manual review                                   |
