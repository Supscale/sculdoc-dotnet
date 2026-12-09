using System;
using System.Net.Http;
using Sculdoc.Client.Generated.Model;

namespace Sculdoc.Client;

/// <summary>Settings of a <see cref="SculdocClient"/>.</summary>
public sealed class SculdocClientOptions
{
	/// <summary>Origin of the API, e.g. <c>https://sculdoc.com</c>, without the <c>/v1</c> prefix (the client adds it).</summary>
	public string BaseUrl { get; set; } = "";

	/// <summary>API key of the organization (<c>sk_…</c>), sent in the <c>x-api-key</c> header. Keep it out of the source code.</summary>
	public string ApiKey { get; set; } = "";

	/// <summary>Warnings of the API, e.g. <c>version.latest</c> when a call does not pin a version; written to the standard error by default.</summary>
	public Action<Warning>? OnWarning { get; set; }

	/// <summary>HTTP client to use (not disposed by the client); a new one by default.</summary>
	public HttpClient? HttpClient { get; set; }

	/// <summary>Timeout of the HTTP client created by default.</summary>
	public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(100);
}

/// <summary>Options of a request that creates something.</summary>
public class RequestOptions
{
	/// <summary>Idempotency key: a replay within 24 hours returns the first result; the same key with another request is a <see cref="ConflictException"/>.</summary>
	public string? IdempotencyKey { get; set; }
}

/// <summary>Options of a render of a pinned version.</summary>
public sealed class RenderOptions : RequestOptions
{
	/// <summary>Overrides the output profile of the template.</summary>
	public RenderRequest.ProfileEnum? Profile { get; set; }

	/// <summary>Locale of the formats (dates, numbers).</summary>
	public string? Locale { get; set; }

	/// <summary>Seals the document (PAdES), at the default level of the organization unless <see cref="SealLevel"/> is given.</summary>
	public bool Seal { get; set; }

	/// <summary>Level of the seal; implies <see cref="Seal"/>.</summary>
	public RenderRequestSeal.LevelEnum? SealLevel { get; set; }

	/// <summary>
	/// Retention of the document; the setting of the organization when null. <c>new(RetentionRequest.ModeEnum.Days, 30)</c>:
	/// kept 30 days (at most what the plan keeps); <c>UntilDownload</c>: deleted after its first download, 24 hours at the
	/// latest (the PDF response is that download); <c>None</c>: never stored.
	/// </summary>
	public RetentionRequest? Retention { get; set; }
}

/// <summary>How long and how often <see cref="SculdocClient.WaitForJobAsync"/> polls a job.</summary>
public sealed class WaitOptions
{
	/// <summary>Gives up after this delay (10 minutes by default).</summary>
	public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

	/// <summary>First delay between two polls (500 ms by default), doubled after each poll…</summary>
	public TimeSpan InitialDelay { get; set; } = TimeSpan.FromMilliseconds(500);

	/// <summary>…up to this delay (15 s by default).</summary>
	public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(15);
}
