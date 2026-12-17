# Dashboard plan: plan review, execution approval, operation history and rollback

**Status:** plan only. No Dashboard code for these screens exists yet; the admin API they call is implemented and tested.
**Requirements:** PRD §6.5 D-1 (Preview, Queue, History), D-3 (confirmation for every significant or destructive action), D-4 (responsive, keyboard accessible, Jellyfin styles).

## 1. What already exists

| API (administrator-only) | Purpose |
|---|---|
| `POST /JumpStart/Organization/{rootKind}/Plan` | Read-only plan for `Movies`, `Tv`, `Anime` or `Inbox`. Each item carries `destinationRootKind`; for an inbox item that is the library root it moves into. Plans live in memory (max 16) and expire on restart. |
| `POST /JumpStart/Organization/Execute?planId=&sourcePath=&approved=true` | Executes one plan item after the full safety re-check. |
| `GET /JumpStart/Operations?skip=&take=` | Operation history, newest first. |
| `GET /JumpStart/Operations/{id}` | One operation with its ordered steps and states. `destinationRootPath` is set when the files changed root. |
| `POST /JumpStart/Operations/{id}/Rollback?approved=true` | Restores a `Completed`, `SyncPending` or `RollingBack` operation. |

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
- State badges: `Completed`, `SyncPending` ("waiting for Jellyfin"), `RolledBack`, `RollingBack` ("rollback interrupted"), `NeedsAttention`, `Failed`.
- Detail view from `GET /JumpStart/Operations/{id}`: ordered steps with state, source retained, folder created. Fingerprints are not shown.
- **Roll back** appears only for `Completed`, `SyncPending` and `RollingBack`. Its dialog says which files move back where, that nothing is overwritten, and that an occupied original path stops the rollback. For `RollingBack` the button reads **Finish rollback**.
- `NeedsAttention` shows the journal message and the step list, with guidance to inspect the files; there is no one-click fix (by design, recovery never guesses).

### 2.3 Queue (later, Phase 8)

Reserved for automatic mode (inbox watcher). Until then the Organize screen is the only way to execute.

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

- Should **Apply selected** be allowed for `RequiresReview` items, or only for `Ready` ones (review items approved one by one)? Proposed: allowed, with their reasons repeated in the dialog.
- Should the History screen offer a "Remove retained sources" action for cross-volume copies (FILE_OPERATION_SAFETY §6)? Proposed: later, once source removal itself is implemented.
