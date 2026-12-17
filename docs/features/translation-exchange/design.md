# Translation exchange (Relay adapter)

Status: design proposed for review (GAI-11824). Implementation follows
approval of this doc by Aquifer reviewers.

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

## Non-goals

- Partner source-format ingest (JSON articles, lexicons, SFM/USX, XML,
  Word) — stays in `content-loader`.
- Replacing the content-manager publish UI for humans.
- Auth0 machine-to-machine clients (reviewers may prefer that later; this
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
  `All` / `Admin`).
- `AllowAnonymous` for JWT; the key is the only gate (same pattern as
  Admin cache-clear).
- Returns 404 if the content has no published version.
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
   English).
2. Find or create the translation `ResourceContent` for that `ResourceId`
   + language.
3. Create a new draft version (or update the current draft) with the
   supplied Tiptap and display name. **Do not** queue
   `TranslationMessagePublisher`.
4. If `as` is `published`, run the shared publish helper (unpublish any
   prior published version, mark this one published, set status
   Complete, write history under the configured service user).
5. If `as` is `draft`, leave it as a draft for a human publisher.
6. Identical content on a repeat call is a no-op (204, no new version).

`as` is required. There is no default.

### Shared publish helper

Extract the publish core from
`Endpoints/Resources/Content/Publish/Endpoint.cs` into a helper both the
human publish endpoint and this write path call, so the two paths cannot
drift the way Publish and `TranslationMessageSubscriber` already have.

### Auth

1. Add `ApiKeyScope.TranslationExchange = 6`.
2. Extend `CachingApiKeyService.HasScope` so a key with
   `TranslationExchange`, `All`, or `Admin` satisfies a request that asks
   for `TranslationExchange`. Middleware for Aquifer.API still requires
   `InternalApi` (or Admin/All) at the gate — so a TranslationExchange key
   must also hold `InternalApi` **or** the middleware Scope for these
   routes is relaxed via an in-handler check after `AllowAnonymous`,
   matching Admin cache-clear (preferred: in-handler
   `HasScope(TranslationExchange)` after middleware admits InternalApi
   keys that also carry the new scope via a combined flag, or create keys
   with `All` for Relay in dev).
3. Config: `TranslationExchange:ServiceUserId` — the Users row recorded on
   history. Required; missing config fails the request with 500 and a
   clear message.
4. No JWT user is resolved.

### Tests

- Unit: scope check; load-format mapping; idempotent write when content
  matches.
- Integration (`Aquifer.API.IntegrationTests`): read published content;
  write draft; write published; repeat write is no-op; missing key → 401;
  wrong scope → 401. Runs only when
  `tests/.../appsettings.Development.json` is present.

## Deliberate omissions

- Mark-structure validation on write (Relay refuses mismatched tags before
  calling; Aquifer trusts the payload).
- Creating brand-new Resources (only translations of existing ones).
- Media resources.

## Open for reviewers

- Prefer Auth0 M2M over API-key scope?
- Service user: create a dedicated `relay-translation-exchange` Users row,
  or reuse an existing system user?
- Should write accept `externalId` + `parentResourceCode` instead of
  `baseContentId`?
