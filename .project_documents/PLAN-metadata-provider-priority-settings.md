# Add metadata-provider priority settings

Status: draft — implementation plan.

Goal: give admins one Settings page where provider order is visible and editable, with room for future providers.

Interpretation: TVDB has no existing settings location, so add a new admin-only **Metadata Providers** page under Settings. If a different existing page was intended, confirm before implementation.

Desired behavior:

- Show TMDB and TVDB as available providers.
- Let admins reorder providers with up/down controls or drag-and-drop.
- Default order is TMDB, then TVDB.
- Save order through a backend settings API.
- Reload the page with the saved order.
- Keep disabled or unconfigured providers visible with clear status.
- Allow new providers to be added later through a registry or equivalent list.

Likely scope:

- Add a `settings-metadata-providers` view to `ViewKey` and `SETTINGS_CHILDREN` in `Curatarr.Web/src/components/Sidebar.tsx`.
- Wire the new view in `Curatarr.Web/src/App.tsx`.
- Add a metadata-provider settings page beside `ServerPage.tsx`.
- Add settings model, API endpoints, and client API methods for reading and saving order.
- Define one source of truth for known providers so scan, search, match, and settings use the same list.
- Validate saved order: no duplicates, no unknown providers, no empty or control-character IDs, no silent provider loss.

Open decisions to resolve before implementation:

- Whether provider order is stored in the app database, config file, or existing settings record.
- Whether priority applies to all metadata operations or only title matching.
- Whether unconfigured TVDB should be hidden, disabled, or shown as "needs credentials".
- Whether moving a provider also enables it.

Verification:

- API test saves and reloads a custom order.
- API test rejects duplicates and unknown providers.
- Sandbox browser test reorders providers, refreshes, and confirms persistence.
- Sandbox browser test confirms the new page appears only for admins.
- Sandbox search and Match modal use the saved order.

Acceptance criteria:

- Settings contains a Metadata Providers page.
- TMDB and TVDB appear as options.
- Provider order can be moved and saved.
- Saved order is used by matching code.
- Page and API support future providers without UI rewrite.
