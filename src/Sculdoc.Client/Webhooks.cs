using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Sculdoc.Client;

/// <summary>An event delivered to a webhook or to the <c>callbackUrl</c> of a job.</summary>
/// <param name="Id">Id of the event: dedupe on it, a delivery may be retried.</param>
/// <param name="Type">
/// <c>job.completed</c>, <c>job.failed</c>, <c>job.lost</c>, <c>version.published</c>, <c>version.deprecated</c>,
/// <c>import.completed</c>, <c>import.failed</c>, <c>library.version.published</c>, <c>conformance.failed</c>; Sculdoc
/// Sign: <c>envelope.sent</c>, <c>envelope.viewed</c>, <c>recipient.signed</c>, <c>recipient.declined</c>,
/// <c>envelope.completed</c>, <c>envelope.expired</c>, <c>envelope.canceled</c>; seal mandates:
/// <c>seal_mandate.activated</c>, <c>seal_mandate.canceled</c>, <c>seal_mandate.revoked</c>, <c>seal_mandate.expired</c>.
/// </param>
/// <param name="CreatedAt">When the event occurred.</param>
/// <param name="OrganizationId">Organization of the event.</param>
/// <param name="Data">Payload of the event.</param>
public sealed record WebhookEvent(string Id, string Type, DateTimeOffset CreatedAt, string OrganizationId, JsonElement Data)
{
	/// <summary>Whether the event is one of Sculdoc Sign (<c>envelope.*</c>, <c>recipient.*</c>), whose payload <see cref="SignData"/> reads.</summary>
	public bool IsSignEvent => Type.StartsWith("envelope.", StringComparison.Ordinal) || Type.StartsWith("recipient.", StringComparison.Ordinal);

	/// <summary>The payload of an event of Sculdoc Sign; null for the other events.</summary>
	public SignWebhookData? SignData()
	{
		if (!IsSignEvent || Data.ValueKind != JsonValueKind.Object) return null;
		return new SignWebhookData(Text("envelopeId") ?? "", Text("title") ?? "", Text("status") ?? "", Text("recipientId"), Text("email"),
			Text("reason"), Text("finalSha256"), Text("proofSha256"));
	}

	private string? Text(string name) =>
		Data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

/// <summary>
/// Payload of the events of Sculdoc Sign (<c>envelope.*</c>, <c>recipient.*</c>): the envelope, and the recipient
/// (<c>recipient.*</c>, <c>envelope.viewed</c>), the reason (<c>recipient.declined</c>, <c>envelope.canceled</c>) or the
/// digests (<c>envelope.completed</c>).
/// </summary>
/// <param name="EnvelopeId">Id of the envelope.</param>
/// <param name="Title">Title of the envelope.</param>
/// <param name="Status">State of the envelope after the event: <c>sent</c>, <c>completed</c>, <c>declined</c>, <c>expired</c>, <c>canceled</c>.</param>
/// <param name="RecipientId">Id of the recipient (<c>recipient.*</c>, <c>envelope.viewed</c>).</param>
/// <param name="Email">E-mail address of the recipient.</param>
/// <param name="Reason">Reason of a decline or of a cancellation.</param>
/// <param name="FinalSha256">SHA-256 of the final document (<c>envelope.completed</c>).</param>
/// <param name="ProofSha256">SHA-256 of the evidence file (<c>envelope.completed</c>).</param>
public sealed record SignWebhookData(string EnvelopeId, string Title, string Status, string? RecipientId, string? Email, string? Reason,
	string? FinalSha256, string? ProofSha256);

/// <summary>
/// Receiving webhooks and job callbacks: each delivery is a POST of a JSON envelope signed with HMAC-SHA256 over
/// <c>&lt;timestamp&gt;.&lt;raw body&gt;</c> (<c>X-Sculdoc-Signature: t=&lt;unix seconds&gt;,v1=&lt;hex&gt;</c>). Check the
/// signature on the raw body, refuse old timestamps (replays) and dedupe on the event id.
/// </summary>
public static class Webhooks
{
	/// <summary>Header of the signature.</summary>
	public const string SignatureHeader = "X-Sculdoc-Signature";

	/// <summary>
	/// Verifies a delivery and returns its event. <paramref name="secret"/>: the <c>whsec_…</c> secret of the
	/// subscription, or the callback secret of the organization for the <c>callbackUrl</c> of a job.
	/// </summary>
	/// <exception cref="WebhookSignatureException">Malformed header, timestamp out of tolerance (300 s by default) or signature mismatch.</exception>
	public static WebhookEvent Verify(string secret, string? signatureHeader, string rawBody, TimeSpan? tolerance = null, DateTimeOffset? now = null)
	{
		long? timestamp = null;
		string? v1 = null;
		foreach (var part in (signatureHeader ?? "").Split(','))
		{
			var i = part.IndexOf('=');
			if (i < 0) continue;
			var key = part[..i].Trim();
			var value = part[(i + 1)..].Trim();
			if (key == "t" && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var t)) timestamp = t;
			else if (key == "v1") v1 = value.ToLowerInvariant();
		}
		if (timestamp is null || string.IsNullOrEmpty(v1)) throw new WebhookSignatureException("malformed signature header");
		var current = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
		if (Math.Abs(current - timestamp.Value) > (tolerance ?? TimeSpan.FromSeconds(300)).TotalSeconds)
			throw new WebhookSignatureException("timestamp out of tolerance");
		var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp.Value}.{rawBody}"));
		var expected = Encoding.ASCII.GetBytes(Convert.ToHexString(mac).ToLowerInvariant());
		if (!CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(v1)))
			throw new WebhookSignatureException("signature mismatch");
		try
		{
			using var doc = JsonDocument.Parse(rawBody);
			var root = doc.RootElement;
			return new WebhookEvent(
				root.GetProperty("id").GetString() ?? "",
				root.GetProperty("type").GetString() ?? "",
				DateTimeOffset.Parse(root.GetProperty("createdAt").GetString() ?? "", CultureInfo.InvariantCulture),
				root.GetProperty("organizationId").GetString() ?? "",
				root.TryGetProperty("data", out var data) ? data.Clone() : default);
		}
		catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
		{
			throw new WebhookSignatureException($"signed body is not an event envelope: {e.Message}");
		}
	}
}
