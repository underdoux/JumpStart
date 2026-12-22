# Dashboard plan: plan review, execution approval, operation history and rollback

**Status:** steps 0–4 of §4 are built in `Configuration/configPage.html` (Organize and History tabs), together with the inbox queue on the Organize tab, a Ratings tab (ratings lookup and, since 2026-12-18, the metadata quality check with **Fetch missing images**) and a Maintenance tab. They are checked with a scripted DOM test against a mocked Jellyfin API, not yet in a real browser on a Jellyfin server. Step 5 (accessibility pass) is done in code (§6, Accessibility); the keyboard-only walkthrough and the look in light and dark themes in a real browser are still open. What was built and decided is in §6.
**Requirements:** PRD §6.5 D-1 (Preview, Queue, History), D-3 (confirmation for every significant or destructive action), D-4 (responsive, keyboard accessible, Jellyfin styles).

## 1. What already exists

| API (administrator-only)                                                         | Purpose                                                                                                                                                                                                        |
| -------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `POST /JumpStart/Organization/{rootKind}/Plan`                                   | Read-only plan for `Movies`, `Tv`, `Anime` or `Inbox`. Each item carries `destinationRootKind`; for an inbox item that is the library root it moves into. Plans live in memory (max 16) and expire on restart. |
| `GET /JumpStart/Organization/Plans/{planId}/Candidates?sourcePath=&query=&year=` | TMDB matches for one movie or episode of a plan (series for an episode), best first, at most 10. Reads only.                                                                                                   |
| `POST /JumpStart/Organization/Plans/{planId}/Match?sourcePath=&tmdbId=`          | Plans that one item again with the chosen TMDB ID and keeps the plan under the same ID. Never touches files.                                                                                                   |
| `POST /JumpStart/Organization/Execute?planId=&sourcePath=&approved=true`         | Executes one plan item after the full safety re-check.                                                                                                                                                         |
| `GET /JumpStart/Operations?limit=&offset=`                                       | Operation history, newest first. Each entry has `PrimaryDestinationPath`, the first file move's destination.                                                                                                   |
| `GET /JumpStart/Operations/{id}`                                                 | One operation with its ordered steps and states. `destinationRootPath` is set when the files changed root.                                                                                                     |
| `POST /JumpStart/Operations/{id}/Rollback?approved=true`                         | Restores a `Completed`, `SyncPending` or `RollingBack` operation.                                                                                                                                              |

The current page (`Configuration/configPage.html`) has Status, Organizer safety, roots and naming, Metadata, New file detection, Providers and Provider credentials sections. The page's JavaScript has not yet been exercised in a browser; that check comes first (step 0 below).

## 2. Screens

### 2.1 Organize (plan review and approval)

- Root picker (only configured roots) and a **Generate plan** button. A note shows when Dry run is on or Manual organization is off: the plan can still be reviewed, but **Apply** stays disabled with the reason.
- Summary line: counts per status (`Ready`, `RequiresReview`, `AlreadyOrganized`, `Skipped`, …).
- Table, one row per item: current name → planned name, class, confidence, status, reasons. A row expands to show every step (folders to create, video, sidecars, artwork) with source and destination paths.
- Filters by status; `Ready` and `RequiresReview` rows have a checkbox. Rows in other states cannot be selected.
- **Apply selected** opens a confirmation dialog listing the count, the destination root (an inbox plan can have two: Movies and TV), and every `RequiresReview` reason again. The dialog's confirm button carries the count ("Move 3 items"). Items run one at a time (the executor is single-writer); each row shows its result as it finishes. A failed row shows the user-safe message; the rest continue.
- "Plan expired" (404) offers **Generate plan again**; nothing is executed from a stale plan.

### 2.2 History

- Paged list from `GET /JumpStart/Operations`: time, item (first destination file name), state badge, short message.
- State badges: `Executing`, `Completed`, `SyncPending` ("waiting for Jellyfin"), `RolledBack`, `RollingBack` ("rollback interrupted"), `NeedsAttention`. There is no `Failed` state.
- Detail view from `GET /JumpStart/Operations/{id}`: ordered steps with state, source retained, folder created. Fingerprints are not shown.
- **Roll back** appears only for `Completed`, `SyncPending` and `RollingBack`. Its dialog says which files move back where, that nothing is overwritten, and that an occupied original path stops the rollback. For `RollingBack` the button reads **Finish rollback**.
- `NeedsAttention` shows the journal message and the step list, with guidance to inspect the files; there is no one-click fix (by design, recovery never guesses).

### 2.3 Queue (built 2026-12-18)

Shows the inbox queue of automatic mode on the Organize tab, inside the automatic-mode notice: files that are still arriving, with the time of their next size check, and finished downloads that wait to be planned. It only reads; nothing on it moves a file. The Organize screen stays the only way to execute.

## 3. Interaction and safety rules

- Every action that moves files sends `approved=true` only from a confirmation dialog the admin confirmed in that moment; the flag is never stored.
- Buttons are disabled while a request runs, to prevent double submits; the server's single-writer lock is the second guard.
- Errors show the server's user-safe message (409 for refusals, 404 for expired plans/unknown operations); no stack traces.
- Keyboard: every row control reachable by Tab; dialogs trap focus and return it to the trigger; Escape cancels. Uses Jellyfin's `emby-button`, `emby-checkbox`, dialog helpers and CSS variables for light/dark.
- Long plans: render at most 200 rows at a time with "Show more", matching the scan cap.

## 4. Build order

0. Exercise the existing page JavaScript in a real browser on the dev server (known open item).
1. History list + detail (read-only).
2. Rollback button and dialog.
3. Organize: plan generation and review table (read-only).
4. Selection, confirmation dialog and per-item execution.
5. Accessibility pass (keyboard-only walkthrough, contrast in light and dark).

Each step ships with a manual walkthrough on the dev server (`scripts/dev-server.sh`) using a throwaway test library.

## 5. Open questions for the owner

Both were settled on the proposed default when the screens were built (2026-12-18); the owner can still change them.

- **Apply selected** may include `RequiresReview` items. Their reasons are repeated in the confirmation dialog. This matches the executor, which accepts both `Ready` and `RequiresReview` because a person approved them.
- No "Remove retained sources" action. Cross-volume source removal now exists as an opt-in setting that runs during the move (2026-12-18); a button that deletes originals kept by earlier moves would be a separate feature that deletes media, so it waits for the owner.

## 6. As implemented

- **Tabs.** The page has five tabs: Settings (the existing sections, unchanged), Organize, History, Ratings and Maintenance. The tab list follows the ARIA tabs pattern (arrow keys, Home and End).
- **Organize.** The root picker lists only roots saved in the configuration. The page re-reads the saved configuration when the tab opens and before each plan, so unsaved form changes do not count. When dry run is on or manual organization is off, a notice says so and **Move selected** stays disabled with the reason. The table shows at most 200 rows per "Show more"; a filter limits it to one status. A header checkbox selects every shown row that can move. Details expand under the row: full paths, match, reasons, collisions with suggested paths, and every step. For a movie or an episode the details also have **Choose match** (PRD I-4): it searches TMDB with the title and year from the file name, or with a title and year the person types, lists up to 10 matches with their fit, year, a short summary and a link to the TMDB page, and also takes a TMDB ID. Choosing one plans that item again; the row then shows the new destination and status, and it still moves only after **Move selected** and the confirmation. A file of unknown kind or an extra gets no **Choose match**. An expired plan says so and asks for a new plan.
- **Moving.** The confirmation dialog names the count, each destination root with its path, and every `RequiresReview` reason. Its focus starts on Cancel. Items run one at a time. Each row shows its own result. A 409 marks only that row and the rest continue. A 404 (expired plan) stops the run and asks for a new plan. Rows that moved can no longer be selected.
- **History.** 25 entries per page, newest first, with Newer and Older. Details show the facts, the steps with their state, "original kept" and "folder made by Jump Start". `NeedsAttention` and `RollingBack` show guidance. **Undo this move** (or **Finish undo** for `RollingBack`) re-reads the operation, lists the files that move back, and calls the rollback only after confirmation.
- **Queue (2026-12-18).** `GET Organization/Inbox/Review` also returns `ArrivingFiles` and `Arriving` (files the stability gate checks again, with `NextCheckAt`) and `Waiting` (finished downloads that wait for the quiet period), each list capped at 100 entries with the full counts beside them. The Organize tab lists them by file name, with the full path as a tooltip, and adds one line for files beyond the cap. While the tab is open and the browser tab is visible, it reads the queue again every 30 seconds; it stops when another tab opens or the page closes. The list only reads; it has no buttons.
- **Maintenance (2026-12-18).** A fourth tab shows the database state, schema version and size on disk (the database file with its `-wal` and `-shm` files), and the cached provider answers per provider against the configured limit. **Clear cached provider data** opens the confirmation dialog, which says how many answers go, that the next refresh asks the providers again, and that identified titles, ratings, the move history and media files stay. Only a confirmed dialog sends `approved=true`; without it the API answers 409. The button is disabled while the cache is empty or a clear runs.
- **Ratings (2026-12-18, PRD M-11).** A search box (at least two letters) calls `GET Items?search=`, which asks Jellyfin for movies, series, seasons and episodes whose name contains the text, at most 20, ordered by name. Each result is a button; it opens the stored ratings (score, votes, the provider it came from), the Unified Score and the provider of each field from `GET Items/{id}/Ratings`. A field that Jellyfin keeps locked is marked in the **In Jellyfin** column as "Locked. Jellyfin kept your value, not this one.", and a locked item says so in its facts, because Jellyfin does not apply a provider value to a locked field. A 404 says that Jump Start has stored nothing for the item yet. Focus moves to the item heading when it opens.
- **Coverage of PRD D-1.** Overview is the Status section, and Providers, rating settings and Organizer settings are sections of the Settings tab; Preview is the Organize tab's plan; Queue is on the Organize tab; History, Ratings (per item) and Maintenance have their own tabs.
- **Riskier settings (2026-12-18, PRD D-3).** Saving the Settings tab asks first, in the same dialog, when the save turns Dry run off or switches "After moving to another drive" to removing the original. The dialog lists each such change; Cancel saves nothing and leaves the form as edited. Other saves, and saves that keep these values, go through without a question.
- **Wording.** The dashboard says "undo" where the API says "rollback".
- **Dialog.** A native `<dialog>` opened with `showModal()`, so focus stays inside and Escape cancels; focus returns to the button that opened it. Its colours are copied from the page body, so it follows the Jellyfin theme. Without `showModal()` the page falls back to `window.confirm`.
- **Safety.** `approved=true` is sent only from a confirmed dialog and is never stored. Buttons are disabled while a request runs. All text from the server is set with `textContent`; the architecture test still forbids `innerHTML`.
- **Accessibility (step 5, 2026-12-18).** Reviewed in code: the tabs follow the ARIA tabs pattern; every table has a caption and column headers, and the unlabelled Details column header is visually hidden with the clip pattern; every row checkbox and Details button names its file; credential Save and Remove buttons name their key; status lines are live regions; the confirmation dialog traps focus, starts on Cancel and returns focus; Move selected is described by its hint. Added: a visible focus outline on buttons and checkboxes, focus moves to the first new row after Show more, and the notice border is a darker amber (`#B07C00`) that keeps 3:1 contrast on white and on dark backgrounds (the brand blue `#1E6BFF` tab marker measures 4.6:1 on white and 3.6:1 on `#202020`). A browser could not be installed in the development container, so the keyboard-only walkthrough and the light and dark look still need a real browser on a Jellyfin server.
- **How it was checked.** A scripted test loads the page in jsdom with a mocked `ApiClient` and `Dashboard`: the settings load, save, credential and provider-test flows, then plan errors, plan rendering (including a file name with markup), filters, details, selection, cancel, confirm, a 409 and a `SyncPending` result, an expired plan, the dry-run block, history paging, details and undo. The script is not in the repository, because adding jsdom would be a new dependency. Not yet checked: a real browser on a Jellyfin server, the look in light and dark themes, and a keyboard-only walkthrough.
