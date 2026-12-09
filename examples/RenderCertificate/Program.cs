// End-to-end tour of the client against a Sculdoc API: validate data against the contract of a pinned version,
// render it, render a batch of two documents as a ZIP archive, then handle a typed error.
//
//   SCULDOC_API_KEY  API key of the organization (required)
//   SCULDOC_URL      origin of the API (default https://sculdoc.com)
//   SCULDOC_TEMPLATE slug of a published template (default certificate)
//   SCULDOC_VERSION  version number to pin (default 1)
//   SCULDOC_DATA     JSON file with data following the contract of that version (required)
//   SCULDOC_OUT      directory of the rendered PDF (default: the current directory)
//
//   dotnet run --project examples/RenderCertificate
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using Sculdoc.Client;
using Sculdoc.Client.Generated.Client;
using Sculdoc.Client.Generated.Model;

static string Env(string name, string? fallback = null) =>
	Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
		? value
		: fallback ?? throw new InvalidOperationException($"{name} is required");

var template = Env("SCULDOC_TEMPLATE", "certificate");
var version = int.Parse(Env("SCULDOC_VERSION", "1"), CultureInfo.InvariantCulture);
// the data as plain JSON, sent as is (a real project uses the types of `sculdoc sdk generate --lang csharp`)
var data = JsonNode.Parse(File.ReadAllText(Env("SCULDOC_DATA")))
	?? throw new InvalidOperationException("SCULDOC_DATA is empty");

// #region sample
using var client = new SculdocClient(new SculdocClientOptions
{
	BaseUrl = Env("SCULDOC_URL", "https://sculdoc.com"),
	ApiKey = Env("SCULDOC_API_KEY"),
});
// #endregion

// 1. Dry run: the data is checked against the contract of the version, every issue with its JSON path
var report = await client.ValidateAsync(template, version, data);
if (!report.Valid)
{
	foreach (var issue in report.Issues) Console.Error.WriteLine($"{issue.Path}: {issue.Message}");
	return 1;
}
Console.WriteLine($"data valid for {template} v{version}");

// 2. Synchronous render of the pinned version (production callers never render `latest`)
// #region sample
await using var pdf = await client.RenderAsync(template, version, data);
var file = Path.Combine(Env("SCULDOC_OUT", "."), $"{template}-v{version}.pdf");
await pdf.SaveAsync(file);
// #endregion
Console.WriteLine($"render {pdf.RenderId}: {pdf.Pages} page(s), sha256 {pdf.Sha256} -> {file}");

// 3. Batch of two documents in one ZIP archive, polled with exponential backoff; the idempotency key makes a retry
//    of this call return the same job
var batch = new JobRequest(template, varVersion: new Option<object?>(version),
	items: new List<BatchItem>
	{
		new(data: new Option<object?>(data), filename: "first.pdf"),
		new(data: new Option<object?>(data), filename: "second.pdf"),
	},
	output: JobRequest.OutputEnum.Zip);
var job = await client.RunJobAsync(batch, idempotencyKey: $"example-{Guid.NewGuid()}");
var archive = await client.JobOutputAsync(job.Id);
Console.WriteLine($"job {job.Id}: {JobOutput.ContentTypeEnumToJsonValue(archive.ContentType)}, {archive.Size} bytes, {archive.Url}");

// 4. Typed errors: data the contract refuses is a ValidationException (422) with its stable code and issues
try
{
	await using var refused = await client.RenderAsync(template, version, new JsonObject());
	throw new InvalidOperationException("empty data should have been refused");
}
catch (ValidationException e)
{
	Console.WriteLine($"refused as expected: {e.Status} {e.Code}, {e.Issues.Count} issue(s), request {e.RequestId}");
}
return 0;
