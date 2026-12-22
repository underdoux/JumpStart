# Provider Analysis

**Last reviewed:** 2026-12-07. Provider terms and limits change without notice. Each adapter reads live rate-limit headers instead of hard-coding the numbers below, and this document is re-checked before every minor release.

## 1. Principles

1. **User-supplied credentials only.** Jump Start ships no API keys. Shared keys in an open-source repository leak, and several providers license keys per project or per user.
2. **Official APIs or official datasets only.** No HTML scraping in 1.0. If a scraper is ever added, it is an isolated, disabled-by-default adapter with its own legal review.
3. **Attribution.** The Settings tab has a **Data sources and credits** section with each provider's notice: TMDB's "This product uses the TMDB API but is not endorsed or certified by TMDB", IMDb's "Information courtesy of IMDb (https://www.imdb.com). Used with permission.", OMDb's CC BY-NC 4.0 license, and links to TheTVDB, Trakt, AniList and Fanart.tv. The README repeats the TMDB, IMDb and OMDb notices. TMDB's terms also ask for one of its approved logos in that section; the logo file is not in the repository yet, because the build environment cannot reach themoviedb.org.
4. **Respect limits.** Per-provider token-bucket rate limiter, `Retry-After` honored, exponential backoff with jitter, response cache.
5. **Non-commercial.** Jump Start is a free, non-commercial open-source plugin. Several sources below are licensed only for that use. The README states that users are responsible for complying with each provider's terms in their own deployment.

## 2. Comparison matrix

| Provider                     | Access             | Auth                                                                 | Published limit                                               | License / terms (summary)                                                                         | Movies      | Series / episodes                        | Anime   | Ratings                                                | Artwork                              | IDs                     | Phase                            |
| ---------------------------- | ------------------ | -------------------------------------------------------------------- | ------------------------------------------------------------- | ------------------------------------------------------------------------------------------------- | ----------- | ---------------------------------------- | ------- | ------------------------------------------------------ | ------------------------------------ | ----------------------- | -------------------------------- |
| **TMDB**                     | REST v3            | API key or v4 read token (user's)                                    | Not fixed; legacy 40 req/10 s was retired, 429 on abuse       | Free for non-commercial use with attribution; commercial needs a contract                         | ✅ full     | ✅ full                                  | partial | TMDB vote avg + count                                  | ✅ posters, backdrops, logos, stills | IMDb, TVDB, Wikidata    | **4**                            |
| **OMDb**                     | REST               | API key (user's)                                                     | Free key 1,000 req/day; Patreon keys higher                   | CC BY-NC 4.0 data (confirmed on omdbapi.com, 2026-12-07)                                          | ✅          | ✅ basic                                 | ❌      | **IMDb rating + votes, Rotten Tomatoes %, Metacritic** | poster (Patreon)                     | IMDb                    | **4**                            |
| **IMDb datasets**            | Daily TSV download | None                                                                 | n/a (bulk)                                                    | Personal and non-commercial use; no republishing; IMDb may withdraw permission                    | basic       | basic                                    | ❌      | **IMDb rating + votes** (`title.ratings.tsv.gz`)       | ❌                                   | IMDb                    | **4 (optional)**                 |
| **TVDB v4**                  | REST               | Project key + **user subscriber PIN**, or negotiated project license | Not published                                                 | Per-project keys; users of open-source apps typically need a $12/yr subscription PIN; attribution | partial     | ✅ best numbering (aired, DVD, absolute) | partial | community                                              | ✅                                   | IMDb, TMDB              | **10**                           |
| **Trakt**                    | REST               | Client ID (user's own app)                                           | 500 GET / 5 min per bucket (Standard apps); read live headers | API terms; new apps require GitHub-verified developer account (deadline 2027-01-01)               | ✅          | ✅                                       | partial | Trakt rating + votes, watchers                         | ❌                                   | IMDb, TMDB, TVDB, Trakt | **10**                           |
| **AniList**                  | GraphQL            | None for public reads                                                | 90 req/min nominal, **currently degraded to 30**              | API terms; no key for read-only                                                                   | anime films | ✅ anime                                 | ✅ best | AniList mean score                                     | covers, banners                      | AniList, MAL            | **10** (earlier if anime demand) |
| **Fanart.tv**                | REST               | Project key + optional personal key (user's)                         | Not published                                                 | Attribution                                                                                       | ✅ art      | ✅ art                                   | partial | ❌                                                     | ✅ logos, clear art, banners, disc   | TMDB/TVDB keyed         | **10**                           |
| **MyAnimeList**              | REST v2            | Client ID (user's)                                                   | Not published                                                 | MAL API license agreement                                                                         | ❌          | anime                                    | ✅      | MAL score                                              | covers                               | MAL                     | Evaluate (P2)                    |
| **Wikidata**                 | SPARQL / REST      | None                                                                 | Fair-use query limits                                         | CC0 data                                                                                          | IDs         | IDs                                      | IDs     | ❌                                                     | ❌                                   | ✅ cross-ID mapping     | Evaluate (P2)                    |
| Rotten Tomatoes / Metacritic | —                  | —                                                                    | —                                                             | No authorized public API                                                                          | —           | —                                        | —       | via OMDb only                                          | —                                    | —                       | via OMDb                         |

### Key conclusions

- **TMDB is the primary backbone** (movies, series, people, artwork, ID cross-references) and is required for 1.0.
- **IMDb ratings** come from OMDb (simple, rate-limited) or, optionally, IMDb's official non-commercial dataset (no per-request limit, ~daily freshness, larger download). Both are user-enabled. **There is no unrestricted official IMDb rating API, and Jump Start does not scrape imdb.com.**
- **Rotten Tomatoes and Metacritic** are available only through OMDb's `Ratings` array. There is no authorized direct source; Jump Start does not scrape them.
- **TVDB** is the best source for alternative episode orderings, but its licensing makes it opt-in, requiring the user's subscriber PIN or a negotiated key. If TVDB is not configured, TMDB's episode groups are the fallback for alternative orderings. Built in Phase 10 (`Providers/Tvdb/`) for series and episode text, dates, runtimes and status, looked up by the TheTVDB IDs TMDB supplies; sign-in with the user's key and optional PIN, token kept in memory 24 hours, answers cached 24 hours. Alternative and absolute orderings are not used yet.
- **Trakt** adds community ratings, but its developer program is tightening (verified developer accounts, paid premium tier). It is valuable, not critical. Built in Phase 10 as a ratings-only adapter (`Providers/Trakt/`): rating and votes for movies, series and episodes, looked up by IMDb ID (TMDB ID for movies and series without one), client ID in the `trakt-api-key` header, answers cached 24 hours.
- **AniList** is the anime source of choice: free, keyless reads and rich relations, but the currently degraded rate limit (30/min) requires aggressive caching. Built in Phase 10 for scores only (`Providers/AniList/`): off by default, matched by name and year to the TMDB record because AniList has no TMDB or IMDb ID, one request per 2 s, answers cached 7 days.
- **Fanart.tv** fills the image kinds TMDB lacks (banners, clear art, discs, more logos). Built in Phase 10 as an image-only adapter (`Providers/FanartTv/`): movies by TMDB or IMDb ID, series by TheTVDB ID, project key plus optional personal key added to the address only at send time, answers cached 3 days, images only from `assets.fanart.tv` over HTTPS.

## 3. Adapter contract

Every adapter implements the same interfaces in `JumpStart.Core`, so the aggregation engine never references a concrete provider.

```csharp
public interface IMetadataSourceAdapter
{
    MetadataSource Source { get; }   // e.g. MetadataSource.Tmdb
    bool IsConfigured { get; }       // credentials present and adapter enabled

    Task<IReadOnlyList<MatchCandidate>> SearchAsync(MediaQuery query, CancellationToken ct);
    Task<string?> FindIdAsync(MediaKind kind, ExternalIds ids, CancellationToken ct);   // cross-ID lookup, e.g. IMDb → TMDB
    Task<ProviderRecord?> GetDetailsAsync(string providerItemId, MediaQuery query, CancellationToken ct);
    Task<ConnectionTestResult> TestConnectionAsync(CancellationToken ct);
}

public interface IRatingSourceAdapter
{
    MetadataSource Source { get; }
    bool IsConfigured { get; }
    Task<IReadOnlyList<ProviderRating>> GetRatingsAsync(MediaKind kind, ExternalIds ids, CancellationToken ct);
}
```

- For seasons and episodes, `providerItemId` is the **series** ID; the season and episode numbers come from `MediaQuery`.
- An adapter that cannot answer (not configured, quota exhausted, outage after retries) throws `ProviderUnavailableException`; the engine treats that adapter as absent for this request and carries on with the rest.
- Planned in Phase 4 but dropped as unneeded: `ProviderCapabilities` (the field priority policy already says which provider supplies which field) and `ProviderRef` (a plain ID string is enough).
- `ProviderRecord` is a **normalized** model (titles, dates, people, images, IDs). Provider-specific JSON never leaves the adapter.
- Adapters report health (last success, last error, remaining quota) to `ProviderHealthMonitor`.
- Each adapter owns its typed `HttpClient` with a fixed base address, HTTPS only.

## 4. Default field priorities (user-editable)

| Field                              | Default order                     |
| ---------------------------------- | --------------------------------- |
| Movie title, original title        | TMDB → OMDb                       |
| Series title                       | TMDB → TVDB                       |
| Overview, tagline                  | TMDB → TVDB → OMDb                |
| Release / first-air date           | TMDB → TVDB → OMDb                |
| Genres, studios, countries         | TMDB → TVDB                       |
| Cast and crew                      | TMDB → TVDB                       |
| Poster, backdrop                   | TMDB → Fanart.tv                  |
| Logo, clear art, banner            | Fanart.tv → TMDB                  |
| Episode title, numbering, air date | TVDB → TMDB                       |
| Anime titles, synopsis, numbering  | AniList → TMDB                    |
| Official rating (certification)    | TMDB (in metadata country) → OMDb |
| IMDb rating                        | IMDb dataset → OMDb               |
| TMDB rating                        | TMDB                              |
| Trakt rating                       | Trakt                             |

## 5. Unified Score

### Inputs

For each provider _i_ that has a rating for the item:

- `r_i` raw score with maximum `max_i`; normalized `s_i = 10 · r_i / max_i` (Rotten Tomatoes 87% → 8.7; Metacritic 74 → 7.4).
- `v_i` vote count (if the provider reports none, as for critic aggregates, the Bayesian step is skipped for it).
- `w_i` user weight (defaults: IMDb 0.40, TMDB 0.35, Trakt 0.25; others 0).

### Bayesian adjustment per provider

Low-vote ratings are pulled toward a prior so 9.8 from 12 votes does not outrank 8.5 from 250,000:

```
adj_i = (v_i / (v_i + m_i)) · s_i + (m_i / (v_i + m_i)) · C_i
```

- `m_i` = confidence threshold in votes (configurable; defaults IMDb 1000, TMDB 100, Trakt 100).
- `C_i` = prior mean on the 0–10 scale (configurable; default 6.5 for all providers). These defaults are tuning choices, not published statistics, and the dashboard labels them as such.

### Weighted combination

```
Unified = Σ (w_i · adj_i) / Σ w_i      over providers that HAVE a rating
```

- Missing ratings are **excluded** and the remaining weights are renormalized. They are never treated as zero.
- If the available weight `Σ w_i` is below 0.5 of the configured total, the Unified Score is reported as **"insufficient data"** rather than a misleading number.
- The dashboard shows each input (raw, normalized, votes, adjusted, weight) next to the result, so every Unified Score can be reproduced by hand.
- The Unified Score never replaces a provider's original rating. It is written to Jellyfin's `CommunityRating` only if the user chooses that option.

## 6. Caching and retention

| Data                       | Default TTL                                                                                                   | Notes                                                                                                                          |
| -------------------------- | ------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------ |
| Movie/series details       | 7 days                                                                                                        | Fetched again on a refresh started from the dashboard                                                                          |
| Season and episode details | 3 days; 30 days when the series has ended or was canceled                                                     | Fetched again on a refresh started from the dashboard                                                                          |
| Ratings                    | 24 hours                                                                                                      |                                                                                                                                |
| Search results             | 24 hours                                                                                                      | Keyed by normalized query                                                                                                      |
| Artwork URLs               | 30 days                                                                                                       | Images themselves are saved by Jellyfin, not cached by Jump Start                                                              |
| IMDb dataset               | Re-downloaded at most daily (scheduled task at 04:00; skipped when the stored file is less than 20 hours old) | Stored in two SQLite table slots (title ID → rating, votes); a new file replaces the old one only after its last row is stored |

Cache entries are deleted when a provider is disabled. Size cap (default 200 MB) with least-recently-used eviction.

**Implemented:** search 24 h, movie/series details 7 days, season and episode details 3 days or 30 days for an ended series, OMDb responses (ratings included) 24 h; size cap with least-recently-used eviction. Artwork URLs are part of the cached details response. Further details (2026-12-18):

- **Ended series.** Whether a series has ended comes from its TMDB details (status `Ended` or `Canceled`), read through the same cache entry as the series itself. If TMDB has no series details, the short lifetime applies.
- **Refresh from the dashboard.** Jellyfin marks a refresh that a person starts from the dashboard as not automated (`ItemLookupInfo.IsAutomated = false`), in every refresh mode. A provider cannot see which mode was chosen, so Jump Start skips the cached search, details and OMDb responses for any such refresh, and stores the fresh responses for later lookups. The ID lookup (`find`) and the series status used for the cache lifetime still come from the cache, so refreshing a series does not fetch the series once per episode. Refreshing a whole library this way can use up OMDb's daily quota; OMDb is then paused until the quota resets, as for any quota error.
- **Disabled provider.** When the server starts and each time the settings are saved, the cached responses of TMDB or OMDb are deleted if that provider is turned off (`ProviderCachePurgeService`). The IMDb ratings file is not part of this cache.

## 7. Sources

- TMDB: [API Terms of Use](https://www.themoviedb.org/api-terms-of-use), [developer FAQ](https://developer.themoviedb.org/docs/faq)
- TVDB: [v4 API repository](https://github.com/thetvdb/v4-api), [API information](https://thetvdb.com/api-information), [support FAQ](https://support.thetvdb.com/kb/faq.php?id=62)
- Trakt: [rate limiting](https://developer.trakt.tv/docs/rate-limiting), [developer updates discussion](https://github.com/trakt/trakt-api/discussions/1031)
- AniList: [rate limiting](https://docs.anilist.co/guide/rate-limiting)
- IMDb: [non-commercial datasets](https://developer.imdb.com/non-commercial-datasets), [Help Center: using IMDb data](https://help.imdb.com/article/imdb/general-information/can-i-use-imdb-data-in-my-software/G5JTRESSHJBBHTGX)
- OMDb: [omdbapi.com](https://www.omdbapi.com/) (license CC BY-NC 4.0 and free-tier limit of 1,000 requests/day, confirmed 2026-12-07)

## 8. Metadata quality score

The quality score (PRD M-13) shows how complete an item's metadata is in Jellyfin, from 0 to 100. It is the share of the weighted checks the item passes, rounded to a whole number; a missing check counts as zero. Seasons are not scored.

| Check                                               | Movie or series | Episode |
| --------------------------------------------------- | --------------- | ------- |
| Title                                               | 10              | 20      |
| Overview                                            | 15              | 25      |
| Primary image (poster; an episode's thumbnail)      | 15              | 20      |
| TMDB, IMDb or TheTVDB ID                            | 15              | 15      |
| Release or air date (a production year also counts) | 10              | 20      |
| At least one genre                                  | 10              | —       |
| Backdrop                                            | 10              | —       |
| Community rating                                    | 5               | —       |
| Logo                                                | 5               | —       |
| Age (official) rating                               | 5               | —       |

Missing checks are listed in the order of this table, so the most important comes first. The checks read only what Jellyfin stores on the item itself, so scoring a whole library needs one query; cast and crew are not checked because they would need one more query per item. The score reads Jellyfin's data whatever filled it, Jump Start or another provider.

### Fetching missing images

The report also counts the incomplete items that lack a poster, backdrop or logo (an episode: its thumbnail). **Fetch missing images** sends `POST /JumpStart/Metadata/Artwork/FillMissing?approved=true` (with the same `kind` as the report), which queues a low-priority Jellyfin refresh for each such item, least complete first and at most 200 per request. The refresh runs no metadata providers (`MetadataRefreshMode.None`), runs every image provider (`ImageRefreshMode.FullRefresh`) and replaces no image, so Jellyfin downloads only the image types the item lacks; which providers it asks and in what order follows the library's settings, with Jump Start (TMDB and Fanart.tv) among them. A series refresh also visits its seasons and episodes, as Jellyfin's own refresh does. No media file moves. If the library is set to save artwork into media folders, Jellyfin writes the new images next to the videos; the confirmation dialog says so.
