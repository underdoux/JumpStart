# Provider Analysis

**Last reviewed:** 2026-12-07. Provider terms and limits change without notice. Each adapter reads live rate-limit headers instead of hard-coding the numbers below, and this document is re-checked before every minor release.

## 1. Principles

1. **User-supplied credentials only.** Jump Start ships no API keys. Shared keys in an open-source repository leak, and several providers license keys per project or per user.
2. **Official APIs or official datasets only.** No HTML scraping in 1.0. If a scraper is ever added, it is an isolated, disabled-by-default adapter with its own legal review.
3. **Attribution.** Required attributions (TMDB logo and notice, TVDB link, and so on) appear on the dashboard's _About & Credits_ page (Phase 9). Until then, the dashboard's Providers section shows the TMDB notice and the OMDb license as text.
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
- **TVDB** is the best source for alternative episode orderings, but its licensing makes it opt-in, requiring the user's subscriber PIN or a negotiated key. If TVDB is not configured, TMDB's episode groups are the fallback for alternative orderings.
- **Trakt** adds community ratings, but its developer program is tightening (verified developer accounts, paid premium tier). It is valuable, not critical.
- **AniList** is the anime source of choice: free, keyless reads and rich relations, but the currently degraded rate limit (30/min) requires aggressive caching.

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

| Data                 | Default TTL                                         | Notes                                                             |
| -------------------- | --------------------------------------------------- | ----------------------------------------------------------------- |
| Movie/series details | 7 days                                              | Invalidated by manual refresh                                     |
| Episode details      | 3 days for airing seasons, 30 days for ended series |                                                                   |
| Ratings              | 24 hours                                            |                                                                   |
| Search results       | 24 hours                                            | Keyed by normalized query                                         |
| Artwork URLs         | 30 days                                             | Images themselves are saved by Jellyfin, not cached by Jump Start |
| IMDb dataset         | Re-downloaded at most daily                         | Stored as a compact SQLite table (tconst → rating, votes)         |

Cache entries are deleted when a provider is disabled. Size cap (default 200 MB) with least-recently-used eviction.

**Implemented in Phase 4:** search 24 h, movie/series details 7 days, season and episode details 3 days, OMDb responses (ratings included) 24 h; size cap with least-recently-used eviction. **Not yet:** the 30-day TTL for ended series, deleting a disabled provider's entries, and bypassing the cache on a manual "Replace all metadata" refresh. Artwork URLs are part of the cached details response.

## 7. Sources

- TMDB: [API Terms of Use](https://www.themoviedb.org/api-terms-of-use), [developer FAQ](https://developer.themoviedb.org/docs/faq)
- TVDB: [v4 API repository](https://github.com/thetvdb/v4-api), [API information](https://thetvdb.com/api-information), [support FAQ](https://support.thetvdb.com/kb/faq.php?id=62)
- Trakt: [rate limiting](https://developer.trakt.tv/docs/rate-limiting), [developer updates discussion](https://github.com/trakt/trakt-api/discussions/1031)
- AniList: [rate limiting](https://docs.anilist.co/guide/rate-limiting)
- IMDb: [non-commercial datasets](https://developer.imdb.com/non-commercial-datasets), [Help Center: using IMDb data](https://help.imdb.com/article/imdb/general-information/can-i-use-imdb-data-in-my-software/G5JTRESSHJBBHTGX)
- OMDb: [omdbapi.com](https://www.omdbapi.com/) (license CC BY-NC 4.0 and free-tier limit of 1,000 requests/day, confirmed 2026-12-07)
