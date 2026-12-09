![Sculdoc .NET SDK: PDF documents, exact at every render](https://raw.githubusercontent.com/Supscale/sculdoc-dotnet/main/.github/assets/banner-dark.png)

# Sculdoc .NET SDK

[![NuGet](https://img.shields.io/nuget/v/Sculdoc.Client)](https://www.nuget.org/packages/Sculdoc.Client)
![.NET](https://img.shields.io/badge/.NET-8%2B-blue)
[![License: Apache-2.0](https://img.shields.io/badge/license-Apache--2.0-blue)](https://github.com/Supscale/sculdoc-dotnet/blob/main/LICENSE)
[![Docs](https://img.shields.io/badge/docs-sculdoc.com-7c3aed)](https://sculdoc.com/en/docs/integration)

The official .NET client of the [Sculdoc](https://sculdoc.com) API: generate PDF documents from versioned templates,
one at a time or in batches, check data against the contract of a template version, send any PDF for signature with
Sculdoc Sign, and verify webhooks.

- **Streamed synchronous renders** and **asynchronous jobs** (batches as a ZIP archive or a merged PDF), polled with
  exponential backoff.
- **Typed exceptions**, one class per HTTP status, each carrying the stable machine `Code` of the API.
- **Data contracts**: validate data against a pinned template version, read its JSON Schema.
- **Webhook verification**: HMAC-SHA256, constant-time comparison, replay window.
- **Sculdoc Sign**: send a render or any PDF for signature (anchors, verifications, presets), follow, remind, cancel,
  download the signed document and its evidence file, verify a signed PDF.
- Models generated from the OpenAPI document of the API (`Sculdoc.Client.Generated.Model`), System.Text.Json,
  nullable annotations and XML documentation. Targets .NET 8.

## Why Sculdoc

- **Exact at every render.** The same template version and the same data give the same PDF, today and in ten years:
  the layout engine, the fonts and the assets are frozen with each version.
- **Versioned templates.** Every publication is an immutable version with its changelog. Your code pins the version it
  was tested with, and the data it sends is checked against the contract of that version (a JSON Schema).
- **Compliant documents.** PDF/A-2b for archiving, PDF/UA-1 for accessibility, Factur-X invoices, and an advanced
  electronic seal with a time stamp.
- **Sculdoc Sign.** Send any PDF for electronic signature, choose how each signer is verified, and keep the signed
  document with its evidence file.

Templates are designed in the Sculdoc editor (or written as code with the
[CLI](https://github.com/Supscale/sculdoc-cli)); this client renders them from your application.

## Contents

- [Why Sculdoc](#why-sculdoc)
- [Installation](#installation)
- [Quick start](#quick-start)
- [Authentication](#authentication)
- [Synchronous renders](#synchronous-renders)
- [Jobs and batches](#jobs-and-batches)
- [Retention](#retention)
- [Data contracts](#data-contracts)
- [Errors](#errors)
- [Retries and idempotency](#retries-and-idempotency)
- [Pagination](#pagination)
- [Webhooks](#webhooks)
- [Sculdoc Sign](#sculdoc-sign)
- [Reference](#reference)
- [Example](#example)
- [Versioning](#versioning)
- [Support](#support)
- [Security](#security)
- [License](#license)

## Installation

```bash
dotnet add package Sculdoc.Client
```

It targets .NET 8 and later.

## Quick start

```csharp
using Sculdoc.Client;

using var sculdoc = new SculdocClient(new SculdocClientOptions
{
	BaseUrl = "https://sculdoc.com",
	ApiKey = Environment.GetEnvironmentVariable("SCULDOC_API_KEY")!,
});

await using var pdf = await sculdoc.RenderAsync("invoice", 3, new { number = "INV-0042" });
await pdf.SaveAsync("invoice.pdf");
Console.WriteLine($"render {pdf.RenderId}: {pdf.Pages} page(s), sha256 {pdf.Sha256}");
```

## Authentication

Every call is authenticated with an **API key of your organization**, sent in the `x-api-key` header. Create keys in
the Sculdoc dashboard (Settings → API keys) and keep them out of your source code.

| Access | Allows |
|---|---|
| `render` | Read published templates and their contracts, render documents, run jobs, download documents |
| `publish` | Everything `render` allows, plus creating templates, saving drafts, uploading assets and fonts, publishing versions and importing PDFs |

A key can also be limited to a folder of templates and to a list of IP ranges. `BaseUrl` is the origin of the API,
without the `/v1` prefix (the client adds it).

```csharp
using var sculdoc = new SculdocClient(new SculdocClientOptions
{
	BaseUrl = "https://sculdoc.com",
	ApiKey = configuration["Sculdoc:ApiKey"]!,
	OnWarning = w => logger.LogWarning("Sculdoc {Code}: {Message}", w.Code, w.Message), // standard error by default
	HttpClient = httpClientFactory.CreateClient("sculdoc"), // optional; not disposed by the client
	Timeout = TimeSpan.FromSeconds(100), // of the HTTP client created by default
});
```

Create one `SculdocClient` and reuse it for the lifetime of your application.

## Synchronous renders

`RenderAsync` returns a `RenderedPdf`: the PDF as a stream, with what the API reported about it. Read the body once
(`SaveAsync`, `CopyToAsync`, `ReadAllBytesAsync` or `Body`) and dispose it.

```csharp
await using var pdf = await sculdoc.RenderAsync("certificate", 1, data, new RenderOptions
{
	Profile = RenderRequest.ProfileEnum.Archive,
	Locale = "en",
	IdempotencyKey = $"certificate-{number}",
});
await pdf.CopyToAsync(response.Body);
```

| Property | Description |
|---|---|
| `RenderId` | Id of the render and of the stored document: `GetDocumentAsync(RenderId)` returns a signed URL later |
| `Retention` | Retention applied to the document: `organization`, `legal`, `days`, `until_download` or `none` |
| `Version` | Version that was rendered |
| `Pages`, `Sha256` | Page count and SHA-256 digest of the PDF |
| `Warnings` | Warnings of the API (also passed to `OnWarning`) |

`data` is serialized with System.Text.Json by its runtime type (`[JsonPropertyName]` is honored): an anonymous
object, a `JsonNode`, a dictionary, or the types generated by `sculdoc sdk generate --lang csharp`.

**Pin the version in production.** A template version is immutable: a pinned caller always gets the same layout and
the same data contract. The full request (`RenderAsync(new RenderRequest(…))`) also accepts `"latest"`, with the
warning `version.latest`, and refused with `422 version.unpinned` when your organization requires pinned versions.

Output profiles: `Standard` (default), `Archive` (PDF/A) and `Accessible` (PDF/UA). `Seal = true` (or `SealLevel`)
applies the advanced electronic seal of the organization (PAdES) when its plan includes it.

## Jobs and batches

Large documents and batches go through asynchronous jobs. `RunJobAsync` submits a job and waits for it to end; the
output of a batch is a ZIP archive (`Zip`, the default), one merged PDF (`Merged`) or separate documents only
(`Separate`).

```csharp
using Sculdoc.Client.Generated.Client;
using Sculdoc.Client.Generated.Model;

var request = new JobRequest("certificate", varVersion: new Option<object?>(1),
	items: new List<BatchItem>
	{
		new(data: new Option<object?>(first), filename: "CE-0042.pdf"),
		new(data: new Option<object?>(second), filename: "CE-0043.pdf"),
	},
	output: JobRequest.OutputEnum.Zip);
var job = await sculdoc.RunJobAsync(request, idempotencyKey: "certificates-2026-11-18",
	o: new WaitOptions { Timeout = TimeSpan.FromMinutes(5) });
var archive = await sculdoc.JobOutputAsync(job.Id); // Url, ExpiresAt, ContentType, Sha256, Size, Pages
```

- `SubmitJobAsync` returns at once; `WaitForJobAsync` polls with exponential backoff (500 ms, doubled up to 15 s, for
  10 minutes at most by default, see `WaitOptions`) and returns the succeeded job, or throws `JobFailedException`
  (`Job.Error` tells why) or `JobTimeoutException` (the job goes on).
- Rather than polling, set a `callbackUrl` on the request, or subscribe to the `job.completed` webhook.
- `JobItemsAsync(id, status, limit, cursor)` lists the documents of a batch, page by page.

## Retention

By default, a document is kept as long as the setting of your organization says. `RenderOptions.Retention` chooses
otherwise for one render, and `retention:` of `RenderRequest` or `JobRequest` for a full request or a job:

| `Retention` | The PDF |
|---|---|
| `new(RetentionRequest.ModeEnum.Days, 30)` | Kept that many days, at most what your plan keeps (`422 retention.exceeds_plan`) |
| `new(RetentionRequest.ModeEnum.UntilDownload)` | Deleted after its first download, 24 hours at the latest; a synchronous PDF response is that download |
| `new(RetentionRequest.ModeEnum.None)` | Handed back in the response, never stored: synchronous renders only (`422 retention.async_none` for jobs) |

```csharp
await using var pdf = await sculdoc.RenderAsync("payslip", 2, data,
	new RenderOptions { Retention = new(RetentionRequest.ModeEnum.None) });
await pdf.SaveAsync("payslip.pdf"); // pdf.Retention is "none": Sculdoc does not keep it
```

A document not kept throws `GoneException` with the code `document.not_retained` and its `Render`: on
`GetDocumentAsync`, on the replay of the idempotency key of a render `none`, and after the single download of an
`until_download` document. Sculdoc always keeps the journal of the render, its manifest and the SHA-256 of the PDF. A
template under legal hold refuses any retention (`422 retention.legal_hold`), and an organization may disallow a
mode (`422 retention.mode_not_allowed`).

## Data contracts

Every published version has a data contract: a JSON Schema 2020-12 derived from the template. Data is validated
against it on every render; `ValidateAsync` runs the same check without rendering.

```csharp
var report = await sculdoc.ValidateAsync("certificate", 1, data);
if (!report.Valid)
	foreach (var issue in report.Issues) Console.Error.WriteLine($"{issue.Path}: {issue.Message}");

JsonElement schema = await sculdoc.SchemaAsync("certificate", "1"); // JSON Schema of the data
```

For typed data and functions pinned to a version, generate an SDK with the Sculdoc CLI:
`sculdoc sdk generate --template certificate@1 --lang csharp --out sdk/`.

## Errors

Every non-2xx answer throws a subclass of `SculdocApiException`. It carries the HTTP `Status`, the stable machine
`Code` (for example `data.invalid` or `quota.key_renders_per_minute`), an English `Message` meant for logs, the
validation `Issues` (each with a JSON `Path`) and the `RequestId` to quote to support.

| Exception | Status | Typical codes |
|---|---|---|
| `BadRequestException` | 400 | `bad_request` (malformed body or parameters) |
| `AuthenticationException` | 401 | `unauthorized` (missing or revoked key) |
| `PermissionDeniedException` | 403 | `forbidden` (key access or folder scope), `api_key.ip_not_allowed`, `plan.feature_required` |
| `NotFoundException` | 404 | `not_found` (template, version, render or job unknown in the organization) |
| `ConflictException` | 409 | `idempotency.mismatch` (key reused with another request) |
| `GoneException` | 410 | `version.archived`, `document.expired` (deleted by the retention policy), `document.not_retained` (`Render` gives the render and its manifest) |
| `ValidationException` | 422 | `data.invalid` (data refused by the contract), `version.unpinned`, `render.limits` |
| `RateLimitException` | 429 | `quota.*`; `RetryAfter` gives the seconds to wait |
| `SculdocApiException` | other | `unavailable` (503: retry later) |

```csharp
try
{
	await using var pdf = await sculdoc.RenderAsync("certificate", 1, data);
}
catch (ValidationException e)
{
	foreach (var issue in e.Issues) Console.Error.WriteLine($"{issue.Path}: {issue.Message}");
}
catch (RateLimitException e)
{
	Console.Error.WriteLine($"rate limited: retry in {e.RetryAfter ?? 60} s");
}
catch (SculdocApiException e)
{
	Console.Error.WriteLine($"{e.Status} {e.Code} (request {e.RequestId})");
}
```

`JobFailedException`, `JobTimeoutException` and `WebhookSignatureException` derive from `SculdocException`, the base
class of every exception thrown by the client. The complete catalogue of codes is in the
[API reference](https://sculdoc.com/en/docs/api).

## Retries and idempotency

The client never retries on its own. Retry on `RateLimitException` (after `RetryAfter` seconds) and on `503
unavailable`; do not retry other 4xx errors. Send an idempotency key with renders and jobs: a replay within 24 hours
returns the first result instead of rendering again, and the same key with a different request is a
`ConflictException`.

```csharp
static async Task<T> WithRetry<T>(Func<Task<T>> call, int attempts = 3)
{
	for (var n = 1; ; n++)
	{
		try
		{
			return await call();
		}
		catch (SculdocApiException e) when (n < attempts && (e is RateLimitException || e.Status == 503))
		{
			var seconds = e is RateLimitException { RetryAfter: { } after } ? after : 1 << n;
			await Task.Delay(TimeSpan.FromSeconds(seconds));
		}
	}
}

await using var pdf = await WithRetry(() =>
	sculdoc.RenderAsync("invoice", 3, data, new RenderOptions { IdempotencyKey = "INV-0042" }));
```

## Pagination

Lists that can grow return one page and a `NextCursor`, `null` on the last page:

```csharp
string? cursor = null;
do
{
	var page = await sculdoc.JobItemsAsync(job.Id, status: "failed", limit: 100, cursor: cursor);
	foreach (var item in page.Items) Console.WriteLine($"{item.Index}: {item.Error?.Code}");
	cursor = page.NextCursor;
} while (cursor is not null);
```

## Webhooks

Webhook deliveries and job callbacks are signed with HMAC-SHA256 over `<timestamp>.<raw body>`, in the
`X-Sculdoc-Signature` header (`t=<unix seconds>,v1=<hex>`). Verify the **raw** body, before deserializing it
(ASP.NET Core minimal API):

```csharp
app.MapPost("/webhooks/sculdoc", async (HttpRequest request) =>
{
	using var reader = new StreamReader(request.Body);
	var body = await reader.ReadToEndAsync();
	WebhookEvent evt;
	try
	{
		evt = Webhooks.Verify(secret, request.Headers[Webhooks.SignatureHeader], body);
	}
	catch (WebhookSignatureException)
	{
		return Results.BadRequest();
	}
	if (!await AlreadyProcessed(evt.Id)) await Handle(evt); // deliveries may be retried: dedupe on the id
	return Results.Ok();
});
```

`WebhookEvent` carries `Id`, `Type`, `CreatedAt`, `OrganizationId` and the payload `Data` (`JsonElement`). The secret
is the `whsec_…` secret of the subscription, or the callback secret of the organization for the `callbackUrl` of a
job. Timestamps more than 5 minutes away are refused (`tolerance`). Event types: `job.completed`, `job.failed`,
`job.lost`, `version.published`, `version.deprecated`, `import.completed`, `import.failed`,
`library.version.published`, `conformance.failed`; Sculdoc Sign: `envelope.sent`, `envelope.viewed`,
`recipient.signed`, `recipient.declined`, `envelope.completed`, `envelope.expired`, `envelope.canceled`
(`evt.IsSignEvent` tells them, `evt.SignData()` reads their payload as a `SignWebhookData`: `EnvelopeId`, `Title`,
`Status`, and the recipient, the reason or the digests); seal mandates: `seal_mandate.activated`,
`seal_mandate.canceled`, `seal_mandate.revoked`, `seal_mandate.expired`.

```csharp
if (evt.SignData() is { Status: "completed" } signed)
	await Archive(signed.EnvelopeId, signed.FinalSha256); // then download it: sculdoc.Sign.DocumentAsync(signed.EnvelopeId)
```

## Sculdoc Sign

Sculdoc Sign sends a PDF to recipients who sign it through the link e-mailed to them; the last signature seals the
final document with its evidence file. The calls, under `client.Sign`, need an API key with `sign` access (it sees the
envelopes only): render with a `render` key, then send with a `sign` key. The options are the generated
`SignEnvelopeCreate` and `SignRecipientInput` models; only the options you set are sent (the API applies its
defaults: parallel order, French, 30 days, a page of signatures for the signers no field places, the documents kept).

```csharp
using Sculdoc.Client.Generated.Model;

using var signer = new SculdocClient(new SculdocClientOptions
{
	BaseUrl = "https://sculdoc.com",
	ApiKey = Environment.GetEnvironmentVariable("SCULDOC_SIGN_KEY")!,
});

// generate, then have it signed: the stored PDF of a render, sent as it is
var envelope = await signer.Sign.FromRenderAsync(pdf.RenderId, new SignEnvelopeCreate("Contract INV-0042",
	[new SignRecipientInput("Ada Lovelace", "ada@example.com", key: "client", preset: SignPreset.Reinforced, phone: "+33612345678")],
	documentType: SignEnvelopeCreate.DocumentTypeEnum.ServiceAgreement,
	send: true));

// any PDF, uploaded as multipart: the anchors {{sign:client}} of its text place the fields of the recipient `client`
var draft = await signer.Sign.CreateAsync(await File.ReadAllBytesAsync("agreement.pdf"), "agreement.pdf",
	new SignEnvelopeCreate("Service agreement",
		[new SignRecipientInput("Ada Lovelace", "ada@example.com", key: "client",
			verifications: new List<SignVerificationKind> { SignVerificationKind.EmailLink, SignVerificationKind.EmailCode })],
		keepDocuments: false)); // keep the evidence only, once the envelope is closed
await signer.Sign.SendAsync(draft.Id);
```

- **Recipients**: `name`, `email`, `role` (`Signer`, `Approver`, `Cc`), `routingOrder` (with `signingOrder:
  Sequential`), and what Sculdoc checks before their signature: `verifications` (`EmailLink`, `EmailCode`, `SmsCode`)
  or a `preset` (`Simple`, `Reinforced`: link and code by SMS to `phone`). The level is deduced from them;
  `Sign.GuideAsync()` gives the recommended and minimum level of each `documentType` (an envelope under the minimum is
  refused unless `levelAcknowledged: true`).
- **Fields**: anchors in the text of the PDF (`{{sign:<key>}}`, `{{sign:<key>:initials}}`, `:date`, `:name`, with an
  optional size `:60x20` in mm), signature fields already in the PDF or coordinates (`fields`), or
  `Sign.SetFieldsAsync` on a draft; a page of signatures is added for the signers no field places (`signaturePage`).
- **Follow-up**: `GetAsync` (journal and check of its chain), `ListAsync`, `OverviewAsync`, `RemindAsync`,
  `ReassignAsync` (correct an address), `UnblockOtpAsync`, `SigningUrlAsync` (a one-hour link for a recipient your
  application identified), `CancelAsync`, `DuplicateAsync`, `DeleteAsync` (a draft).
- **Documents**: `DocumentAsync(id, SignDocumentVersion.Final | Prepared | Original)`, `ProofAsync(id)` (the evidence
  file), `PageAsync(id, page)` (PNG of a page), `AppearanceAsync(id, recipientId)`, as byte arrays.
- **Verification**: `VerifyAsync(pdf)` checks every signature of a PDF and finds its envelope; `VerifyDigestAsync`
  asks whether an envelope recorded a document of this SHA-256. Public: any key may call it.

Errors of Sign are the typed exceptions above with a `sign.*` code, e.g. `ConflictException` `sign.not_draft` when
sending an envelope already sent, `ValidationException` `sign.level_below_minimum`.

## Reference

| Method | Description |
|---|---|
| `RenderAsync(template, version, data, options?)` | Synchronous render of a pinned version, PDF streamed (`RenderedPdf`) |
| `RenderAsync(RenderRequest, options?)` | Synchronous render from a full request |
| `GetRenderAsync(id)` | Details of a render |
| `GetDocumentAsync(id)` | Signed URL of a stored PDF (a render, or an item of a batch) |
| `SubmitJobAsync(request, idempotencyKey?)` | Submit an asynchronous job (one document or a batch) |
| `GetJobAsync(id)` | Status of a job |
| `WaitForJobAsync(id, options?)` | Poll until the job ends |
| `RunJobAsync(request, idempotencyKey?, options?)` | `SubmitJobAsync`, then `WaitForJobAsync` |
| `JobItemsAsync(id, status?, limit?, cursor?)` | Documents of a batch, paginated |
| `JobOutputAsync(id)` | Signed URL of the ZIP archive or merged PDF of a batch |
| `ValidateAsync(template, version, data)` | Check data against the contract of a version, without rendering |
| `ValidateAsync(ValidateRequest)` | Same, from a full request |
| `TemplatesAsync()` | Templates visible to the API key |
| `VersionsAsync(template)` | Versions of a template |
| `VersionAsync(template, version)` | One version (a number or `"latest"`) |
| `SchemaAsync(template, version)` | JSON Schema of the data of a version |
| `Sign.CreateAsync`, `FromRenderAsync`, `GetAsync`, `ListAsync`, `SendAsync`, `SetFieldsAsync`, `PageAsync`, `RemindAsync`, `ReassignAsync`, `UnblockOtpAsync`, `DuplicateAsync`, `OverviewAsync`, `SigningUrlAsync`, `CancelAsync`, `DeleteAsync`, `DocumentAsync`, `ProofAsync`, `AppearanceAsync`, `GuideAsync`, `VerifyAsync`, `VerifyDigestAsync` | Sculdoc Sign |
| `Webhooks.Verify(secret, signatureHeader, rawBody, tolerance?)` | Verify a webhook delivery and return its event |

Every method takes an optional `CancellationToken`.

## Example

`examples/RenderCertificate` validates data, renders a pinned version, runs a batch and handles a typed exception.
`examples/SendForSignature` sends a render for signature by its id, uploads a PDF whose anchors place the fields,
sends it, hands a signing URL to a recipient, verifies a PDF and cancels. They run against any Sculdoc API:

```bash
SCULDOC_API_KEY=sk_… SCULDOC_TEMPLATE=certificate SCULDOC_VERSION=1 SCULDOC_DATA=data.json \
	dotnet run --project examples/RenderCertificate
SCULDOC_API_KEY=sk_… SCULDOC_SIGN_KEY=sk_… SCULDOC_TEMPLATE=certificate SCULDOC_VERSION=1 SCULDOC_DATA=data.json \
	SCULDOC_SIGN_PDF=agreement.pdf dotnet run --project examples/SendForSignature
```

## Versioning

The official clients (TypeScript, Python, Java, .NET, PHP and Go) share one version number and are released together,
following [Semantic Versioning](https://semver.org): a minor version adds operations of the API, and only a major
version removes or changes one. They call version 1 of the API (`/v1`), whose changes are only additions: a client
keeps working when the API evolves. Each release is described in
[CHANGELOG.md](https://github.com/Supscale/sculdoc-dotnet/blob/main/CHANGELOG.md).

## Support

- [Integration guide](https://sculdoc.com/en/docs/integration) · [Webhooks](https://sculdoc.com/en/docs/webhooks)
- [Sculdoc Sign](https://sculdoc.com/en/docs/sign) · [Levels of signature](https://sculdoc.com/en/docs/sign-levels)
- [API reference](https://sculdoc.com/en/docs/api)
- Questions and bug reports: [issues of this repository](https://github.com/Supscale/sculdoc-dotnet/issues), or
  [contact@supscale.com](mailto:contact@supscale.com).

## Security

Please do not report a vulnerability in a public issue: follow
[SECURITY.md](https://github.com/Supscale/sculdoc-dotnet/blob/main/SECURITY.md).

## License

[Apache-2.0](https://github.com/Supscale/sculdoc-dotnet/blob/main/LICENSE). Copyright 2026 Supscale.
