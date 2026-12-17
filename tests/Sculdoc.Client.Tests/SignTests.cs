using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Sculdoc.Client.Generated.Model;
using Xunit;

namespace Sculdoc.Client.Tests;

public class SignTests
{
	// Answers of the API, as the local stack returned them (ids shortened)
	private const string Envelope =
		"""
		{"id":"env_1","title":"Contract","message":null,"status":"draft","signingOrder":"parallel","locale":"fr","expiresInDays":30,"expiresAt":null,
		 "reminderDays":[2,5],"document":{"name":"contract.pdf","pages":1,"bytes":26348,"source":"upload","renderId":null,
		 "originalSha256":"9691bdf2a9f5f423cf91902e6a196f375c8e18a423b165cef011c88c46735357","preparedSha256":null,"finalSha256":null,
		 "proofSha256":null,"kept":true,"availableUntil":null,"deletedAt":null},"policyVersion":"1.1","documentType":null,"documentCountry":null,
		 "levelAcknowledged":false,"createdBy":{"type":"api_key","id":"key_1","label":"API key"},"createdAt":"2026-11-30T23:16:02.180Z",
		 "sentAt":null,"completedAt":null,"declinedAt":null,"expiredAt":null,"canceledAt":null,"cancelReason":null,
		 "recipients":[{"id":"rcp_1","key":"client","name":"Ada","email":"ada@example.com","phone":null,"role":"signer","routingOrder":1,
		 "level":"simple","verifications":["email_link"],"phoneSource":null,"status":"pending","sentAt":null,"viewedAt":null,"consentedAt":null,
		 "signedAt":null,"declinedAt":null,"declineReason":null,"identification":null,"otpBlocked":false,"attestation":null,"appearance":null,
		 "reassignedAt":null,"nextReminderAt":null}]
		""";

	private const string Placement =
		"""
		,"fields":[{"id":"fld_1","recipientId":"rcp_1","type":"signature","page":0,"box":[71.1,421.77,212.83,464.29],"source":"anchor","name":null}],
		 "placement":{"pageSizes":[{"box":[0,0,595.28,841.89],"width":595.28,"height":841.89,"rotate":0,"cropBox":[0,0,595.28,841.89]}],
		 "pdfFields":[],"anchors":[{"box":[71.1,453.98,133.74,464.29],"kind":"signature","page":0,"text":"{{sign:client}}","recipient":"client"}],
		 "warnings":[],"hideAnchors":true,"signaturePage":"auto","invisibleSignatures":false}
		""";

	private const string Journal =
		"""
		,"events":[{"seq":1,"type":"envelope.created","recipientId":null,"at":"2026-11-30T23:16:02.196Z","actor":{"type":"api_key","id":"key_1",
		 "label":"API key","ip":null,"userAgent":"test"},"data":{"pages":1},
		 "prevHash":"0000000000000000000000000000000000000000000000000000000000000000","hash":"e7f259bb"}],
		 "chain":{"valid":true,"events":1,"head":"e7f259bb","broken":null}
		""";

	private const string Unsigned =
		"""{"document":{"sha256":"ab","bytes":4,"pages":1},"verdict":"unsigned","trusted":false,"level":null,"changesAfterLastSignature":null,"signatures":[],"record":null,"mandate":null}""";

	private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) => FakeHandler.Json(json, status);

	private static HttpResponseMessage Bytes(string type, params byte[] bytes)
	{
		var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
		response.Content.Headers.ContentType = new(type);
		return response;
	}

	// The parts of a multipart/form-data body: headers (lowercase names) and content
	private static List<(Dictionary<string, string> Headers, string Content)> Parts(HttpRequestMessage request, string body)
	{
		var type = request.Content!.Headers.ContentType!;
		Assert.Equal("multipart/form-data", type.MediaType);
		var boundary = type.Parameters.Single(p => p.Name == "boundary").Value!.Trim('"');
		return body.Split("--" + boundary)
			.Skip(1)
			.Where(part => !part.StartsWith("--", StringComparison.Ordinal))
			.Select(part =>
			{
				var split = part.IndexOf("\r\n\r\n", StringComparison.Ordinal);
				var headers = part[..split].Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
					.Select(line => line.Split(':', 2))
					.ToDictionary(kv => kv[0].Trim().ToLowerInvariant(), kv => kv[1].Trim());
				return (headers, part[(split + 4)..^2]);
			})
			.ToList();
	}

	[Fact]
	public async Task ChangesADraftBeforeItIsSent()
	{
		var handler = new FakeHandler(_ => Json(Envelope + Placement + "}"));
		using var client = FakeHandler.Client(handler);
		await client.Sign.UpdateAsync("env_1", new SignEnvelopeUpdate(title: "Devis v2",
			recipients: new List<SignRecipientUpdate> { new("Ada", "ada@example.com", id: "rcp_1") }), TestContext.Current.CancellationToken);
		var (request, body) = handler.Seen.Single();
		Assert.Equal(HttpMethod.Patch, request.Method);
		Assert.Equal("https://api.test/v1/sign/envelopes/env_1", request.RequestUri!.ToString());
		Assert.Equal("""{"title":"Devis v2","recipients":[{"id":"rcp_1","name":"Ada","email":"ada@example.com"}]}""", body);
	}

	[Fact]
	public async Task CreatesAnEnvelopeFromAPdfUploadedAsMultipart()
	{
		var handler = new FakeHandler(_ => Json(Envelope + Placement + "}", HttpStatusCode.Created));
		using var client = FakeHandler.Client(handler);
		var options = new SignEnvelopeCreate("Contract",
			[
				new SignRecipientInput("Ada", "ada@example.com", key: "client",
					verifications: new List<SignVerificationKind> { SignVerificationKind.EmailLink, SignVerificationKind.EmailCode }),
				new SignRecipientInput("Grace", "grace@example.com", preset: SignPreset.Simple),
			],
			keepDocuments: false, renderId: "rnd_ignored");
		var placed = await client.Sign.CreateAsync([1, 2, 3], "contract.pdf", options, TestContext.Current.CancellationToken);

		Assert.Equal(("env_1", SignEnvelopeStatus.Draft), (placed.Id, placed.Status));
		Assert.Equal(SignField.SourceEnum.Anchor, Assert.Single(placed.Fields).Source);
		var (request, body) = handler.Seen.Single();
		Assert.Equal(HttpMethod.Post, request.Method);
		Assert.Equal("https://api.test/v1/sign/envelopes", request.RequestUri!.ToString());
		Assert.Equal("sk_test", request.Headers.GetValues("x-api-key").Single());
		var parts = Parts(request, body!);
		Assert.Equal(2, parts.Count);
		var (envelopeHeaders, envelope) = parts[0];
		Assert.Contains("name=\"envelope\"", envelopeHeaders["content-disposition"]);
		Assert.False(envelopeHeaders.ContainsKey("content-type"));
		// only what is set: no signingOrder, locale, signaturePage, level, renderId or document
		Assert.Equal(
			"""{"title":"Contract","recipients":[{"name":"Ada","email":"ada@example.com","key":"client","verifications":["email_link","email_code"]},{"name":"Grace","email":"grace@example.com","preset":"simple"}],"keepDocuments":false}""",
			envelope);
		var (documentHeaders, document) = parts[1];
		Assert.Contains("name=\"document\"", documentHeaders["content-disposition"]);
		Assert.Contains("filename=\"contract.pdf\"", documentHeaders["content-disposition"]);
		Assert.Equal("application/pdf", documentHeaders["content-type"]);
		Assert.Equal("\u0001\u0002\u0003", document);
	}

	[Fact]
	public async Task SendsARenderForSignatureAndFollowsTheEnvelope()
	{
		var ct = TestContext.Current.CancellationToken;
		var handler = new FakeHandler(request => request.RequestUri!.AbsolutePath switch
		{
			"/v1/sign/envelopes" when request.Method == HttpMethod.Get => Json("""{"items":[""" + Envelope + "}],\"nextCursor\":null}"),
			"/v1/sign/envelopes" => Json(Envelope + Placement + "}", HttpStatusCode.Created),
			"/v1/sign/envelopes/env_1/fields" => Json(Envelope + Placement + "}"),
			"/v1/sign/envelopes/env_1" => Json(Envelope + Placement + Journal + "}"),
			"/v1/sign/envelopes/env_1/document" or "/v1/sign/envelopes/env_1/proof" => Bytes("application/pdf", 37, 80, 68, 70),
			"/v1/sign/envelopes/env_1/pages/0" => Bytes("image/png", 137, 80),
			"/v1/sign/envelopes/env_1/remind" => Json("""{"reminded":1}"""),
			"/v1/sign/envelopes/env_1/recipients/rcp_1/signing-url" =>
				Json("""{"url":"https://sculdoc.test/s/abc","expiresAt":"2026-12-01T12:00:00.000Z"}""", HttpStatusCode.Created),
			_ => Json(Envelope + "}"),
		});
		using var client = FakeHandler.Client(handler);
		var sign = client.Sign;

		await sign.FromRenderAsync("rnd_1", new SignEnvelopeCreate("Contract", [new SignRecipientInput("Ada", "ada@example.com")], send: true,
			documentType: SignEnvelopeCreate.DocumentTypeEnum.ServiceAgreement, levelAcknowledged: true), ct);
		var detail = await sign.GetAsync("env_1", ct);
		var page = await sign.ListAsync(status: SignEnvelopeStatus.Sent, q: "ada lovelace", from: new DateOnly(2026, 11, 1), limit: 20, ct: ct);
		await sign.CancelAsync("env_1", "Mistake", ct);
		await sign.CancelAsync("env_1", ct: ct);
		var reminded = await sign.RemindAsync("env_1", ["rcp_1"], ct);
		await sign.RemindAsync("env_1", ct: ct);
		await sign.ReassignAsync("env_1", "rcp_1", "ada@example.org", ct: ct);
		await sign.UnblockOtpAsync("env_1", "rcp_1", ct);
		var link = await sign.SigningUrlAsync("env_1", "rcp_1", ct);
		var pdf = await sign.DocumentAsync("env_1", ct: ct);
		var prepared = await sign.DocumentAsync("env_1", SignDocumentVersion.Prepared, ct);
		var png = await sign.PageAsync("env_1", 0, 600, ct);
		await sign.SetFieldsAsync("env_1", new SignFieldsUpdate(
			[new SignFieldsUpdateFieldsInner(default, new SignFieldsUpdateFieldsInnerAnyOf1("rcp_1", 0, [10m, 20m, 150m, 60m]))]), ct);

		var seen = handler.Seen;
		Assert.Equal(
			"""{"title":"Contract","recipients":[{"name":"Ada","email":"ada@example.com"}],"documentType":"service-agreement","levelAcknowledged":true,"send":true,"renderId":"rnd_1"}""",
			seen[0].Body);
		Assert.Equal("application/json", seen[0].Request.Content!.Headers.ContentType!.MediaType);
		Assert.True(detail.Chain.Valid);
		Assert.Equal(SignEvent.TypeEnum.EnvelopeCreated, Assert.Single(detail.Events).Type);
		Assert.Equal("env_1", Assert.Single(page.Items).Id);
		Assert.Equal("https://api.test/v1/sign/envelopes?status=sent&q=ada%20lovelace&from=2026-11-01&limit=20", seen[2].Request.RequestUri!.AbsoluteUri);
		Assert.Equal(("https://api.test/v1/sign/envelopes/env_1/cancel", """{"reason":"Mistake"}"""), (seen[3].Request.RequestUri!.ToString(), seen[3].Body));
		Assert.Equal("""{"reason":null}""", seen[4].Body);
		Assert.Equal((1, """{"recipientIds":["rcp_1"]}"""), (reminded.Reminded, seen[5].Body));
		Assert.Null(seen[6].Body);
		Assert.Equal(("https://api.test/v1/sign/envelopes/env_1/recipients/rcp_1/reassign", """{"email":"ada@example.org"}"""),
			(seen[7].Request.RequestUri!.ToString(), seen[7].Body));
		Assert.Equal((HttpMethod.Post, "https://api.test/v1/sign/envelopes/env_1/recipients/rcp_1/otp/unblock"),
			(seen[8].Request.Method, seen[8].Request.RequestUri!.ToString()));
		Assert.Equal("https://sculdoc.test/s/abc", link.Url);
		Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf));
		Assert.Equal(("https://api.test/v1/sign/envelopes/env_1/document?version=final", "application/pdf"),
			(seen[10].Request.RequestUri!.ToString(), seen[10].Request.Headers.Accept.Single().MediaType));
		Assert.Equal(4, prepared.Length);
		Assert.EndsWith("/document?version=prepared", seen[11].Request.RequestUri!.ToString());
		Assert.Equal(new byte[] { 137, 80 }, png);
		Assert.Equal(("https://api.test/v1/sign/envelopes/env_1/pages/0?width=600", "image/png"),
			(seen[12].Request.RequestUri!.ToString(), seen[12].Request.Headers.Accept.Single().MediaType));
		Assert.Equal((HttpMethod.Put, """{"fields":[{"recipient":"rcp_1","page":0,"box":[10,20,150,60]}]}"""), (seen[13].Request.Method, seen[13].Body));
	}

	[Fact]
	public async Task VerifiesASignedPdfOrADigest()
	{
		var handler = new FakeHandler(_ => Json(Unsigned));
		using var client = FakeHandler.Client(handler);
		var ct = TestContext.Current.CancellationToken;

		var verification = await client.Sign.VerifyAsync("%PDF"u8.ToArray(), "final.pdf", ct);
		Assert.Equal(SignVerification.VerdictEnum.Unsigned, verification.Verdict);
		var (request, body) = handler.Seen[0];
		Assert.Equal("https://api.test/v1/sign/public/verify", request.RequestUri!.ToString());
		var (headers, content) = Assert.Single(Parts(request, body!));
		Assert.Contains("name=\"document\"", headers["content-disposition"]);
		Assert.Contains("filename=\"final.pdf\"", headers["content-disposition"]);
		Assert.Equal("%PDF", content);

		await client.Sign.VerifyDigestAsync("env_1", new string('a', 64), ct);
		Assert.Equal("application/json", handler.Seen[1].Request.Content!.Headers.ContentType!.MediaType);
		Assert.Equal($$"""{"envelopeId":"env_1","sha256":"{{new string('a', 64)}}"}""", handler.Seen[1].Body);
	}

	[Fact]
	public async Task TypesTheErrorsOfSign()
	{
		using var client = FakeHandler.Client(new FakeHandler(_ => Json(
			"""{"error":{"code":"sign.not_draft","message":"the envelope is not a draft","issues":[]},"requestId":"req_9"}""",
			HttpStatusCode.Conflict)));
		var e = await Assert.ThrowsAsync<ConflictException>(() => client.Sign.SendAsync("env_1", TestContext.Current.CancellationToken));
		Assert.Equal((409, "sign.not_draft", "req_9"), (e.Status, e.Code, e.RequestId));
	}

	[Fact]
	public void RecognizesTheWebhookEventsOfSign()
	{
		const string secret = "whsec_test";
		const long now = 1_764_000_000;
		const string body =
			"""{"id":"evt_1","type":"envelope.completed","createdAt":"2026-11-28T10:00:00.000Z","organizationId":"org_1","data":{"envelopeId":"env_1","title":"Contract","status":"completed","finalSha256":"f","proofSha256":"p"}}""";
		var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{now}.{body}"));
		var e = Webhooks.Verify(secret, $"t={now},v1={Convert.ToHexString(mac).ToLowerInvariant()}", body,
			now: DateTimeOffset.FromUnixTimeSeconds(now));

		Assert.True(e.IsSignEvent);
		var data = e.SignData();
		Assert.NotNull(data);
		Assert.Equal(new SignWebhookData("env_1", "Contract", "completed", null, null, null, "f", "p"), data);
		var job = e with { Type = "job.completed", Data = JsonDocument.Parse("""{"jobId":"job_1"}""").RootElement };
		Assert.False(job.IsSignEvent);
		Assert.Null(job.SignData());
	}
}
