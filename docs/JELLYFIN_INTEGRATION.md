# Jellyfin Integration and SDK Compatibility Report

**Last verified:** 2026-12-08 against Jellyfin 12.4.0 packages and the local Jellyfin 12.4.0 server.

Every interface named in this document was confirmed by loading the published assemblies (`MediaBrowser.Controller.dll`, `MediaBrowser.Model.dll`, `MediaBrowser.Common.dll`, `Emby.Naming.dll`) with `System.Reflection.MetadataLoadContext` and listing their public members. Nothing here comes from memory or blog posts alone. If an interface is not listed, Jump Start does not rely on it.

---

## 1. Target platform

| Item                 | Value                                                                  | Evidence                                                                                                 |
| -------------------- | ---------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------- |
| Jellyfin server line | **12.x** (12.0.0 released 2026-09-08; latest 12.4 released 2026-10-26) | NuGet registration dates; GitHub release `v12.4`                                                         |
| Target framework     | **net10.0**                                                            | `Jellyfin.Controller.12.4.0.nuspec` → `<group targetFramework="net10.0">`                                |
| Local SDK            | .NET SDK 10.0.404                                                      | `dotnet --list-sdks`                                                                                     |
| Plugin ABI           | `targetAbi: 12.0.0.0`                                                  | Official 12.x plugins publish `12.0.0.0` or `12.1.0.0` in `repo.jellyfin.org/files/plugin/manifest.json` |
| Packages referenced  | `Jellyfin.Controller`, `Jellyfin.Model`, `Jellyfin.Naming`             | All published at 12.0.0 … 12.4.0                                                                         |

### Compile-against version

Jump Start compiles against **12.0.0**, the lowest supported 12.x release, and declares `targetAbi 12.0.0.0`. Compiling against 12.4 would let us accidentally call an API that 12.0–12.3 users do not have. A CI compatibility job also builds against the newest 12.x package to catch upcoming breaks early.

### Why not 10.11

Jellyfin 12.0 retargeted to .NET 10 and changed several plugin-facing interfaces; plugins built for 10.11 do not load on 12.0 ([Jellyfin 12.0 release post](https://jellyfin.org/posts/jellyfin-release-12.0/)). New work should target the current line. Supporting 10.11 too would need a second build with a different framework and is not planned.

### The official template is behind

`jellyfin/jellyfin-plugin-template` still references `Jellyfin.Controller 10.11.5` and `net9.0` as of 2026-12-07. Jump Start takes its structure (embedded config page, `build.yaml`, analyzers) but not its versions.

---

## 2. Verified extension points

| Need                          | Interface / type (namespace)                                                                                                       | Verified members                                                                                                                                                                                                                 |
| ----------------------------- | ---------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Plugin entry + config         | `BasePlugin<TConfig>` (`MediaBrowser.Common.Plugins`)                                                                              | `Configuration`, `SaveConfiguration()`, `ConfigurationChanged`, `DataFolderPath`                                                                                                                                                 |
| Dashboard pages               | `IHasWebPages`, `PluginPageInfo` (`MediaBrowser.Model.Plugins`)                                                                    | `Name`, `DisplayName`, `EmbeddedResourcePath`, `EnableInMainMenu`, `MenuSection`, `MenuIcon`                                                                                                                                     |
| DI registration               | `IPluginServiceRegistrator` (`MediaBrowser.Controller.Plugins`)                                                                    | `RegisterServices(IServiceCollection, IServerApplicationHost)`                                                                                                                                                                   |
| Metadata providers            | `IRemoteMetadataProvider<TItem, TLookup>`                                                                                          | `GetMetadata(TLookup, CancellationToken)`, `GetSearchResults(TLookup, CancellationToken)`                                                                                                                                        |
| Image providers               | `IRemoteImageProvider`                                                                                                             | `GetSupportedImages`, `GetImages`, `GetImageResponse`, `Supports`                                                                                                                                                                |
| Post-merge hook               | `ICustomMetadataProvider<TItem>`                                                                                                   | `FetchAsync(TItem, MetadataRefreshOptions, CancellationToken)`                                                                                                                                                                   |
| Provider order                | `IHasOrder`                                                                                                                        | `Order`                                                                                                                                                                                                                          |
| External IDs                  | `IExternalId`, `IExternalUrlProvider`                                                                                              | `ProviderName`, `Key`, `Type`, `Supports`; `GetExternalUrls(BaseItem)`                                                                                                                                                           |
| Lookup types                  | `MovieInfo`, `SeriesInfo`, `SeasonInfo`, `EpisodeInfo` (all `ItemLookupInfo`)                                                      | `Name`, `OriginalTitle`, `Path`, `Year`, `IndexNumber`, `ParentIndexNumber`, `ProviderIds`, `MetadataLanguage`, `PremiereDate`                                                                                                   |
| Library events                | `ILibraryManager`                                                                                                                  | events `ItemAdded`, `ItemUpdated`, `ItemRemoved` (`ItemChangeEventArgs { Item, Parent, UpdateReason }`)                                                                                                                          |
| Library queries               | `ILibraryManager`                                                                                                                  | `FindByPath`, `GetItemById`, `GetItemList(InternalItemsQuery)`, `GetVirtualFolders`, `GetLibraryOptions`, `UpdateItemAsync`, `IsScanRunning`                                                                                     |
| Suppress watcher during moves | `ILibraryMonitor`                                                                                                                  | `ReportFileSystemChangeBeginning(path)`, `ReportFileSystemChangeComplete(path, refreshPath)`, `ReportFileSystemChanged(path)`                                                                                                    |
| Targeted refresh              | `IProviderManager`                                                                                                                 | `QueueRefresh(Guid, MetadataRefreshOptions, RefreshPriority)`, `RefreshSingleItem`, `SaveImage`                                                                                                                                  |
| Scheduled tasks               | `IScheduledTask` (`MediaBrowser.Model.Tasks`)                                                                                      | `ExecuteAsync(IProgress<double>, CancellationToken)`, `GetDefaultTriggers()`, `Key`, `Category`                                                                                                                                  |
| After-scan hook               | `ILibraryPostScanTask`                                                                                                             | `Run(IProgress<double>, CancellationToken)`                                                                                                                                                                                      |
| Admin-only API                | `MediaBrowser.Common.Api.Policies`                                                                                                 | `RequiresElevation` constant                                                                                                                                                                                                     |
| HTTP                          | `MediaBrowser.Common.Net.NamedClient` + `IHttpClientFactory`                                                                       | `NamedClient.Default`                                                                                                                                                                                                            |
| Item fields                   | `BaseItem`                                                                                                                         | `Path`, `ProviderIds`, `LockedFields`, `IsLocked`, `CommunityRating`, `CriticRating`, `OfficialRating`, `Overview`, `Tagline`, `OriginalTitle`, `ProductionYear`, `PremiereDate`, `GetUserDataKeys()`, `ReattachUserDataAsync()` |
| Filename parsing              | `Emby.Naming` (`NamingOptions`, `VideoResolver`, `EpisodePathParser`, `CleanDateTimeParser`, `StackResolver`, `ExtraRuleResolver`) | Jellyfin's own parsers                                                                                                                                                                                                           |

Hosted services (`IHostedService`) are registered through `IPluginServiceRegistrator`. Plugin REST controllers are ASP.NET Core controllers in the plugin assembly, protected with `[Authorize(Policy = Policies.RequiresElevation)]`. Both patterns will be proven by a spike at the start of Phase 2 (see §7).

---

### Plugin data location and configuration exposure (implemented in Phase 2)

- Jump Start's own data (`jumpstart.db`, `secrets.json`) lives in `<PluginConfigurationsPath>/JumpStart/`, next to Jellyfin's plugin XML files. The plugin **install** folder is replaced on every update and is never used for data.
- The standard configuration page reads and writes settings through `ApiClient.getPluginConfiguration` / `updatePluginConfiguration`, which transfer the **entire** `PluginConfiguration` object to the browser. Credentials are therefore never stored there (ADR-013).
- `Plugin.UpdateConfiguration` (virtual in `BasePlugin<T>`) clamps every posted value into its allowed range before Jellyfin saves it. The configuration accessor normalizes again on read, which covers hand-edited XML files.

## 3. How Jump Start joins the metadata pipeline

Jellyfin runs a library's metadata fetchers in the order the admin sets per library. The first remote provider that returns data fills the item; later providers only fill fields that are still empty. Jellyfin has no per-field priority.

Jump Start therefore registers **one aggregating provider per item type** named **"Jump Start"**:

```
Jellyfin ProviderManager
   └── JumpStartMovieProvider : IRemoteMetadataProvider<Movie, MovieInfo>
          └── MetadataAggregationEngine (field-level merge across enabled adapters)
                 ├── TmdbAdapter
                 ├── OmdbAdapter
                 └── ... (any enabled adapter)
```

- The aggregated result is returned to Jellyfin as one `MetadataResult<Movie>`, so Jellyfin's own merge, locked-field handling and image saving still apply.
- The admin enables "Jump Start" in the library's metadata settings (Movie, Series, Season and Episode fetchers, and the image fetchers) and moves it to the top of each list. Verified on Jellyfin 12.4: it appears in all of these lists, enabled by default. The fetcher order stays the admin's choice, so the dashboard page tells the admin to put it first. Detecting the order automatically is planned for the Phase 9 dashboard.
- Jump Start can coexist with Jellyfin's bundled TMDb provider. Below Jump Start in the order, the bundled provider only fills gaps.
- `IExternalId` implementations add IDs that neither Jellyfin core nor another installed plugin already registers (for example `Trakt`). Before registering any ID key, Phase 2 checks the keys already present through `IProviderManager.GetExternalIdInfos` so Jump Start never duplicates `Tmdb`, `Imdb`, `Tvdb` or `AniList` entries.
- Provenance and ratings are written by the aggregation engine itself while it builds the result, keyed by subject key (see ARCHITECTURE §9). No `ICustomMetadataProvider<T>` is needed. Jump Start writes only to its own database; Jellyfin persists the item.
- Movies and series get the TMDB ID in the result, so later refreshes resolve by ID instead of searching. Seasons and episodes are resolved through the series' TMDB ID plus their numbers.

### Locked fields and manual edits

Jellyfin enforces `LockedFields` and `IsLocked` when it merges a provider result, so a locked field is never overwritten. Jellyfin's `GetMetadata` call only receives lookup info (name, year, IDs), not the item, so the engine cannot read the locks first. As a consequence, provenance may record a value for a field Jellyfin then kept locked. `GET Items/{id}/Ratings` therefore also returns the item's locks: `LockedFields` maps Jellyfin's lockable fields to Jump Start's field keys (Name to Title, Cast to People; Overview, Runtime, Genres, Studios, ProductionLocations, OfficialRating and Tags by name), and `ItemLocked` is true when the whole item is locked, in which case every field counts as locked. The Ratings tab marks each such provenance row "Locked. Jellyfin kept your value, not this one." Checked live on Jellyfin 12.4 (2026-12-18): locking Name and Cast on an item returned Title and People, and locking the item returned every field.

"Preserve existing metadata" (on by default) protects unlocked fields as well. The lookup info carries the item's path and `IsAutomated`, so Jump Start reads the item with `ILibraryManager.FindByPath`. During a refresh Jellyfin starts by itself (`IsAutomated` true: library scans, the scheduled metadata refresh, and Identify, which Jellyfin also marks as automatic), Jump Start returns the item's current value for every field that already has one, and an empty cast list when the item already has people. Jellyfin's merge then changes nothing that was filled in, even in the periodic refresh, which otherwise replaces provider fields. Three exceptions:

- Ratings (`CommunityRating`, `CriticRating`) always update. Lock the field to keep your own.
- An item that was never refreshed (`DateLastRefreshed` unset) holds only what Jellyfin read from the file name, so providers replace it as usual.
- "Refresh metadata" from an item's or library's menu (`IsAutomated` false) is the administrator's request, so Jump Start returns its own values and Jellyfin's chosen mode decides what is replaced. Use it with "Replace all metadata" to correct an item after Identify kept old values.

This guards only Jump Start's result. A provider below Jump Start in the fetcher order can still fill or, in a periodic refresh, replace a field. Provenance records what Jump Start found, not what Jellyfin kept.

---

## 4. Ratings and Jellyfin's two rating fields

Jellyfin stores exactly one `CommunityRating` (float, 0–10) and one `CriticRating` (float, 0–100). This is a platform limitation.

| Jellyfin field    | Jump Start writes (configurable)            | Default                                                                       |
| ----------------- | ------------------------------------------- | ----------------------------------------------------------------------------- |
| `CommunityRating` | One provider's rating, or the Unified Score | IMDb rating; TMDB if IMDb is unavailable                                      |
| `CriticRating`    | A critic aggregate, 0–100                   | Rotten Tomatoes Tomatometer from OMDb, if available; left unchanged otherwise |

All provider ratings are kept in Jump Start's store and shown in the Jump Start dashboard. Writing them into tags or the overview would pollute user-visible data and is deliberately avoided.

---

## 5. Library synchronization after Rename + Move

Jellyfin has **no supported API to change an item's path**. Updating `BaseItem.Path` directly and saving would bypass the library's resolution logic and is not used. Jump Start lets Jellyfin rediscover the moved file through its normal resolution.

### Sequence

```
1. ILibraryMonitor.ReportFileSystemChangeBeginning(sourceFile)
   ILibraryMonitor.ReportFileSystemChangeBeginning(destinationFile)
      → Jellyfin's watcher ignores the file changes and their containing-folder events while we work.
2. SafeFileOperationService executes and verifies the move.
3. ILibraryMonitor.ReportFileSystemChangeComplete(destinationFile, refreshPath: true)
   ILibraryMonitor.ReportFileSystemChangeComplete(sourceFile,      refreshPath: true)
      → Jellyfin refreshes the affected paths. Jellyfin's implementation waits 45 seconds before dispatching each refresh.
4. Poll `ILibraryManager.FindByPath(newPath)` every 500 ms for up to 120 seconds, allowing Jellyfin's watcher delay and the targeted scan to finish. When `newPath` is in no Jellyfin library folder (for example an undo that returns a file to the inbox) and there is no watch data to carry, Jump Start does not poll, because Jellyfin will never index that file. Jellyfin still refreshes the old path by itself and removes the item there (seen live after about 110 seconds).
5. Found      → call `ILibraryManager.ReattachUserDataAsync(item)` and mark the operation `Completed`.
   Not found  → mark the operation `SyncPending`; try again on the next server start.
   The move request does not wait for steps 4–5: after 3 seconds it answers `SyncPending`, and these steps finish in the background.
```

A Jellyfin refresh failure **never** reverses a successful, verified move. The filesystem state and the Jellyfin state are recovered independently.

### Duplicate entries and watched state

- Because the source folder is rescanned, Jellyfin removes the old item when its file is gone. The destination scan adds the new item. Duplicates come from scanning the destination before the source is rescanned, so both folders are reported in one step.
- For movies and episodes, `BaseItem.GetUserDataKeys()` includes keys built from provider IDs. Jellyfin's `ReattachUserDataAsync` uses the supported user-data reattachment path after a matching item is found. On 2026-12-08, a generated movie with a local NFO carrying TMDb 603 was marked watched, moved through the executor, rediscovered, and retained `Played=true` / `PlayCount=1`. A control item without provider IDs became unwatched because the old and new items had no shared user-data key; watched-state continuity is therefore only verified when Jellyfin can match a provider ID. Cross-volume `KeepSource` retains the original file, so detached user data may not be available to reattach; watched-state behavior for that case needs its own check. For items without a shared provider ID, Jump Start now snapshots every user's watch data before the move and merges it into the rediscovered item afterwards (owner's choice, 2026-12-17); see [WATCHED_STATE_CONTINUITY.md](WATCHED_STATE_CONTINUITY.md). On 2026-12-18 the check was repeated live on Jellyfin 12.4 with a generated movie that has no provider ID: it was marked watched, organized through the executor into a new folder and name, and Jellyfin's new item at the new path had `Played=true` / `PlayCount=1`. Undoing the move brought the file back and the original item was watched again.
- The **preferred automatic workflow** avoids the problem entirely: new files land in an **inbox folder outside the libraries** and are moved into the library already named correctly. Jellyfin then sees each file once, at its final path.

---

## 6. Detecting new media

| Trigger                                 | Mechanism                                                                                                          | Verified |
| --------------------------------------- | ------------------------------------------------------------------------------------------------------------------ | -------- |
| File lands in a configured inbox folder | Jump Start's own `FileSystemWatcher` plus a periodic safety scan (default every 10 minutes), with stability checks | .NET BCL |
| Item added to a Jellyfin library        | `ILibraryManager.ItemAdded`                                                                                        | Yes      |
| Scheduled maintenance                   | `IScheduledTask` ("Jump Start: Organize library", "Jump Start: Refresh ratings")                                   | Yes      |
| After a library scan                    | `ILibraryPostScanTask` (queues new items; never blocks the scan)                                                   | Yes      |

The inbox watcher is implemented (`InboxWatcherService`), and so is `ItemAdded` (`LibraryItemAddedListener`, off by default with `EnableLibraryItemPlanning`). Both only prepare a plan for approval. The scheduled task that exists is "Plan the inbox"; the two named above and the post-scan task are not built.

Event handlers only enqueue work. Processing happens on Jump Start's bounded background queues, never inside Jellyfin's event thread.

---

## 7. Phase 2 spike: verify before building on it

Run on 2026-12-07 against a local **Jellyfin 12.4.0** server (portable build, `scripts/dev-server.sh`) with plugin build 0.1.0.0.

| #   | Spike                                                                                                              | Result                                                                                                                                                                                                                      |
| --- | ------------------------------------------------------------------------------------------------------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| S1  | Plugin loads; config page served from embedded resource; sidebar entry                                             | ✅ `Loaded plugin: Jump Start 0.1.0.0`, status **Active**; `/web/ConfigurationPages?enableInMainMenu=true` lists `JumpStart` with icon `auto_fix_high`; `/web/ConfigurationPage?name=JumpStart` returns the page (HTTP 200) |
| S2  | Controller under `/JumpStart/…` with `RequiresElevation`                                                           | ✅ no token **401**, non-admin user **403** (GET and PUT), admin **200/204**                                                                                                                                                |
| S3  | `IHostedService` registered through `IPluginServiceRegistrator` runs                                               | ✅ `Jump Start database ready … (schema version 0)` logged on every start                                                                                                                                                   |
| S4  | `Microsoft.Data.Sqlite` compiled with `ExcludeAssets=runtime` uses the server's copy                               | ✅ database created and reopened; no load errors                                                                                                                                                                            |
| S5  | `ReportFileSystemChangeComplete(file, true)` triggers a targeted refresh through `JellyfinFileLibrarySynchronizer` | ✅ Observed the affected movie/source paths refresh on Jellyfin 12.4.0; an operation that exceeded its first wait stayed `SyncPending` and the background startup retry completed its journal                               |
| S6  | Moved movie keeps watched state through `ReattachUserDataAsync`                                                    | ✅ With shared TMDb ID 603, watched state remained `Played=true` and `PlayCount=1`; no-provider-ID control did not retain it                                                                                                |

Additional findings:

- Jellyfin **12 refuses to start without FFmpeg** (`FfmpegException: Failed to find valid ffmpeg`). The dev server uses the official portable `jellyfin-ffmpeg` 8.1.
- `PluginConfigurationsPath` resolves to `<data dir>/plugins/configurations`, so Jump Start data lives in `<data dir>/plugins/configurations/JumpStart/`.
- A plugin copied by hand into `plugins/<folder>/` loads without `meta.json`; Jellyfin writes one itself (with `targetAbi` set to the running server version).
- Enums are serialized as **strings** in plugin configuration and in Jump Start API responses.
- Posting `MinimumConfidence = 5` through Jellyfin's standard configuration endpoint stores **60**, which confirms `UpdateConfiguration` normalization.
- A stored credential did not appear in the plugin configuration JSON, the Jellyfin logs or any API response; `secrets.json` had mode `600`.

## 8. Distribution

### Package format (verified)

The official `Fanart` 15.0.0.0 package from `repo.jellyfin.org` was downloaded and inspected:

- A ZIP containing `meta.json` and the plugin DLL(s).
- The manifest `checksum` is the **MD5 of the ZIP** (`bbe8ea54bc956933b238388b0a78b9ce`, confirmed locally).
- `meta.json` fields: `category`, `changelog`, `description`, `guid`, `imageUrl`, `name`, `overview`, `owner`, `targetAbi`, `timestamp`, `version`.

### Repository manifest

A plugin repository is a JSON array of plugin entries. Each entry has `guid`, `name`, `description`, `overview`, `owner`, `category`, `imageUrl` and a `versions` array of `{ version, changelog, targetAbi, sourceUrl, checksum, timestamp }`.

### Strategy

1. **Custom repository (1.0):** `manifest.json` published on GitHub Pages from this repository. Users add the URL under _Dashboard → Plugins → Repositories_. `sourceUrl` points to the GitHub Release ZIP. The manifest is updated by the release workflow **only after** the ZIP is uploaded and its checksum recomputed from the uploaded asset.
2. **Official repository (later):** inclusion in `repo.jellyfin.org` requires acceptance by the Jellyfin team and is not assumed.

A GitHub Release alone does **not** make a plugin discoverable in Jellyfin; the manifest is required.

**Checked on Jellyfin 12.4 (2026-12-18):** a package and manifest written by `scripts/release_tools.py` were served from a local address and added under Repositories. The catalog listed Jump Start, the install accepted the MD5, Jellyfin saved the plugin as `plugins/Jump Start_0.1.0.0/` with `JumpStart.dll`, `meta.json` and the icon from `imageUrl`, and after a restart the plugin was Active.

### Versioning

Git tags use SemVer `vMAJOR.MINOR.PATCH`. Jellyfin uses four-part versions, so `v0.1.0` becomes plugin version `0.1.0.0`. The same value is written to `Directory.Build.props`, `build.yaml`, `meta.json`, the manifest and `CHANGELOG.md`; the release workflow fails if they differ.
