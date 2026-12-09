using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Sculdoc.Client.Generated.Model;
using Xunit;

namespace Sculdoc.Client.Tests;

public class ClientTests
{
	// A data type of a version contract, as quicktype generates it
	private sealed class CertificateData
	{
		[JsonPropertyName("certificate_number")]
		public string Number { get; set; } = "";
	}

	private static HttpResponseMessage Pdf(params (string Name, string Value)[] headers)
	{
		var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream("%PDF-1.7"u8.ToArray())) };
		response.Content.Headers.ContentType = new("application/pdf");
		foreach (var (name, value) in headers) response.Headers.Add(name, value);
		return response;
	}

	[Fact]
	public async Task RendersAPinnedVersionAndStreamsThePdf()
	{
		var handler = new FakeHandler(_ => Pdf(("x-sculdoc-render-id", "rnd_01"), ("x-sculdoc-version-resolved", "1"),
			("x-sculdoc-pages", "2"), ("x-sculdoc-pdf-sha256", "abc")));
		using var client = FakeHandler.Client(handler);
		await using var pdf = await client.RenderAsync("certificat", 1, new CertificateData { Number = "C-1" },
			new RenderOptions { Profile = RenderRequest.ProfileEnum.Archive, SealLevel = RenderRequestSeal.LevelEnum.BT, IdempotencyKey = "k1" },
			TestContext.Current.CancellationToken);

		var (request, body) = handler.Seen.Single();
		Assert.Equal("https://api.test/v1/renders", request.RequestUri!.ToString());
		Assert.Equal("sk_test", request.Headers.GetValues("x-api-key").Single());
		Assert.Equal("k1", request.Headers.GetValues("idempotency-key").Single());
		Assert.Equal("application/pdf", request.Headers.Accept.Single().MediaType);
		using var json = JsonDocument.Parse(body!);
		Assert.Equal("certificat", json.RootElement.GetProperty("template").GetString());
		Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
		Assert.Equal("C-1", json.RootElement.GetProperty("data").GetProperty("certificate_number").GetString());
		Assert.Equal("archive", json.RootElement.GetProperty("profile").GetString());
		Assert.Equal("b-t", json.RootElement.GetProperty("seal").GetProperty("level").GetString());
		Assert.False(json.RootElement.TryGetProperty("retention", out _));

		Assert.Equal("rnd_01", pdf.RenderId);
		Assert.Equal(1, pdf.Version);
		Assert.Equal(2, pdf.Pages);
		Assert.Equal("abc", pdf.Sha256);
		Assert.Null(pdf.Retention);
		Assert.Empty(pdf.Warnings);
		Assert.Equal("%PDF-1.7", Encoding.ASCII.GetString(await pdf.ReadAllBytesAsync(TestContext.Current.CancellationToken)));
	}

	[Fact]
	public async Task WritesOnlyWhatIsSetAndReportsTheLatestWarning()
	{
		var handler = new FakeHandler(_ => Pdf(("x-sculdoc-render-id", "rnd_02"), ("x-sculdoc-version-resolved", "3"),
			("x-sculdoc-warning", "version.latest")));
		var warnings = new List<Warning>();
		using var client = FakeHandler.Client(handler, warnings);
		await using var pdf = await client.RenderAsync(new RenderRequest("certificat", sample: "a"), ct: TestContext.Current.CancellationToken);

		Assert.Equal("""{"template":"certificat","sample":"a"}""", handler.Seen.Single().Body);
		Assert.Equal(3, pdf.Version);
		var w = Assert.Single(warnings);
		Assert.Equal("version.latest", w.Code);
		Assert.Contains("resolved to 3", w.Message);
		Assert.Same(w, Assert.Single(pdf.Warnings));
	}

	[Fact]
	public async Task SendsTheRetentionAndReadsTheOneApplied()
	{
		var ct = TestContext.Current.CancellationToken;
		var handler = new FakeHandler(
			_ => Pdf(("x-sculdoc-render-id", "rnd_03"), ("x-sculdoc-retention", "until_download")),
			_ => Pdf(("x-sculdoc-render-id", "rnd_04"), ("x-sculdoc-retention", "days")),
			_ => FakeHandler.Json(FakeHandler.Job("queued").Replace("\"progress\":null", "\"progress\":null,\"warnings\":[]"), HttpStatusCode.Accepted));
		using var client = FakeHandler.Client(handler);
		await using (var pdf = await client.RenderAsync("certificat", 1, new { },
			new RenderOptions { Retention = new RetentionRequest(RetentionRequest.ModeEnum.UntilDownload) }, ct))
			Assert.Equal("until_download", pdf.Retention);
		await using (var pdf = await client.RenderAsync(new RenderRequest("certificat", sample: "a",
			retention: new RetentionRequest(RetentionRequest.ModeEnum.Days, 30)), ct: ct))
			Assert.Equal("days", pdf.Retention);
		await client.SubmitJobAsync(new JobRequest("certificat", sample: "a", retention: new RetentionRequest(RetentionRequest.ModeEnum.UntilDownload)), ct: ct);

		Assert.Equal("""{"template":"certificat","version":1,"data":{},"retention":{"mode":"until_download"}}""", handler.Seen[0].Body);
		Assert.Equal("""{"template":"certificat","sample":"a","retention":{"mode":"days","days":30}}""", handler.Seen[1].Body);
		Assert.Equal("""{"template":"certificat","sample":"a","retention":{"mode":"until_download"}}""", handler.Seen[2].Body);
	}

	[Fact]
	public async Task WaitsForAJobWithBackoff()
	{
		var handler = new FakeHandler(
			_ => FakeHandler.Json(FakeHandler.Job("queued").Replace("\"progress\":null", "\"progress\":null,\"warnings\":[]"), HttpStatusCode.Accepted),
			_ => FakeHandler.Json(FakeHandler.Job("running")),
			_ => FakeHandler.Json(FakeHandler.Job("succeeded")));
		using var client = FakeHandler.Client(handler);
		var request = new JobRequest("certificat", varVersion: new Generated.Client.Option<object?>(1),
			items: new List<BatchItem> { new(data: new Generated.Client.Option<object?>(new { n = 1 }), filename: "a.pdf"), new(sample: "b") },
			output: JobRequest.OutputEnum.Zip);
		var job = await client.RunJobAsync(request, "batch-1", new WaitOptions { InitialDelay = System.TimeSpan.FromMilliseconds(1) },
			TestContext.Current.CancellationToken);

		Assert.Equal(Job.StatusEnum.Succeeded, job.Status);
		Assert.Equal("rnd_01", job.RenderId);
		Assert.Equal(3, handler.Seen.Count);
		Assert.Equal(
			"""{"template":"certificat","version":1,"output":"zip","items":[{"data":{"n":1},"filename":"a.pdf"},{"sample":"b"}]}""",
			handler.Seen[0].Body);
		Assert.Equal("https://api.test/v1/jobs/job_01", handler.Seen[2].Request.RequestUri!.ToString());
	}

	[Fact]
	public async Task RaisesWhenAJobFails()
	{
		var handler = new FakeHandler(_ => FakeHandler.Json(FakeHandler.Job("failed", """{"code":"render.timeout","message":"too long"}""")));
		using var client = FakeHandler.Client(handler);
		var e = await Assert.ThrowsAsync<JobFailedException>(() => client.WaitForJobAsync("job_01", ct: TestContext.Current.CancellationToken));
		Assert.Contains("render.timeout", e.Message);
		Assert.Equal("job_01", e.Job.Id);
	}

	[Fact]
	public async Task GivesUpAfterTheWaitTimeout()
	{
		var handler = new FakeHandler(_ => FakeHandler.Json(FakeHandler.Job("running")));
		using var client = FakeHandler.Client(handler);
		await Assert.ThrowsAsync<JobTimeoutException>(() => client.WaitForJobAsync("job_01",
			new WaitOptions { Timeout = System.TimeSpan.FromMilliseconds(30), InitialDelay = System.TimeSpan.FromMilliseconds(5) },
			TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task TypesTheErrorsOfTheApi()
	{
		using var notFound = FakeHandler.Client(new FakeHandler(_ =>
			FakeHandler.Json("""{"error":{"code":"not_found","message":"template not found","issues":[]},"requestId":"req_1"}""", HttpStatusCode.NotFound)));
		var e404 = await Assert.ThrowsAsync<NotFoundException>(() => notFound.VersionsAsync("nope", TestContext.Current.CancellationToken));
		Assert.Equal(("not_found", "req_1", 404), (e404.Code, e404.RequestId, e404.Status));

		using var invalid = FakeHandler.Client(new FakeHandler(_ => FakeHandler.Json(
			"""{"error":{"code":"validation","message":"data refused","issues":[{"path":"$.customer.name","message":"required"}]},"requestId":"req_2"}""",
			HttpStatusCode.UnprocessableEntity)));
		var e422 = await Assert.ThrowsAsync<ValidationException>(() => invalid.RenderAsync("certificat", 1, new { }, ct: TestContext.Current.CancellationToken));
		Assert.Equal(new Issue("$.customer.name", "required"), Assert.Single(e422.Issues));

		var limited = FakeHandler.Json("""{"error":{"code":"rate_limited","message":"slow down","issues":[]},"requestId":"req_3"}""",
			HttpStatusCode.TooManyRequests);
		limited.Headers.Add("Retry-After", "7");
		using var rate = FakeHandler.Client(new FakeHandler(_ => limited));
		var e429 = await Assert.ThrowsAsync<RateLimitException>(() => rate.GetJobAsync("job_01", TestContext.Current.CancellationToken));
		Assert.Equal(7, e429.RetryAfter);

		using var proxy = FakeHandler.Client(new FakeHandler(_ =>
			new HttpResponseMessage(HttpStatusCode.Gone) { Content = new StringContent("<html>gone</html>") }));
		var e410 = await Assert.ThrowsAsync<GoneException>(() => proxy.JobOutputAsync("job_01", TestContext.Current.CancellationToken));
		Assert.Equal("http.410", e410.Code);
		Assert.Null(e410.Render);

		using var notRetained = FakeHandler.Client(new FakeHandler(_ => FakeHandler.Json(
			"""
			{"error":{"code":"document.not_retained","message":"not kept","issues":[]},"requestId":"req_4",
			 "render":{"id":"rnd_01","status":"succeeded","templateId":"tpl_01","templateSlug":"certificat","version":1,"jobId":null,
			 "callerType":"api_key","callerId":"key_01","idempotencyKey":"k","profile":"standard","pages":1,"size":1024,
			 "pdfSha256":"ab","dataSha256":"cd","durationMs":120,"manifest":{"engine":"typst"},"error":null,"dataRetained":false,
			 "retention":{"mode":"none","days":null,"until":null,"downloadedAt":null},"documentStored":false,"expiredAt":null,
			 "createdAt":"2026-11-28T12:00:00.000Z"}}
			""",
			HttpStatusCode.Gone)));
		var gone = await Assert.ThrowsAsync<GoneException>(() => notRetained.GetDocumentAsync("rnd_01", TestContext.Current.CancellationToken));
		Assert.Equal("document.not_retained", gone.Code);
		Assert.Equal("ab", gone.Render?.PdfSha256);
		Assert.Equal(AppliedRetention.ModeEnum.None, gone.Render?.Retention.Mode);
	}

	[Fact]
	public async Task ReadsContractsAndValidations()
	{
		var handler = new FakeHandler(
			_ => FakeHandler.Json("""{"templates":[{"id":"tpl_01","folderId":null,"slug":"certificat","name":"Certificat","description":"","createdAt":"2026-10-04T12:00:00.000Z","updatedAt":"2026-10-04T12:00:00.000Z","origin":null}]}"""),
			_ => FakeHandler.Json("""{"versions":[{"id":"ver_01","number":1,"status":"published","changelog":"Initiale","contentHash":"h","rollbackOf":null,"publishedBy":"usr_1","publishedAt":"2026-10-04T12:00:00.000Z","deprecatedAt":null,"archivedAt":null,"createdAt":"2026-10-04T12:00:00.000Z","updatedAt":"2026-10-04T12:00:00.000Z","revision":1,"updatedBy":"usr_1"}]}"""),
			_ => FakeHandler.Json("""{"type":"object","required":["customer"]}"""),
			_ => FakeHandler.Json("""{"valid":false,"issues":[{"path":"$.customer","message":"required"}],"warnings":[]}"""));
		using var client = FakeHandler.Client(handler);
		var ct = TestContext.Current.CancellationToken;

		Assert.Equal("certificat", Assert.Single(await client.TemplatesAsync(ct)).Slug);
		Assert.Equal(1, Assert.Single(await client.VersionsAsync("certificat", ct)).Number);
		var schema = await client.SchemaAsync("certificat", "1", ct);
		Assert.Equal("customer", schema.GetProperty("required")[0].GetString());
		var validation = await client.ValidateAsync("certificat", 1, new Dictionary<string, object>(), ct);
		Assert.False(validation.Valid);
		Assert.Equal("""{"template":"certificat","version":1,"data":{}}""", handler.Seen[3].Body);
		Assert.Equal("https://api.test/v1/templates/certificat/versions/1/schema", handler.Seen[2].Request.RequestUri!.ToString());
	}
}
