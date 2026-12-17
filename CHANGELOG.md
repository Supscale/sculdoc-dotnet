# @sculdoc/client-csharp

## 0.6.0

No changes in this release.

## 0.5.0

No changes in this release.

## 0.4.0

### Minor Changes

- 74dc4f6: Word imports (session 61): `POST /imports` accepts a Word document (`.docx`, `.dotx`, `.docm`, recognized by its content, not its name), imported alone and in flow mode; `source.type` (`pdf` or `docx`) in `Import`; `POST /imports/uploads` takes an optional `{ type: "docx" }` body and returns `type`; new codes `docx.legacy_doc`, `docx.encrypted`, `docx.invalid`, `docx.mode`, `docx.batch`, `docx.ocr`, `docx.too_large` and the `docx.*` warnings of the report; an optional multipart `reference` part (the PDF of the Word document, shown beside the draft in the review) read back by `GET /imports/{id}/reference`, `reference` in `Import`, `import.reference` error; `run` of `PreviewSpan` (the run of a value in its node). The TypeScript client (`imports.create`) and the CLI (`sculdoc import letter.docx`) announce a Word document by its signature.
- 08acd0e: PDF form import (session 62): `form` option of imports (`auto` by default, `ignore`) on creation and on run again, `options.form` in `Import`, `form` source of the candidates (`ImportCandidate.sources`), `form.xfa` failure code.
- da0af04: Library templates have three more categories: `hr` (human resources), `legal` (legal and administrative) and `quality` (quality and industry).
- 05f6947: **Open source under the Apache License 2.0.** The six official clients are now licensed under Apache-2.0 (formerly unlicensed): every package ships its `LICENSE` and `NOTICE` files, and declares the license in its metadata (`package.json`, `pyproject.toml`, `pom.xml`, `.csproj`, `composer.json`). The CLI and the GitHub action are free to use under their own license (`LICENSE` file), which allows using them, commercially included, but not modifying or reusing their code. The CLI (npm package and binaries) and the action now ship `THIRD_PARTY_NOTICES.md`, the licenses of the open source packages they bundle. Their metadata now links to their public repositories (`Supscale/sculdoc-node`, `sculdoc-python`, `sculdoc-java`, `sculdoc-dotnet`, `sculdoc-php`, `sculdoc-go`, `sculdoc-cli`) and shares one set of keywords.
  
  **Public registries.** The Python client is published on PyPI (`pip install sculdoc-client`), next to the TypeScript client and the CLI on npm. No change of behavior.
- 705c2fa: Retention chosen by the caller. Renders and jobs accept `retention`: `{ mode: 'days', days }` (bounded by the plan), `{ mode: 'until_download' }` (deleted after its first download, 24 hours at the latest) or `{ mode: 'none' }` (synchronous renders only: the PDF is handed back and never stored). Sculdoc always keeps the journal of the render, its manifest and the SHA-256 of the PDF. The rendered PDF exposes the retention applied (`x-sculdoc-retention`); `Render` and `Job` carry `retention` and `documentStored`; a document not kept answers `410 document.not_retained` with its render (the typed 410 error exposes it). The JSON response of a synchronous render has a nullable `document` and the PDF in `content` when it is not stored (breaking for code that assumed a document). Sculdoc Sign: `keepDocuments: false` keeps the evidence without the documents; the public verification says `documentRetained`. New error codes: `retention.legal_hold`, `retention.exceeds_plan`, `retention.mode_not_allowed`, `retention.async_none`, `retention.days_required`, `document.not_retained`, `sign.document_not_retained`. CLI: `sculdoc render --retention none|until_download|<days>` (with `--out`, a document not stored is written from the response), `sculdoc batch submit --retention until_download|<days>`, `sculdoc sign send --evidence-only`; the `--json` output of `render` has a nullable `document` and an optional `content`.
- b9f03d6: **Sculdoc Sign in every official SDK.** The TypeScript, Python, Java, C#, PHP and Go clients have the same Sign methods,
  named after the conventions of each language: create an envelope from any PDF (uploaded as multipart, its anchors
  `{{sign:<key>}}` placing the fields) or from a render by its id, with the verifications or the preset of each recipient,
  the type of document of the guide, `keepDocuments: false` to keep the evidence only; get, list and overview; send, set
  the fields of a draft, page images; remind, reassign an address, unblock the one-time codes, signing URL for a
  recipient your application identified, cancel, duplicate, delete a draft; download the final, prepared or original
  document, the evidence file and the appearance of a signature; the guide of the levels; and the public verification of
  a signed PDF (`verify`) or of a recorded digest (`verifyDigest`). Errors of Sign are the typed errors of each client with
  their `sign.*` code.
  
  Webhooks: the event types of Sign (`envelope.sent`, `envelope.viewed`, `recipient.signed`, `recipient.declined`,
  `envelope.completed`, `envelope.expired`, `envelope.canceled`) and of the seal mandates (`seal_mandate.*`) are listed,
  with a typed view of the payload of a Sign event and a way to tell one.
  
  Every client ships a second example, `send-for-signature`, run against the API in CI: a render sent for signature by
  its id, a PDF with anchors uploaded and sent, a signing URL, the journal and its chain, the public verification, the
  cancellation and a typed error.
  
  TypeScript: `sign.create` now uploads the PDF as multipart instead of base64 JSON (same signature; it also accepts a
  `Blob`); new `sign.appearance`, `sign.verify`, `sign.verifyDigest`, the `SignVerification`, `SignVerificationKind`,
  `SignPreset` and `SignWebhookData` types and `isSignEvent`.

### Patch Changes

- 04fd0fe: Package pages in English. Every client has a complete README (installation, quick start, authentication, synchronous renders, jobs and batches, data contracts, typed errors with their codes, retries and idempotency, pagination, webhooks, method reference), complete package metadata (description, keywords, links to the integration guide and the API reference) and documented public API (JSDoc, docstrings, Javadoc, XML comments). The example of each client validates data, renders a pinned version, runs a batch and handles a typed error; it is run against a local API in CI. The TypeScript package also ships its examples and CHANGELOG, and its source maps embed their sources. The CLI help lists its environment variables and links the documentation. The Java package also ships a javadoc jar. No change of behavior, except the default changelog of `sculdoc template sync` and of the action, now `Published from commit <sha>`.
  
  Java client fixes: `validate(template, version, data)` sent the empty inline document `ir` that the generated model starts with, so the API checked an empty document instead of the data (`meta`, `masters`, `body`: invalid input) and the call could not succeed; `submitJob` and `runJob` sent an empty `items` list with a single-document job. Both empty defaults are now left out.
- 33c2958: Generic legal and tax identifiers (session 55): `PUT /organization/billing` and `PUT /organization/issuer` accept `identifiers` (country, ISO 6523 scheme, number, role `legal` / `vat` / `tax`), returned with the state of their verification by `GET /organization` (`billing.identifiers`) and `GET /organization/issuer` (`identifiers`); new routes `POST /identifiers/verify` (format, check digit, VIES, SIRENE, Brønnøysund) and `GET /identifiers/search` (French company by its name), error code `identifiers.rate`. `vatNumber` and the `legalId`, `vatId`, `taxRegistrationId` fields of the issuer are still accepted (deprecated). Generated layer: documentation of the catalogue of error codes (`identifiers.rate`).

## 0.3.0

### Minor Changes

- 8f4b027: Allowed IP addresses of API keys: `allowedIps` (IPv4 and IPv6 CIDR ranges, 20 at most) on creation (`createApiKey`), through `updateApiKey` (`null`: any address) and in `ApiKey`; a request from another address receives `403 api_key.ip_not_allowed` (parameter `ip`). `listApiKeys` also returns `clientIp`, the address of the request as seen by the platform.
- 4d51172: Contracts accepted by the customer (session 49): a contract proposed by Supscale waits for the acceptance of an owner of the organization before its plan applies and anything is billed. `getBilling` returns `pendingContract` (contract awaiting acceptance) and `acceptedContracts` (accepted contracts, with their documents); `ContractSummary` gains `reference`, `status` (`pending`, `active`, `ended`, `withdrawn`), `availability`, `documents` (`kind`, `fileName`, `sha256`) and `acceptance` (`at`, `email`). New operations: `acceptContract` (`POST /organization/billing/contract/accept`, `{ contractId, termsVersion }`, owners) and `getContractDocument` (PDF of the special conditions or of the data processing agreement). New error codes: `billing.contract_pending`, `billing.contract_not_pending`, `billing.contract_rendering`.
- eda0692: **Breaking change**: `GET /me` no longer has the `providers` field (there is no platform identity provider anymore: each organization has its own, session 53). Generated layer up to date: description of the API, error code `auth.sso_required` (an address of a domain verified by the provider of its organization signs in through that provider only).

### Patch Changes

- 043ec0e: `GET /organization/billing` gains `taxRegime` (`andorra`, `reverse_charge`, `outside_scope` or `null`): the tax regime of the invoices of Sculdoc to the organization, from the country of its billing details (acceptance testing of session 50). The billing routes are not in the generated clients: no method changes.
- 3d70048: Generated layer up to date with the catalogue of error codes: `usage.range` (period of a usage series). The new routes of session 51 (`GET /organization/usage/series`, `advice` of `GET /organization/usage`, `GET /platform/stats`, usage of the month in `GET /platform/organizations`) are not in the generated clients: no method changes.

## 0.2.0

### Minor Changes

- 040d318: Generated layer up to date with the public library: `origin` of the templates copied from the library (`librarySlug`, public version copied); `fromStarter` of `createTemplate` deprecated (slug of a template of the library, see `POST /v1/library/{slug}/copy`).
- e9c656a: Generated layer up to date with the API of the editor: `If-Match` and `ETag` on the draft (`saveDraft`, 409 `DraftConflict` with the current draft), `revision` and `updatedBy` of the versions, soft lock of the draft (`lock`), creation of a template from a starter (`fromStarter`), richer `getMe` (permissions per organization, active organization, image).
- a834b0a: **Drafts and publication** (M4 to M7). Samples of the draft (`putDraftSample`, `renameDraftSample`, `deleteDraftSample`) protected like the draft: optional `If-Match`, `409 draft.conflict` with the current draft (`DraftConflict.current`). `checkPublication` returns the derived schema (`derivedSchema`) and the schema of the author (`dataSchema`), even when the publication would be refused. `publishDraft` and `checkPublication` accept `engine` (Typst version, see `listEngines`).

  **Breaking change** (minor version in 0.x): in the Java, C# and Python clients, the `409` answer of the three sample operations is now a `DraftConflict` (error and current draft) instead of an `Error`.

  **API behavior** (also affects callers of 0.1.0): the publication is refused (`422 publish.invalid`) when the template does not meet the constraints of its output profile (`profile.alt_missing`, `profile.title_missing`, `profile.pdf_embed`, `profile.facturx_standard`…), when the schema of the author declares the reserved root `page` (`schema.reserved`, page counters computed at render time), without a sample (`publish.samples_missing`), or for an unavailable engine version (`publish.engine`); a sample that sends `page` is reported (`sample.reserved`) and the key ignored.
- a834b0a: **Accounts, organizations, authentication and two-factor authentication** (M5 to M7). `getMe` also returns: `activeOrganizationId`, `onboarding` (onboarding steps), for the user `image`, `emailVerified`, `locale`, `signupMethod`, `termsAcceptedAt` and `twoFactorEnabled`, and for each organization `permissions` (rights of the caller), `plan`, `currency` and `twoFactorRequired`. An API key is never subject to two-factor authentication; the account operations (sign-up, single sign-on per organization, two-factor authentication, members, invitations, export and deletion of an organization, key rotation) stay out of the clients, reserved to signed-in users.

  No breaking change for a caller of 0.1.0: fields added to the answers.
- a834b0a: **Errors: stable codes and parameters** (M4 to M7). Every error carries a stable `code` and `params` (values quoted by the message, for a translated message); every issue (`issues[]`, warnings `warnings[]`) carries a `code` and `params` too (`data.*` for data outside the contract, `request.*` for a malformed request, `model.*`, `expr.*`, `profile.*`…). The complete catalogue of codes is in the description of the `Error` schema of the OpenAPI contract. A saturated or unreachable database answers `503 unavailable` with `Retry-After` (previously `401` for a valid key, or `500`): retry.

  **Breaking change** (in 0.x, a breaking change goes through a minor version): in the Java, C# and Python clients, the generated models `ErrorErrorIssuesInner` and `PublishedVersionWarningsInner` are replaced by a single generated model `Issue` (`path`, `message`, `code`, `params`): items of `Validation.issues` (result of `validate`), of `PublishedVersion.warnings` and of `ErrorError.issues`. Code that named these types must name `Issue` (in Java `com.sculdoc.client.generated.model.Issue`, distinct from `com.sculdoc.client.Issue` of the exceptions, unchanged). The TypeScript client is not affected (types taken from `components['schemas']`).
- a834b0a: **PDF import and library** (M4 to M7). Java, C# and Python clients: read operations of the imports (`listImports`, `getImport`, `getImportCandidates`); the upload of the PDF (signed URL of `POST /v1/imports/uploads`, 50 MB) stays specific to the TypeScript client and the CLI. TypeScript client: `imports` namespace (`create`, `createBatch` of 2 to 50 exemplars of one model, `fromAsset`, `get`, `list`, `candidates`, `wait`, `run`, `runBatch`), errors `ImportFailedError` and `ImportTimeoutError`, options `mode` (`flow` by default, `zones`, `background`), `profile`, `templateName`, `folderId`, `templateId` (new draft of an existing template), `ocr`, `llm`, `clusters`; `imports.list` filters by `status`, `templateId` and `mine` (imports launched by the key). Webhooks: events `import.completed`, `import.failed`, `library.version.published` and `conformance.failed` in the types of the TypeScript and Python clients. Public library: see the changeset of `origin` (session 21).

  No breaking change for a caller of 0.1.0: operations and events added.
- a834b0a: **Quotas, plans and billing** (M5 to M7). New operation `getApiKeyUsage` (`GET /v1/api-keys/{keyId}/usage`): limits of the key (renders per minute, pages per day), effective limits (bounded by the quotas of the organization) and current counters. `getMe` returns, for each organization, its `plan` (`PlanId`: `free`, `pro`, `business`, `enterprise`) and its `currency` (`EUR` or `USD`). Billing (subscriptions, contracts, invoices, statements) stays out of the clients: its operations are reserved to signed-in users.

  **API behavior** (also affects callers of 0.1.0): new `429` answers — limits of a key (`quota.key_renders_per_minute`, `quota.key_pages_per_day`), documents of the month included in the free plan (`quota.documents_per_month`, a paid plan counts its overage), storage of the free plan full (`quota.storage`, without `retryAfter`) — with the headers `RateLimit-Limit`, `RateLimit-Remaining` and `RateLimit-Reset`; `403 plan.feature_required` (`feature`, `plan`) when the plan of the organization does not include a feature (webhooks, `archive`/`accessible` profiles, Factur-X, seal…), and `plan.feature` in the dry run of a publication.
- a834b0a: **Renders, queues and engine versions** (M5 to M7). New operation `listEngines` (`GET /v1/engines`): Typst versions in service, default version and deprecations (replacement, earliest removal date). A render of a version published with a deprecated engine version receives the warning `engine.deprecated` (`engine`, `replacement`, `removal`): publish the version again with the replacement. The errors of renders, jobs and batch items (`error`) carry their `params`, and their `issues` the `Issue` model.

  **API behavior** (also affects callers of 0.1.0): a document that exceeds a limit declared by its template (`meta.limits`: pages, rows, pixels) fails with `422 render.limits` (`params { limit, max, actual }`); renders of an organization suspended by the platform or whose deletion is scheduled are refused (`403 organization.suspended`, `403 organization.deletion_scheduled`); a sealed merged batch refuses the download of one of its parts (`409 document.intermediate`).

### Patch Changes

- fcbc489: Nullable fields of the contract fixed: `defaultRole` of a provider mapping, `lock` of a version and of the lock state, `current` of a `DraftConflict` accept `null` (the generated model of the lock is now named `DraftLock`).
