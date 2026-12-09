using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Sculdoc.Client.Generated.Client;
using Sculdoc.Client.Generated.Model;

namespace Sculdoc.Client;

/// <summary>
/// Client of the Sculdoc API: a thin layer over the models generated from the OpenAPI document (namespace
/// <c>Sculdoc.Client.Generated.Model</c>). API key authentication, synchronous renders streamed as PDF, jobs with
/// exponential backoff, contracts of template versions, Sculdoc Sign (<see cref="Sign"/>), typed errors, and the
/// warnings of the API (<c>version.latest</c>: pin a version in production).
/// </summary>
public sealed class SculdocClient : IDisposable
{
	private readonly SculdocClientOptions _options;
	private readonly HttpClient _http;
	private readonly bool _ownsHttp;
	private readonly string _base;
	private readonly JsonSerializerOptions _json;

	/// <summary>Creates a client. Dispose it to release the HTTP client it created (not one given in the options).</summary>
	/// <exception cref="ArgumentException"><see cref="SculdocClientOptions.BaseUrl"/> or <see cref="SculdocClientOptions.ApiKey"/> is missing.</exception>
	public SculdocClient(SculdocClientOptions options)
	{
		if (string.IsNullOrWhiteSpace(options.BaseUrl)) throw new ArgumentException("BaseUrl is required", nameof(options));
		if (string.IsNullOrWhiteSpace(options.ApiKey)) throw new ArgumentException("ApiKey is required", nameof(options));
		_options = options;
		_ownsHttp = options.HttpClient is null;
		_http = options.HttpClient ?? new HttpClient { Timeout = options.Timeout };
		_base = options.BaseUrl.TrimEnd('/') + "/v1";
		_json = GeneratedJsonOptions();
		Sign = new SignClient(this);
	}

	/// <summary>
	/// Sculdoc Sign: any PDF (or a render of the organization) sent to recipients who sign it through the link e-mailed
	/// to them; the last signature seals the final document with its evidence file (events <c>envelope.*</c>,
	/// <c>recipient.*</c>). Needs an API key of access <c>sign</c>.
	/// </summary>
	public SignClient Sign { get; }

	// The JSON options of the generated models (their converters), as the generated host configuration registers them.
	private static JsonSerializerOptions GeneratedJsonOptions()
	{
		var services = new ServiceCollection();
		_ = new HostConfiguration(services);
		var provider = services.Select(d => d.ImplementationInstance).OfType<JsonSerializerOptionsProvider>().First();
		var options = provider.Options;
		// openapi-generator 7.25.0 registers JsonStringEnumConverter first, so it takes every enum and reads its values by
		// member name: `email_link` of a List<SignVerificationKind> fails. The converters generated for each enum go
		// first; the generic one stays as a fallback.
		foreach (var generic in options.Converters.OfType<JsonStringEnumConverter>().ToList())
		{
			options.Converters.Remove(generic);
			options.Converters.Add(generic);
		}
		return options;
	}

	// ---- renders ------------------------------------------------------------------------------------------------

	/// <summary>Synchronous render (light limits; larger documents go through jobs). The PDF is streamed.</summary>
	/// <exception cref="GoneException">The replay of the idempotency key of a document not kept (<c>document.not_retained</c>, with its render).</exception>
	public async Task<RenderedPdf> RenderAsync(RenderRequest request, RequestOptions? o = null, CancellationToken ct = default)
	{
		var response = await SendAsync(HttpMethod.Post, "/renders", RequestJson.Render(request), "application/pdf", o?.IdempotencyKey,
			HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
		try
		{
			var warnings = HeaderWarnings(response);
			Warn(warnings);
			var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
			return new RenderedPdf(response, body, warnings);
		}
		catch
		{
			response.Dispose();
			throw;
		}
	}

	/// <summary>Renders <paramref name="data"/> with a pinned version of a template.</summary>
	public Task<RenderedPdf> RenderAsync(string template, int version, object data, RenderOptions? o = null, CancellationToken ct = default)
	{
		var request = new RenderRequest(template, varVersion: new Option<object?>(version), data: new Option<object?>(data));
		if (o?.Profile is { } profile) request.Profile = profile;
		if (o?.Locale is { } locale) request.Locale = locale;
		if (o is { Seal: true } || o?.SealLevel is not null)
			request.Seal = o?.SealLevel is { } level ? new RenderRequestSeal(level) : new RenderRequestSeal();
		if (o?.Retention is { } retention) request.Retention = retention;
		return RenderAsync(request, o, ct);
	}

	/// <summary>A render, with its manifest and a signed URL of its document.</summary>
	public Task<RenderDetail> GetRenderAsync(string id, CancellationToken ct = default) =>
		GetAsync<RenderDetail>($"/renders/{Segment(id)}", ct);

	/// <summary>Time-limited signed URL of a stored PDF (id of a render, or of an item of a batch); a document kept until its first download has a link of the API served once.</summary>
	/// <exception cref="GoneException">The document is deleted (<c>document.expired</c>) or not kept (<c>document.not_retained</c>, with its render).</exception>
	public Task<Document> GetDocumentAsync(string id, CancellationToken ct = default) =>
		GetAsync<Document>($"/documents/{Segment(id)}", ct);

	// ---- jobs ---------------------------------------------------------------------------------------------------

	/// <summary>Asynchronous render, one document or a batch (<c>Items</c>). Give a <c>CallbackUrl</c> to be notified instead of polling.</summary>
	public async Task<JobAccepted> SubmitJobAsync(JobRequest request, string? idempotencyKey = null, CancellationToken ct = default)
	{
		using var response = await SendAsync(HttpMethod.Post, "/jobs", RequestJson.Job(request), "application/json", idempotencyKey,
			HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
		var job = await ReadAsync<JobAccepted>(response, ct).ConfigureAwait(false);
		Warn(job.Warnings);
		return job;
	}

	/// <summary>Status of a job; <c>RenderId</c> names the render (and the document) once succeeded.</summary>
	public Task<Job> GetJobAsync(string id, CancellationToken ct = default) => GetAsync<Job>($"/jobs/{Segment(id)}", ct);

	/// <summary>Polls with exponential backoff until the job ends.</summary>
	/// <returns>The succeeded job.</returns>
	/// <exception cref="JobFailedException">The job failed.</exception>
	/// <exception cref="JobTimeoutException">The job had not ended after <see cref="WaitOptions.Timeout"/>.</exception>
	public async Task<Job> WaitForJobAsync(string id, WaitOptions? o = null, CancellationToken ct = default)
	{
		o ??= new WaitOptions();
		var deadline = DateTimeOffset.UtcNow + o.Timeout;
		var delay = o.InitialDelay;
		while (true)
		{
			var job = await GetJobAsync(id, ct).ConfigureAwait(false);
			if (job.Status == Job.StatusEnum.Succeeded) return job;
			if (job.Status == Job.StatusEnum.Failed) throw new JobFailedException(job);
			var left = deadline - DateTimeOffset.UtcNow;
			if (left <= TimeSpan.Zero) throw new JobTimeoutException(job);
			await Task.Delay(delay < left ? delay : left, ct).ConfigureAwait(false);
			delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, o.MaxDelay.Ticks));
		}
	}

	/// <summary><see cref="SubmitJobAsync"/> then <see cref="WaitForJobAsync"/>.</summary>
	public async Task<Job> RunJobAsync(JobRequest request, string? idempotencyKey = null, WaitOptions? o = null, CancellationToken ct = default)
	{
		var job = await SubmitJobAsync(request, idempotencyKey, ct).ConfigureAwait(false);
		return await WaitForJobAsync(job.Id, o, ct).ConfigureAwait(false);
	}

	/// <summary>Items of a batch, in the order of the request, with their render and their error.</summary>
	public Task<ListJobItems200Response> JobItemsAsync(string id, string? status = null, int? limit = null, string? cursor = null,
		CancellationToken ct = default)
	{
		var query = new List<string>();
		if (status is not null) query.Add($"status={Uri.EscapeDataString(status)}");
		if (limit is not null) query.Add($"limit={limit.Value}");
		if (cursor is not null) query.Add($"cursor={Uri.EscapeDataString(cursor)}");
		var q = query.Count > 0 ? "?" + string.Join("&", query) : "";
		return GetAsync<ListJobItems200Response>($"/jobs/{Segment(id)}/items{q}", ct);
	}

	/// <summary>Signed URL of the ZIP archive or of the merged PDF of a succeeded batch.</summary>
	public Task<JobOutput> JobOutputAsync(string id, CancellationToken ct = default) =>
		GetAsync<JobOutput>($"/jobs/{Segment(id)}/output", ct);

	// ---- contracts ----------------------------------------------------------------------------------------------

	/// <summary>Dry run: data checked against the contract of a version, issues with JSON paths.</summary>
	public async Task<Validation> ValidateAsync(ValidateRequest request, CancellationToken ct = default)
	{
		using var response = await SendAsync(HttpMethod.Post, "/validate", RequestJson.Validate(request), "application/json", null,
			HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
		var validation = await ReadAsync<Validation>(response, ct).ConfigureAwait(false);
		Warn(validation.Warnings);
		return validation;
	}

	/// <summary>Dry run: <paramref name="data"/> checked against the contract of a pinned version.</summary>
	public Task<Validation> ValidateAsync(string template, int version, object data, CancellationToken ct = default) =>
		ValidateAsync(new ValidateRequest(template: template, varVersion: new Option<object?>(version), data: new Option<object?>(data)), ct);

	/// <summary>Templates visible to the API key.</summary>
	public async Task<List<Template>> TemplatesAsync(CancellationToken ct = default) =>
		(await GetAsync<ListTemplates200Response>("/templates", ct).ConfigureAwait(false)).Templates;

	/// <summary>Versions of a template (published ones for a render key).</summary>
	public async Task<List<VersionSummary>> VersionsAsync(string template, CancellationToken ct = default) =>
		(await GetAsync<ListVersions200Response>($"/templates/{Segment(template)}/versions", ct).ConfigureAwait(false)).Versions;

	/// <summary>A version: number or <c>latest</c>.</summary>
	public Task<ModelVersion> VersionAsync(string template, string version, CancellationToken ct = default) =>
		GetAsync<ModelVersion>($"/templates/{Segment(template)}/versions/{Segment(version)}", ct);

	/// <summary>Data contract of a version (JSON Schema 2020-12): number or <c>latest</c>.</summary>
	public async Task<JsonElement> SchemaAsync(string template, string version, CancellationToken ct = default)
	{
		using var response = await SendAsync(HttpMethod.Get, $"/templates/{Segment(template)}/versions/{Segment(version)}/schema", null,
			"application/json", null, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
		await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
		using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
		return doc.RootElement.Clone();
	}

	// ---- plumbing -----------------------------------------------------------------------------------------------

	/// <inheritdoc />
	public void Dispose()
	{
		if (_ownsHttp) _http.Dispose();
	}

	private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, byte[]? body, string accept, string? idempotencyKey,
		HttpCompletionOption completion, CancellationToken ct) =>
		SendContentAsync(method, path, JsonContent(body), accept, idempotencyKey, completion, ct);

	// A JSON body (null: no body).
	internal static HttpContent? JsonContent(byte[]? body)
	{
		if (body is null) return null;
		var content = new ByteArrayContent(body);
		content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
		return content;
	}

	// Sends a request with any body (JSON, multipart); the content is disposed with the request. A non-2xx answer
	// throws its typed exception.
	internal async Task<HttpResponseMessage> SendContentAsync(HttpMethod method, string path, HttpContent? content, string accept,
		string? idempotencyKey, HttpCompletionOption completion, CancellationToken ct)
	{
		using var request = new HttpRequestMessage(method, _base + path);
		request.Headers.Add("x-api-key", _options.ApiKey);
		request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
		if (idempotencyKey is not null) request.Headers.Add("idempotency-key", idempotencyKey);
		request.Content = content;
		var response = await _http.SendAsync(request, completion, ct).ConfigureAwait(false);
		if (response.IsSuccessStatusCode) return response;
		try
		{
			var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
			throw ApiErrors.From(response, text, _json);
		}
		finally
		{
			response.Dispose();
		}
	}

	internal async Task<T> GetAsync<T>(string path, CancellationToken ct)
	{
		using var response = await SendAsync(HttpMethod.Get, path, null, "application/json", null, HttpCompletionOption.ResponseContentRead, ct)
			.ConfigureAwait(false);
		return await ReadAsync<T>(response, ct).ConfigureAwait(false);
	}

	internal async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
	{
		await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
		return await JsonSerializer.DeserializeAsync<T>(stream, _json, ct).ConfigureAwait(false)
			?? throw new SculdocException($"empty answer from {response.RequestMessage?.RequestUri}");
	}

	private static List<Warning> HeaderWarnings(HttpResponseMessage response)
	{
		if (!response.Headers.TryGetValues("x-sculdoc-warning", out var values)) return [];
		var resolved = response.Headers.TryGetValues("x-sculdoc-version-resolved", out var v) ? v.FirstOrDefault() : null;
		return values
			.SelectMany(value => value.Split(','))
			.Select(code => code.Trim())
			.Where(code => code.Length > 0)
			.Select(code => new Warning(code, code == "version.latest"
				? $"version \"latest\" resolved to {resolved ?? "?"}: pin a version number in production"
				: code))
			.ToList();
	}

	private void Warn(IEnumerable<Warning>? warnings)
	{
		foreach (var w in warnings ?? [])
		{
			if (_options.OnWarning is { } report) report(w);
			else Console.Error.WriteLine($"sculdoc: {w.Code}: {w.Message}");
		}
	}

	internal static string Segment(string value) => Uri.EscapeDataString(value);
}
