using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Sculdoc.Client.Generated.Model;

namespace Sculdoc.Client;

/// <summary>A synchronous render: the PDF as a stream (read it once), and what the API reported about it. Dispose it.</summary>
public sealed class RenderedPdf : IAsyncDisposable, IDisposable
{
	private readonly HttpResponseMessage _response;

	internal RenderedPdf(HttpResponseMessage response, Stream body, IReadOnlyList<Warning> warnings)
	{
		_response = response;
		Body = body;
		Warnings = warnings;
		RenderId = Header("x-sculdoc-render-id") ?? "";
		Version = int.TryParse(Header("x-sculdoc-version-resolved"), out var v) ? v : null;
		Pages = int.TryParse(Header("x-sculdoc-pages"), out var p) ? p : null;
		Sha256 = Header("x-sculdoc-pdf-sha256") is { Length: > 0 } sha ? sha : null;
		Retention = Header("x-sculdoc-retention") is { Length: > 0 } retention ? retention : null;
	}

	/// <summary>Id of the render and of the stored document; with the retention <c>none</c> or <c>until_download</c>, the document is not stored (this response was its download).</summary>
	public string RenderId { get; }

	/// <summary>Retention applied to the document (header <c>x-sculdoc-retention</c>): <c>organization</c>, <c>legal</c>, <c>days</c>, <c>until_download</c> or <c>none</c>; null when the API did not report it.</summary>
	public string? Retention { get; }

	/// <summary>Version rendered (<c>latest</c> resolved).</summary>
	public int? Version { get; }

	/// <summary>Number of pages.</summary>
	public int? Pages { get; }

	/// <summary>SHA-256 of the PDF.</summary>
	public string? Sha256 { get; }

	/// <summary>Warnings of the API about this render.</summary>
	public IReadOnlyList<Warning> Warnings { get; }

	/// <summary>The PDF, streamed from the API.</summary>
	public Stream Body { get; }

	/// <summary>Reads the whole PDF.</summary>
	public async Task<byte[]> ReadAllBytesAsync(CancellationToken ct = default)
	{
		using var buffer = new MemoryStream();
		await Body.CopyToAsync(buffer, ct).ConfigureAwait(false);
		return buffer.ToArray();
	}

	/// <summary>Copies the PDF into a stream.</summary>
	public Task CopyToAsync(Stream destination, CancellationToken ct = default) => Body.CopyToAsync(destination, ct);

	/// <summary>Writes the PDF into a file.</summary>
	public async Task SaveAsync(string path, CancellationToken ct = default)
	{
		await using var file = File.Create(path);
		await Body.CopyToAsync(file, ct).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public void Dispose()
	{
		Body.Dispose();
		_response.Dispose();
	}

	/// <inheritdoc />
	public async ValueTask DisposeAsync()
	{
		await Body.DisposeAsync().ConfigureAwait(false);
		_response.Dispose();
	}

	private string? Header(string name) =>
		_response.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;
}
