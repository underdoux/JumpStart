# Provider fixtures

These JSON files are **synthetic**. They were written by hand from the official API references, not recorded from live responses:

- TMDB v3: https://developer.themoviedb.org/reference
- OMDb: https://www.omdbapi.com/
- Trakt API v2: https://trakt.docs.apiary.io/
- AniList GraphQL: https://docs.anilist.co/
- Fanart.tv API v3: https://fanarttv.docs.apiary.io/
- TheTVDB API v4: https://thetvdb.github.io/v4-api/

They contain only the fields Jump Start reads, plus a few it must ignore. Values (ratings, vote counts, credits) are illustrative, not current data. Replace or extend them with recorded responses during the live smoke test (DEVELOPMENT_STATUS.md lists it as open). Never commit a response that contains an API key or a request URL with one.
