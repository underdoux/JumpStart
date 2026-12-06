# Jellyfin Integration and SDK Compatibility Report

**Last verified:** 2026-12-07 against the Jellyfin 12.4.0 NuGet packages.

Every interface named in this document was confirmed by loading the published assemblies (`MediaBrowser.Controller.dll`, `MediaBrowser.Model.dll`, `MediaBrowser.Common.dll`, `Emby.Naming.dll`) with `System.Reflection.MetadataLoadContext` and listing their public members. Nothing here comes from memory or blog posts alone. If an interface is not listed, Jump Start does not rely on it.

---

## 1. Target platform

| Item | Value | Evidence |
|---|---|---|
| Jellyfin server line | **12.x** (12.0.0 released 2026-09-08; latest 12.4 released 2026-10-26) | NuGet registration dates; GitHub release `v12.4` |
| Target framework | **net10.0** | `Jellyfin.Controller.12.4.0.nuspec` → `<group targetFramework="net10.0">` |
| Local SDK | .NET SDK 10.0.404 | `dotnet --list-sdks` |
| Plugin ABI | `targetAbi: 12.0.0.0` | Official 12.x plugins publish `12.0.0.0` or `12.1.0.0` in `repo.jellyfin.org/files/plugin/manifest.json` |
| Packages referenced | `Jellyfin.Controller`, `Jellyfin.Model`, `Jellyfin.Naming` | All published at 12.0.0 … 12.4.0 |

### Compile-against version

Jump Start compiles against **12.0.0**, the lowest supported 12.x release, and declares `targetAbi 12.0.0.0`. Compiling against 12.4 would let us accidentally call an API that 12.0–12.3 users do not have. A CI compatibility job also builds against the newest 12.x package to catch upcoming breaks early.

### Why not 10.11

Jellyfin 12.0 retargeted to .NET 10 and changed several plugin-facing interfaces; plugins built for 10.11 do not load on 12.0 ([Jellyfin 12.0 release post](https://jellyfin.org/posts/jellyfin-release-12.0/)). New work should target the current line. Supporting 10.11 too would need a second build with a different framework and is not planned.

### The official template is behind

`jellyfin/jellyfin-plugin-template` still references `Jellyfin.Controller 10.11.5` and `net9.0` as of 2026-12-07. Jump Start takes its structure (embedded config page, `build.yaml`, analyzers) but not its versions.

---

## 2. Verified extension points

| Need | Interface / type (namespace) | Verified members |
|---|---|---|
| Plugin entry + config | `BasePlugin<TConfig>` (`MediaBrowser.Common.Plugins`) | `Configuration`, `SaveConfiguration()`, `ConfigurationChanged`, `DataFolderPath` |
| Dashboard pages | `IHasWebPages`, `PluginPageInfo` (`MediaBrowser.Model.Plugins`) | `Name`, `DisplayName`, `EmbeddedResourcePath`, `EnableInMainMenu`, `MenuSection`, `MenuIcon` |
| DI registration | `IPluginServiceRegistrator` (`MediaBrowser.Controller.Plugins`) | `RegisterServices(IServiceCollection, IServerApplicationHost)` |
| Metadata providers | `IRemoteMetadataProvider<TItem, TLookup>` | `GetMetadata(TLookup, CancellationToken)`, `GetSearchResults(TLookup, CancellationToken)` |
| Image providers | `IRemoteImageProvider` | `GetSupportedImages`, `GetImages`, `GetImageResponse`, `Supports` |
| Post-merge hook | `ICustomMetadataProvider<TItem>` | `FetchAsync(TItem, MetadataRefreshOptions, CancellationToken)` |
| Provider order | `IHasOrder` | `Order` |
| External IDs | `IExternalId`, `IExternalUrlProvider` | `ProviderName`, `Key`, `Type`, `Supports`; `GetExternalUrls(BaseItem)` |
| Lookup types | `MovieInfo`, `SeriesInfo`, `SeasonInfo`, `EpisodeInfo` (all `ItemLookupInfo`) | `Name`, `OriginalTitle`, `Path`, `Year`, `IndexNumber`, `ParentIndexNumber`, `ProviderIds`, `MetadataLanguage`, `PremiereDate` |
| Library events | `ILibraryManager` | events `ItemAdded`, `ItemUpdated`, `ItemRemoved` (`ItemChangeEventArgs { Item, Parent, UpdateReason }`) |
| Library queries | `ILibraryManager` | `FindByPath`, `GetItemById`, `GetItemList(InternalItemsQuery)`, `GetVirtualFolders`, `GetLibraryOptions`, `UpdateItemAsync`, `IsScanRunning` |
| Suppress watcher during moves | `ILibraryMonitor` | `ReportFileSystemChangeBeginning(path)`, `ReportFileSystemChangeComplete(path, refreshPath)`, `ReportFileSystemChanged(path)` |
| Targeted refresh | `IProviderManager` | `QueueRefresh(Guid, MetadataRefreshOptions, RefreshPriority)`, `RefreshSingleItem`, `SaveImage` |
| Scheduled tasks | `IScheduledTask` (`MediaBrowser.Model.Tasks`) | `ExecuteAsync(IProgress<double>, CancellationToken)`, `GetDefaultTriggers()`, `Key`, `Category` |
| After-scan hook | `ILibraryPostScanTask` | `Run(IProgress<double>, CancellationToken)` |
| Admin-only API | `MediaBrowser.Common.Api.Policies` | `RequiresElevation` constant |
| HTTP | `MediaBrowser.Common.Net.NamedClient` + `IHttpClientFactory` | `NamedClient.Default` |
| Item fields | `BaseItem` | `Path`, `ProviderIds`, `LockedFields`, `IsLocked`, `CommunityRating`, `CriticRating`, `OfficialRating`, `Overview`, `Tagline`, `OriginalTitle`, `ProductionYear`, `PremiereDate`, `GetUserDataKeys()`, `ReattachUserDataAsync()` |
| Filename parsing | `Emby.Naming` (`NamingOptions`, `VideoResolver`, `EpisodePathParser`, `CleanDateTimeParser`, `StackResolver`, `ExtraRuleResolver`) | Jellyfin's own parsers |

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
   └── JumpStartMovieProvider : IRemoteMetadataProvider<Movie, MovieInfo>, IHasOrder
          └── MetadataAggregationEngine (field-level merge across enabled adapters)
                 ├── TmdbAdapter
                 ├── OmdbAdapter
                 └── ... (any enabled adapter)
```

- The aggregated result is returned to Jellyfin as one `MetadataResult<Movie>`, so Jellyfin's own merge, locked-field handling and image saving still apply.
- The admin enables "Jump Start" in the library's metadata settings and moves it to the top of the fetcher list. The dashboard detects when it is not first and says so.
- Jump Start can coexist with Jellyfin's bundled TMDb provider. Below Jump Start in the order, the bundled provider only fills gaps.
- `IExternalId` implementations add IDs that neither Jellyfin core nor another installed plugin already registers (for example `Trakt`). Before registering any ID key, Phase 2 checks the keys already present through `IProviderManager.GetExternalIdInfos` so Jump Start never duplicates `Tmdb`, `Imdb`, `Tvdb` or `AniList` entries.
- An `ICustomMetadataProvider<T>` runs after the merge to record provenance and update the ratings store. It writes only to Jump Start's database.

### Locked fields and manual edits

Before returning data, the engine reads `BaseItem.LockedFields` and `IsLocked`. Locked fields are never proposed. Jellyfin enforces this too, but checking first keeps provenance records accurate.

---

## 4. Ratings and Jellyfin's two rating fields

Jellyfin stores exactly one `CommunityRating` (float, 0–10) and one `CriticRating` (float, 0–100). This is a platform limitation.

| Jellyfin field | Jump Start writes (configurable) | Default |
|---|---|---|
| `CommunityRating` | One provider's rating, or the Unified Score | IMDb rating; TMDB if IMDb is unavailable |
| `CriticRating` | A critic aggregate, 0–100 | Rotten Tomatoes Tomatometer from OMDb, if available; left unchanged otherwise |

All provider ratings are kept in Jump Start's store and shown in the Jump Start dashboard. Writing them into tags or the overview would pollute user-visible data and is deliberately avoided.

---

## 5. Library synchronization after Rename + Move

Jellyfin has **no supported API to change an item's path**. Updating `BaseItem.Path` directly and saving would bypass the library's resolution logic and is not used. Jump Start lets Jellyfin rediscover the moved file through its normal resolution.

### Sequence

```
1. ILibraryMonitor.ReportFileSystemChangeBeginning(sourceDir)
   ILibraryMonitor.ReportFileSystemChangeBeginning(destinationDir)
      → Jellyfin's watcher ignores these paths while we work.
2. SafeFileOperationService executes and verifies the move.
3. ILibraryMonitor.ReportFileSystemChangeComplete(destinationDir, refreshPath: true)
   ILibraryMonitor.ReportFileSystemChangeComplete(sourceDir,      refreshPath: true)
      → Jellyfin rescans only these folders.
4. Poll ILibraryManager.FindByPath(newPath) with backoff (default up to 5 minutes).
5. Found      → journal state Synced; QueueRefresh(item) only if metadata is missing.
   Not found  → journal state SyncPending; retried by the maintenance task;
                shown in the dashboard with a "Rescan folder" action.
```

A Jellyfin refresh failure **never** reverses a successful, verified move. The filesystem state and the Jellyfin state are recovered independently.

### Duplicate entries and watched state

- Because the source folder is rescanned, Jellyfin removes the old item when its file is gone. The destination scan adds the new item. Duplicates come from scanning the destination before the source is rescanned, so both folders are reported in one step.
- For movies and episodes, `BaseItem.GetUserDataKeys()` includes keys built from provider IDs. A moved item that resolves to the same IMDb/TMDB/TVDB ID should pick up the same watched state. **This is a design expectation, not a verified fact.** It is a mandatory integration test (Phase 12) on a real Jellyfin 12 server. If it fails, the fallback is to read and restore user data through `IUserDataManager` around the move.
- The **preferred automatic workflow** avoids the problem entirely: new files land in an **inbox folder outside the libraries** and are moved into the library already named correctly. Jellyfin then sees each file once, at its final path.

---

## 6. Detecting new media

| Trigger | Mechanism | Verified |
|---|---|---|
| File lands in a configured inbox folder | Jump Start's own `FileSystemWatcher` plus a periodic safety scan (default every 10 minutes), with stability checks | .NET BCL |
| Item added to a Jellyfin library | `ILibraryManager.ItemAdded` | Yes |
| Scheduled maintenance | `IScheduledTask` ("Jump Start: Organize library", "Jump Start: Refresh ratings") | Yes |
| After a library scan | `ILibraryPostScanTask` (queues new items; never blocks the scan) | Yes |

Event handlers only enqueue work. Processing happens on Jump Start's bounded background queues, never inside Jellyfin's event thread.

---

## 7. Phase 2 spike: verify before building on it

Each item below is believed to work, but it must be shown working on a running Jellyfin 12 server before features depend on it.

| # | Spike | Pass condition |
|---|---|---|
| S1 | Plugin loads; config page renders from embedded resource; `EnableInMainMenu` shows a sidebar entry | Visible in dashboard |
| S2 | Plugin controller under `/JumpStart/…` with `RequiresElevation` | 401/403 for non-admin, 200 for admin |
| S3 | `IHostedService` registered through `IPluginServiceRegistrator` starts and stops cleanly | Log lines on start/stop |
| S4 | `Microsoft.Data.Sqlite` compiled with `ExcludeAssets=runtime` uses the server's copy (10.0.14) at runtime | DB opens; no load errors |
| S5 | `ReportFileSystemChangeComplete(dir, true)` triggers a targeted scan that adds a newly placed file | Item appears without full scan |
| S6 | Moved movie keeps watched state | User data intact after move |

**Blocker:** Docker is not installed in the current development environment, so S1–S6 cannot run yet. Options: install Docker Desktop with WSL integration, or install the Jellyfin 12 server package directly in WSL. This needs the owner's approval.

---

## 8. Distribution

### Package format (verified)

The official `Fanart` 15.0.0.0 package from `repo.jellyfin.org` was downloaded and inspected:

- A ZIP containing `meta.json` and the plugin DLL(s).
- The manifest `checksum` is the **MD5 of the ZIP** (`bbe8ea54bc956933b238388b0a78b9ce`, confirmed locally).
- `meta.json` fields: `category`, `changelog`, `description`, `guid`, `imageUrl`, `name`, `overview`, `owner`, `targetAbi`, `timestamp`, `version`.

### Repository manifest

A plugin repository is a JSON array of plugin entries. Each entry has `guid`, `name`, `description`, `overview`, `owner`, `category`, `imageUrl` and a `versions` array of `{ version, changelog, targetAbi, sourceUrl, checksum, timestamp }`.

### Strategy

1. **Custom repository (1.0):** `manifest.json` published on GitHub Pages from this repository. Users add the URL under *Dashboard → Plugins → Repositories*. `sourceUrl` points to the GitHub Release ZIP. The manifest is updated by the release workflow **only after** the ZIP is uploaded and its checksum recomputed from the uploaded asset.
2. **Official repository (later):** inclusion in `repo.jellyfin.org` requires acceptance by the Jellyfin team and is not assumed.

A GitHub Release alone does **not** make a plugin discoverable in Jellyfin; the manifest is required.

### Versioning

Git tags use SemVer `vMAJOR.MINOR.PATCH`. Jellyfin uses four-part versions, so `v0.1.0` becomes plugin version `0.1.0.0`. The same value is written to `Directory.Build.props`, `build.yaml`, `meta.json`, the manifest and `CHANGELOG.md`; the release workflow fails if they differ.
