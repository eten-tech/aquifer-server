# Translation exchange (Relay adapter)

Status: implemented with this doc (GAI-11824). Design and code land together.

## Problem

Relay is replacing the Aquifer TMS. It needs a service-to-service path to:

1. Read a published Aquifer resource in a stable load shape.
2. Write a finished translation back without queueing an OpenAI draft or
   acting as a signed-in content-manager user.

Today's Public API can read published content against production only (no
QA environment). Every Internal API write endpoint resolves a JWT user:
`create-translation` always queues an AI draft; `update` requires the
assignee; `publish` needs `PublishContent`. There is no machine path.

## Goal

Two Internal API endpoints, keyed by API key, that speak the
`ResourceItemToLoad` contract Relay already uses as its document original.
One resource type (Tyndale Bible Dictionary article for the pilot fixture)
round-trips with no loss of text, formatting, Bible references or resource
links.

## Storage decision

Aquifer content stays in the Aquifer SQL database
(`ResourceContents` / `ResourceContentVersions`). Relay reads published
versions and writes draft or published translations back through these
endpoints; content does not move into Relay for storage.

## Non-goals

- Partner source-format ingest (JSON articles, lexicons, SFM/USX, XML,
  Word) — stays in `content-loader`.
- Replacing the content-manager publish UI for humans.
- Auth0 machine-to-machine clients (may be preferred later; this
  design uses an API-key scope to match Admin cache-clear).
- Schema migrations. The new scope is an enum value; keys are created
  through the existing Admin create-key endpoint.
- Bulk parent-resource pull (pilot ticket GAI-11826).

## Design

### Contract

Both endpoints use the load-format fields Relay needs:

| Field | Read | Write |
| --- | --- | --- |
| `parentResourceCode` | yes | ignored (looked up from source) |
| `externalId` | yes | ignored |
| `languageCode` | yes (ISO 639-3) | yes (target) |
| `displayName` | yes | yes |
| `englishLabel` | yes | ignored |
| `tiptapJsonArrayString` | yes | yes |
| `wordCount` | yes | optional (computed if absent) |
| `passages` / `verses` / `associatedResources` | yes (from Resource) | ignored — translation shares `ResourceId` |

Inline `bibleReference` / `resourceReference` marks stay inside the Tiptap
JSON. Verse and lexicon associations are not re-derived on write.

### Read

```
GET /resources/content/{contentId}/translation-exchange
```

- Requires an API key whose scope includes `TranslationExchange` (or
  `All` / `Admin`). Plain `InternalApi` keys are rejected.
- `AllowAnonymous` for JWT; the key is the only gate (same pattern as
  Admin cache-clear).
- Returns 404 if the content has no published version or is not `Text`
  media.
- Response body is the load-format object above for the published version.

### Write

```
PUT /resources/content/{baseContentId}/translation-exchange
```

Body:

```json
{
  "languageCode": "fra",
  "displayName": "…",
  "tiptapJsonArrayString": "[…]",
  "wordCount": 123,
  "as": "draft" | "published"
}
```

Behavior:

1. Resolve the source `ResourceContent` by `baseContentId` (typically
   English, `MediaType = Text`).
2. Find or create the translation `ResourceContent` for that `ResourceId`
   + language + `MediaType = Text`.
3. If a human-owned draft already exists (assigned editor/reviewer, or
   status history from a non-service user), return **409 Conflict** and
   do not overwrite or unassign.
4. Create a new draft version (or update the current service-owned draft)
   with the supplied Tiptap and display name. **Do not** queue
   `TranslationMessagePublisher`.
5. If `as` is `published`, run the shared publish helper (unpublish any
   prior published version, mark this one published, set status
   Complete, write history under the configured service user) and set
   `ContentUpdated`.
6. If `as` is `draft`, leave it as a draft for a human publisher.
7. Identical content on a repeat call returns **200 OK** with
   `{ contentId, versionId, as, unchanged: true }` and creates no new
   version. That includes:
   - `as: draft` matching the current draft
   - `as: draft` matching the published version when no draft is open
   - `as: published` matching the published version when no draft is open

Two simultaneous first-time PUTs for the same language can both insert;
one then fails on the unique index `(ResourceId, LanguageId, MediaType)`
with a 500. Relay should retry — a repeat call becomes an update or
no-op.

`as` is required. There is no default.

### Shared publish helper

Extract the publish core from
`Endpoints/Resources/Content/Publish/Endpoint.cs` into
`Endpoints/Resources/Content/Helpers.PublishVersionAsync` so both the
human publish endpoint and this write path call the same code. Human
publish preserves prior behavior: `Status = Complete` and the Complete
history row are written only when `CreateDraft` is false;
`ContentUpdated` is not mutated by the shared helper.

### Auth

1. Add `ApiKeyScope.TranslationExchange = 6`.
2. `Aquifer.API` configures a `RouteScopeOverride` on
   `ApiKeyAuthorizationMiddleware` for paths under
   `/resources/content/` that end with `/translation-exchange`, requiring
   `ApiKeyScope.TranslationExchange`. Shared middleware stays free of
   product-specific path hardcoding; Public.API and Well.API leave
   overrides empty.
3. Both endpoints share `TranslationExchangeApiKeyPreProcessor`, which
   calls `HasScope(ApiKeyScope.TranslationExchange)` after middleware
   admits the key (`TranslationExchange`, `All`, or `Admin`).
   `InternalApi`-only keys receive 401.
4. Config: `TranslationExchange:ServiceUserId` — the Users row recorded on
   history. Required and validated once on first use (must exist in
   `Users`); missing/invalid config fails with 500 and a clear message.
5. No JWT user is resolved.

### Tests

- Unit (`Aquifer.Common.UnitTests` / `Aquifer.API.UnitTests`): scope check;
  load-format mapping; PUT validator;
  `TranslationExchangeHelpers.FindUnchangedVersion` decision matrix;
  human-owned draft conflict; middleware route-scope overrides; Tiptap
  publish-sanitize fixture round-trip (bibleReference / resourceReference).
- Integration (`Aquifer.API.IntegrationTests`): read published content;
  write draft; write published; repeat write is unchanged; missing key →
  401; InternalApi-only key → 401; invalid Tiptap → 400; human Publish
  with `CreateDraft = true` does not add a second Complete history row.
  Happy-path write/read tests run when a TranslationExchange/All/Admin
  key exists in the database. Write tests use a
  `[integration-test] ` display-name prefix and delete the created
  `ResourceContent` in `finally` (plus an age-gated fixture sweep) so
  the shared CI database is not left with permanent translations.

## Deliberate omissions

- Mark-structure validation on write (Relay refuses mismatched tags before
  calling; Aquifer trusts the payload).
- Creating brand-new Resources (only translations of existing ones).
- Media resources.

## Open for reviewers

- Prefer Auth0 M2M over API-key scope later?
- Service user: create a dedicated `relay-translation-exchange` Users row,
  or reuse an existing system user?
- Should write accept `externalId` + `parentResourceCode` instead of
  `baseContentId`?
