using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Sculdoc.Client.Generated.Model;

namespace Sculdoc.Client;

/// <summary>Which PDF of an envelope <see cref="SignClient.DocumentAsync"/> downloads.</summary>
public enum SignDocumentVersion
{
	/// <summary>The sealed document with its evidence file attached, once the envelope is completed.</summary>
	Final,

	/// <summary>The document the recipients sign: page of signatures added, anchors masked.</summary>
	Prepared,

	/// <summary>The document as it stands, with the signatures applied so far (the final one once completed).</summary>
	Current,

	/// <summary>The PDF as it was uploaded or rendered.</summary>
	Original,
}

/// <summary>
/// Sculdoc Sign (<see cref="SculdocClient.Sign"/>): any PDF, or a render of the organization, sent to recipients who
/// sign it through the link e-mailed to them; the last signature seals the final document with its evidence file
/// (webhook events <c>envelope.*</c> and <c>recipient.*</c>). The calls need an API key of access <c>sign</c>; the
/// public verification accepts any key. Errors are the typed exceptions of the client with a <c>sign.*</c> code, e.g.
/// <see cref="ConflictException"/> <c>sign.not_draft</c>.
/// </summary>
public sealed class SignClient
{
	private readonly SculdocClient _client;

	internal SignClient(SculdocClient client) => _client = client;

	/// <summary>
	/// Creates an envelope from a PDF (25 MB at most, uploaded as multipart); a draft unless <c>Send</c> is true. The
	/// anchors of its text (<c>{{sign:client}}</c>, <c>{{sign:client:initials}}</c>) place the fields of each recipient
	/// by its <c>Key</c>. Only the options set are sent (the API applies its defaults: parallel order, French, 30 days,
	/// a page of signatures for the signers no field places, the documents kept); <c>RenderId</c> and <c>Document</c>
	/// of <paramref name="options"/> are ignored.
	/// </summary>
	/// <param name="pdf">The PDF.</param>
	/// <param name="fileName">Name of the document, e.g. <c>agreement.pdf</c>.</param>
	/// <param name="options">Title, recipients, fields and terms of the envelope.</param>
	/// <param name="ct">Cancellation of the call.</param>
	/// <returns>The envelope with its fields and what was read of its document (page sizes, fields of the PDF, anchors, warnings).</returns>
	public async Task<SignEnvelopePlaced> CreateAsync(byte[] pdf, string fileName, SignEnvelopeCreate options, CancellationToken ct = default)
	{
		var form = PdfForm(pdf, fileName, ("envelope", new ByteArrayContent(RequestJson.SignEnvelope(options))));
		using var response = await _client.SendContentAsync(HttpMethod.Post, "/sign/envelopes", form, "application/json", null,
			HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
		return await _client.ReadAsync<SignEnvelopePlaced>(response, ct).ConfigureAwait(false);
	}

	/// <summary>
	/// Sends the stored PDF of a render of the organization for signature, as it is. Only the options set are sent;
	/// <c>RenderId</c> and <c>Document</c> of <paramref name="options"/> are replaced by <paramref name="renderId"/>.
	/// </summary>
	/// <param name="renderId">Id of the render (<see cref="RenderedPdf.RenderId"/>).</param>
	/// <param name="options">Title, recipients, fields and terms of the envelope.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public async Task<SignEnvelopePlaced> FromRenderAsync(string renderId, SignEnvelopeCreate options, CancellationToken ct = default)
	{
		using var response = await Post("/sign/envelopes", RequestJson.SignEnvelope(options, renderId), ct).ConfigureAwait(false);
		return await _client.ReadAsync<SignEnvelopePlaced>(response, ct).ConfigureAwait(false);
	}

	/// <summary>An envelope with its fields, its placement, its chained journal and the check of its chain.</summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<SignEnvelopeDetail> GetAsync(string id, CancellationToken ct = default) =>
		_client.GetAsync<SignEnvelopeDetail>(Envelope(id), ct);

	/// <summary>One page of the envelopes of the organization, the most recent first; only the filters given are sent.</summary>
	/// <param name="status">State of the envelopes.</param>
	/// <param name="q">Title, or name or e-mail of a recipient.</param>
	/// <param name="from">First day of creation (UTC).</param>
	/// <param name="to">Last day of creation (UTC).</param>
	/// <param name="limit">Size of the page.</param>
	/// <param name="cursor"><c>NextCursor</c> of the previous page.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<ListSignEnvelopes200Response> ListAsync(SignEnvelopeStatus? status = null, string? q = null, DateOnly? from = null,
		DateOnly? to = null, int? limit = null, string? cursor = null, CancellationToken ct = default)
	{
		var query = new List<string>();
		if (status is { } s) query.Add($"status={SignEnvelopeStatusValueConverter.ToJsonValue(s)}");
		if (q is not null) query.Add($"q={Uri.EscapeDataString(q)}");
		if (from is { } f) query.Add($"from={f.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
		if (to is { } t) query.Add($"to={t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
		if (limit is { } l) query.Add($"limit={l.ToString(CultureInfo.InvariantCulture)}");
		if (cursor is not null) query.Add($"cursor={Uri.EscapeDataString(cursor)}");
		return _client.GetAsync<ListSignEnvelopes200Response>("/sign/envelopes" + (query.Count > 0 ? "?" + string.Join("&", query) : ""), ct);
	}

	/// <summary>Sends a draft to its recipients.</summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="ct">Cancellation of the call.</param>
	/// <exception cref="ConflictException"><c>sign.not_draft</c>: the envelope was already sent, or canceled.</exception>
	public Task<SignEnvelope> SendAsync(string id, CancellationToken ct = default) => PostAsync<SignEnvelope>($"{Envelope(id)}/send", null, ct);

	/// <summary>Changes a draft before it is sent: its terms and, when given, the whole list of its recipients.</summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="update">The terms changed (the others stay); a recipient kept by its <c>Id</c> keeps its fields.</param>
	/// <param name="ct">Cancellation of the call.</param>
	/// <exception cref="ConflictException"><c>sign.not_draft</c>: the envelope was already sent.</exception>
	public async Task<SignEnvelopePlaced> UpdateAsync(string id, SignEnvelopeUpdate update, CancellationToken ct = default)
	{
		using var response = await _client.SendContentAsync(HttpMethod.Patch, Envelope(id),
			SculdocClient.JsonContent(RequestJson.SignEnvelopeUpdate(update)), "application/json", null, HttpCompletionOption.ResponseContentRead, ct)
			.ConfigureAwait(false);
		return await _client.ReadAsync<SignEnvelopePlaced>(response, ct).ConfigureAwait(false);
	}

	/// <summary>Places the fields of a draft by hand (they replace all its fields).</summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="fields">Rectangles in points from the bottom left, or fields of the PDF by name.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public async Task<SignEnvelopePlaced> SetFieldsAsync(string id, SignFieldsUpdate fields, CancellationToken ct = default)
	{
		using var response = await _client.SendContentAsync(HttpMethod.Put, $"{Envelope(id)}/fields",
			SculdocClient.JsonContent(RequestJson.SignFields(fields)), "application/json", null, HttpCompletionOption.ResponseContentRead, ct)
			.ConfigureAwait(false);
		return await _client.ReadAsync<SignEnvelopePlaced>(response, ct).ConfigureAwait(false);
	}

	/// <summary>A page of the original document as a PNG image.</summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="page">Page, from 0.</param>
	/// <param name="width">Width in pixels: 600, 1000 or 1600.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<byte[]> PageAsync(string id, int page, int width = 1000, CancellationToken ct = default) =>
		BytesAsync($"{Envelope(id)}/pages/{page.ToString(CultureInfo.InvariantCulture)}?width={width.ToString(CultureInfo.InvariantCulture)}",
			"image/png", ct);

	/// <summary>Reminds every recipient awaited, or those given; besides, the API reminds them on the days of <c>ReminderDays</c>.</summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="recipientIds">Ids of the recipients to remind; all those awaited when null.</param>
	/// <param name="ct">Cancellation of the call.</param>
	/// <returns>How many recipients were reminded (<c>Reminded</c>).</returns>
	public Task<RemindSignEnvelope200Response> RemindAsync(string id, IEnumerable<string>? recipientIds = null, CancellationToken ct = default) =>
		PostAsync<RemindSignEnvelope200Response>($"{Envelope(id)}/remind",
			recipientIds is null ? null : RequestJson.Properties(("recipientIds", recipientIds)), ct);

	/// <summary>Corrects the address (and the name) of a recipient who has not signed: a new link, the former one revoked.</summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="recipientId">Id of the recipient.</param>
	/// <param name="email">New e-mail address.</param>
	/// <param name="name">New name; unchanged when null.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<SignEnvelope> ReassignAsync(string id, string recipientId, string email, string? name = null, CancellationToken ct = default) =>
		PostAsync<SignEnvelope>($"{Recipient(id, recipientId)}/reassign",
			name is null ? RequestJson.Properties(("email", email)) : RequestJson.Properties(("email", email), ("name", name)), ct);

	/// <summary>Unblocks a recipient blocked by wrong one-time codes (their number checked with them): the wrong codes before no longer count.</summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="recipientId">Id of the recipient.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<SignEnvelope> UnblockOtpAsync(string id, string recipientId, CancellationToken ct = default) =>
		PostAsync<SignEnvelope>($"{Recipient(id, recipientId)}/otp/unblock", null, ct);

	/// <summary>A new draft with the document, the terms and the recipients of an envelope.</summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<SignEnvelope> DuplicateAsync(string id, CancellationToken ct = default) =>
		PostAsync<SignEnvelope>($"{Envelope(id)}/duplicate", null, ct);

	/// <summary>The envelopes of the organization at a glance: drafts, awaiting signatures, closed this month.</summary>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<SignOverview> OverviewAsync(CancellationToken ct = default) => _client.GetAsync<SignOverview>("/sign/overview", ct);

	/// <summary>
	/// A signing URL (one hour) for a recipient your application identified itself: open it in a new window or a web
	/// view (the page refuses to be framed); the evidence file says so (<c>sender-app</c>).
	/// </summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="recipientId">Id of the recipient.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<SignRecipientUrl> SigningUrlAsync(string id, string recipientId, CancellationToken ct = default) =>
		PostAsync<SignRecipientUrl>($"{Recipient(id, recipientId)}/signing-url", null, ct);

	/// <summary>Cancels an envelope: its links stop working; a canceled envelope cannot be sent again.</summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="reason">Reason given to the recipients and kept in the journal.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<SignEnvelope> CancelAsync(string id, string? reason = null, CancellationToken ct = default) =>
		PostAsync<SignEnvelope>($"{Envelope(id)}/cancel", RequestJson.Properties(("reason", reason)), ct);

	/// <summary>Deletes a draft only: a sent envelope is kept (cancel it).</summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public async Task DeleteAsync(string id, CancellationToken ct = default)
	{
		using var response = await _client.SendContentAsync(HttpMethod.Delete, Envelope(id), null, "application/json", null,
			HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
	}

	/// <summary>
	/// A PDF of the envelope: <see cref="SignDocumentVersion.Final"/> (sealed, evidence file attached) once completed,
	/// <see cref="SignDocumentVersion.Current"/> (as it stands, with the signatures applied so far),
	/// <see cref="SignDocumentVersion.Prepared"/> (the document the recipients sign) or the
	/// <see cref="SignDocumentVersion.Original"/>.
	/// </summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="version">Which PDF.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<byte[]> DocumentAsync(string id, SignDocumentVersion version = SignDocumentVersion.Final, CancellationToken ct = default)
	{
		var name = version switch
		{
			SignDocumentVersion.Prepared => "prepared",
			SignDocumentVersion.Current => "current",
			SignDocumentVersion.Original => "original",
			_ => "final",
		};
		return BytesAsync($"{Envelope(id)}/document?version={name}", "application/pdf", ct);
	}

	/// <summary>The evidence file of the envelope (PDF).</summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<byte[]> ProofAsync(string id, CancellationToken ct = default) => BytesAsync($"{Envelope(id)}/proof", "application/pdf", ct);

	/// <summary>The image of the signature a recipient drew, typed or imported (PNG), once they signed.</summary>
	/// <param name="id">Id of the envelope.</param>
	/// <param name="recipientId">Id of the recipient.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<byte[]> AppearanceAsync(string id, string recipientId, CancellationToken ct = default) =>
		BytesAsync($"{Recipient(id, recipientId)}/appearance", "image/png", ct);

	/// <summary>
	/// The guide "which level for which document" (public): each <c>documentType</c> with its recommended and minimum
	/// levels. An envelope under the minimum of its type is refused unless <c>LevelAcknowledged</c> is true.
	/// </summary>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<SignGuide> GuideAsync(CancellationToken ct = default) => _client.GetAsync<SignGuide>("/sign/guide", ct);

	/// <summary>
	/// Public verification of a signed PDF (read in memory, never stored; any key may call it): each signature, the
	/// verdict (<c>valid</c>, <c>modified</c>, <c>invalid</c>, <c>unsigned</c>) and the envelope of Sculdoc Sign it
	/// belongs to (<c>Record</c>).
	/// </summary>
	/// <param name="pdf">The PDF.</param>
	/// <param name="fileName">Name of the file sent.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public async Task<SignVerification> VerifyAsync(byte[] pdf, string fileName = "document.pdf", CancellationToken ct = default)
	{
		using var response = await _client.SendContentAsync(HttpMethod.Post, "/sign/public/verify", PdfForm(pdf, fileName),
			"application/json", null, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
		return await _client.ReadAsync<SignVerification>(response, ct).ConfigureAwait(false);
	}

	/// <summary>Whether an envelope recorded a document of this SHA-256 digest (<c>Record</c>), without sending the PDF.</summary>
	/// <param name="envelopeId">Id of the envelope.</param>
	/// <param name="sha256">SHA-256 of the document, in hexadecimal.</param>
	/// <param name="ct">Cancellation of the call.</param>
	public Task<SignVerification> VerifyDigestAsync(string envelopeId, string sha256, CancellationToken ct = default) =>
		PostAsync<SignVerification>("/sign/public/verify", RequestJson.Properties(("envelopeId", envelopeId), ("sha256", sha256)), ct);

	// ---- plumbing -----------------------------------------------------------------------------------------------

	private static string Envelope(string id) => $"/sign/envelopes/{SculdocClient.Segment(id)}";

	private static string Recipient(string id, string recipientId) => $"{Envelope(id)}/recipients/{SculdocClient.Segment(recipientId)}";

	// Quoted parameter of a Content-Disposition header, as browsers write it (System.Net.Http leaves tokens unquoted).
	private static string Quoted(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

	// The multipart body of a PDF: the text parts given (without content type, as form fields), then the file part
	// `document` (application/pdf).
	private static MultipartFormDataContent PdfForm(byte[] pdf, string fileName, params (string Name, HttpContent Content)[] fields)
	{
		var form = new MultipartFormDataContent();
		foreach (var (name, content) in fields)
		{
			content.Headers.ContentType = null;
			content.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = Quoted(name) };
			form.Add(content);
		}
		var document = new ByteArrayContent(pdf);
		document.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
		document.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = Quoted("document"), FileName = Quoted(fileName) };
		form.Add(document);
		return form;
	}

	private Task<HttpResponseMessage> Post(string path, byte[]? body, CancellationToken ct) =>
		_client.SendContentAsync(HttpMethod.Post, path, SculdocClient.JsonContent(body), "application/json", null,
			HttpCompletionOption.ResponseContentRead, ct);

	private async Task<T> PostAsync<T>(string path, byte[]? body, CancellationToken ct)
	{
		using var response = await Post(path, body, ct).ConfigureAwait(false);
		return await _client.ReadAsync<T>(response, ct).ConfigureAwait(false);
	}

	private async Task<byte[]> BytesAsync(string path, string accept, CancellationToken ct)
	{
		using var response = await _client.SendContentAsync(HttpMethod.Get, path, null, accept, null, HttpCompletionOption.ResponseContentRead, ct)
			.ConfigureAwait(false);
		return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
	}
}
