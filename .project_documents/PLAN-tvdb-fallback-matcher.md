# Add TVDB support as a fallback metadata matcher

Status: draft — implementation plan.

Goal: match titles that TMDB cannot match, especially YouTube-origin series such as Backrooms.

Desired behavior:

- Search providers in saved priority order.
- Try TMDB first by default.
- Fall back to TVDB when TMDB returns an API error, an empty result, or no usable match.
- Preserve the existing TMDB path for current matches and details.
- Record which provider produced a match, plus that provider's ID.
- Log fallback attempts and failures without exposing credentials.

Likely scope:

- Replace or wrap the TMDB-specific `IMetadataProvider` path with a provider-neutral abstraction or provider chain.
- Keep legacy `TmdbId` fields working for existing records and API clients.
- Add provider and provider-ID fields where matches are stored or returned.
- Update scanner matching and the admin Match modal to consume the same provider chain.
- Decide whether TVDB supplies full details/backfill or match-only fields. TMDB-only detail columns must stay null when no TMDB ID exists.
- Add TVDB credentials, auth flow, rate-limit handling, and poster URL handling.

Open decisions to resolve before implementation:

- TVDB API version and auth fields, such as API key plus PIN/key versus v4 token.
- Where TVDB credentials are stored and how admins enter them.
- What counts as "no usable match": empty result, low similarity score, year mismatch, or explicit user rejection.
- Whether TVDB results should appear alongside TMDB candidates or only after TMDB fails.
- How provider errors appear in Activity, Logs, and the Match modal.

Verification:

- Unit tests for provider order, TMDB-empty fallback, TMDB-error fallback, both-provider failure, and disabled/unconfigured TVDB.
- Sandbox API test of `/api/metadata/search` and `/api/metadata/match` with TMDB-first and TVDB-fallback cases.
- Manual sandbox match of a YouTube series such as Backrooms.
- Confirm a TVDB-only match survives rescan and appears as matched, not unmatched.

Acceptance criteria:

- TMDB remains first in the default order.
- A TMDB error or empty result lets TVDB produce a match.
- Provider and provider ID are visible in stored match data or admin diagnostics.
- Existing TMDB matches, details, and manual-match behavior still work.
- No production changes occur before sandbox verification passes.
