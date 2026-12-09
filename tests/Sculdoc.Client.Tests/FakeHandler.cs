using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Sculdoc.Client.Tests;

// An API answering from a script: each request is recorded (with its body) and answered by the next handler.
internal sealed class FakeHandler(params Func<HttpRequestMessage, HttpResponseMessage>[] answers) : HttpMessageHandler
{
	private int _next;

	public List<(HttpRequestMessage Request, string? Body)> Seen { get; } = [];

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
	{
		var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
		Seen.Add((request, body));
		var answer = answers[Math.Min(_next++, answers.Length - 1)];
		return answer(request);
	}

	public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
		new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

	public static SculdocClient Client(FakeHandler handler, List<Generated.Model.Warning>? warnings = null) =>
		new(new SculdocClientOptions
		{
			BaseUrl = "https://api.test/",
			ApiKey = "sk_test",
			HttpClient = new HttpClient(handler),
			OnWarning = w => warnings?.Add(w),
		});

	public static string Job(string status, string? error = null) =>
		$$"""
		{"id":"job_01","status":"{{status}}","queue":"light","templateId":"tpl_01","version":1,"profile":"standard",
		 "callerType":"api_key","callerId":"key_01","idempotencyKey":null,"callbackUrl":null,
		 "renderId":{{(status == "succeeded" ? "\"rnd_01\"" : "null")}},"error":{{error ?? "null"}},"output":null,"progress":null,
		 "retention":{"mode":"organization","days":30,"until":null,"downloadedAt":null},
		 "createdAt":"2026-10-04T12:00:00.000Z","startedAt":null,"finishedAt":null}
		""";
}
