// Tour of Sculdoc Sign against a Sculdoc API: render a document and send it for signature by its render id, upload a
// PDF whose anchors place the fields, send it, hand a signing URL to a recipient, verify a PDF, then cancel both
// envelopes and handle a typed error. Two keys: one of access `render` renders, one of access `sign` sends.
//
//   SCULDOC_API_KEY   API key of access `render` (or `publish`) of the organization (required)
//   SCULDOC_SIGN_KEY  API key of access `sign` of the same organization (required)
//   SCULDOC_URL       origin of the API (default https://sculdoc.com)
//   SCULDOC_TEMPLATE  slug of a published template (default certificate)
//   SCULDOC_VERSION   version number to pin (default 1)
//   SCULDOC_DATA      JSON file with data following the contract of that version (required)
//   SCULDOC_SIGN_PDF  PDF with the anchors {{sign:client}} and {{sign:provider}} (required:
//                     examples/sign/service-agreement.pdf of the repository)
//
//   dotnet run --project examples/SendForSignature
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Sculdoc.Client;
using Sculdoc.Client.Generated.Model;

static string Env(string name, string? fallback = null) =>
	Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
		? value
		: fallback ?? throw new InvalidOperationException($"{name} is required");

static string Status(SignEnvelopeStatus status) => SignEnvelopeStatusValueConverter.ToJsonValue(status);

var baseUrl = Env("SCULDOC_URL", "https://sculdoc.com");
// #region sample
// one key renders, the other sends for signature
using var renderer = new SculdocClient(new SculdocClientOptions { BaseUrl = baseUrl, ApiKey = Env("SCULDOC_API_KEY") });
using var sculdoc = new SculdocClient(new SculdocClientOptions { BaseUrl = baseUrl, ApiKey = Env("SCULDOC_SIGN_KEY") });
// #endregion

// 1. Generate, then have it signed: the stored PDF of a render is sent as it is (a page of signatures is added for
//    the signer no field places); the `simple` preset verifies the signer by the link e-mailed to them
var template = Env("SCULDOC_TEMPLATE", "certificate");
var version = int.Parse(Env("SCULDOC_VERSION", "1"), CultureInfo.InvariantCulture);
var data = JsonNode.Parse(File.ReadAllText(Env("SCULDOC_DATA")))
	?? throw new InvalidOperationException("SCULDOC_DATA is empty");
// #region sample
var rendered = await renderer.RenderAsync(template, version, data);
var fromRender = await sculdoc.Sign.FromRenderAsync(rendered.RenderId, new SignEnvelopeCreate($"{template} v{version}",
	[new SignRecipientInput("Ada Example", "ada@example.com", key: "client", preset: SignPreset.Simple)],
	send: true));
// #endregion
await rendered.DisposeAsync();
Console.WriteLine($"envelope {fromRender.Id} (render {rendered.RenderId}): {Status(fromRender.Status)}");

// 2. Upload a PDF: its anchors place the fields of each recipient by its key; the client also confirms a code
//    e-mailed to them, and only the evidence is kept once the envelope is closed (`KeepDocuments: false`)
var pdf = await File.ReadAllBytesAsync(Env("SCULDOC_SIGN_PDF"));
var draft = await sculdoc.Sign.CreateAsync(pdf, "service-agreement.pdf", new SignEnvelopeCreate("Service agreement",
	[
		new SignRecipientInput("Ada Example", "ada@example.com", key: "client",
			verifications: new List<SignVerificationKind> { SignVerificationKind.EmailLink, SignVerificationKind.EmailCode }),
		new SignRecipientInput("Grace Example", "grace@example.com", key: "provider", preset: SignPreset.Simple),
	],
	documentType: SignEnvelopeCreate.DocumentTypeEnum.ServiceAgreement,
	keepDocuments: false));
foreach (var r in draft.Recipients)
{
	var fields = draft.Fields.Where(f => f.RecipientId == r.Id)
		.Select(f => $"{SignFieldTypeValueConverter.ToJsonValue(f.Type)} ({SignField.SourceEnumToJsonValue(f.Source)})");
	var verifications = r.Verifications.Select(SignVerificationKindValueConverter.ToJsonValue);
	Console.WriteLine($"  {r.Key}: level {SignLevelValueConverter.ToJsonValue(r.Level)}, {string.Join("+", verifications)}, fields {string.Join(", ", fields)}");
}

// 3. Send the draft, then hand a signing URL (one hour) to a recipient your application identified itself
var sent = await sculdoc.Sign.SendAsync(draft.Id);
var provider = sent.Recipients.FirstOrDefault(r => r.Key == "provider")
	?? throw new InvalidOperationException("no provider in the envelope");
var link = await sculdoc.Sign.SigningUrlAsync(sent.Id, provider.Id);
Console.WriteLine($"envelope {sent.Id}: {Status(sent.Status)}, signing URL of {provider.Name} until {link.ExpiresAt.ToUniversalTime():yyyy-MM-ddTHH:mm:ss.fffZ}");
var detail = await sculdoc.Sign.GetAsync(sent.Id);
Console.WriteLine($"journal: {detail.Events.Count} event(s), chain {(detail.Chain.Valid ? "valid" : "BROKEN")}");

// 4. Public verification of a PDF (anyone may call it): the document to sign carries no signature yet
var prepared = await sculdoc.Sign.DocumentAsync(sent.Id, SignDocumentVersion.Prepared);
var verification = await sculdoc.Sign.VerifyAsync(prepared, "service-agreement.pdf");
Console.WriteLine($"verification of the document to sign: {SignVerification.VerdictEnumToJsonValue(verification.Verdict)}");

// 5. Cancel both envelopes; a canceled envelope cannot be sent again: a ConflictException with its stable code
foreach (var id in new[] { fromRender.Id, sent.Id }) await sculdoc.Sign.CancelAsync(id, "Example");
try
{
	await sculdoc.Sign.SendAsync(sent.Id);
	throw new InvalidOperationException("a canceled envelope should not be sent");
}
catch (ConflictException e)
{
	Console.WriteLine($"refused as expected: {e.Status} {e.Code}, request {e.RequestId}");
}
return 0;
