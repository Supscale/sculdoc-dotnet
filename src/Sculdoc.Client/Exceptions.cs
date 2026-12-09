using System;
using System.Collections.Generic;
using Sculdoc.Client.Generated.Model;

namespace Sculdoc.Client;

/// <summary>A validation issue: the JSON path of the offending value and an English message.</summary>
public sealed record Issue(string Path, string Message);

/// <summary>Base class of every exception thrown by the client.</summary>
public class SculdocException : Exception
{
	/// <summary>Creates an error.</summary>
	public SculdocException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Any non-2xx answer of the API: stable machine code, JSON paths of the issues, id of the request to quote to the support.</summary>
public class SculdocApiException : SculdocException
{
	/// <summary>HTTP status.</summary>
	public int Status { get; }

	/// <summary>Stable machine code, e.g. <c>data.invalid</c> or <c>version.unpinned</c> (catalogue in the API reference).</summary>
	public string Code { get; }

	/// <summary>Issues with their JSON paths (validation failures).</summary>
	public IReadOnlyList<Issue> Issues { get; }

	/// <summary>Id of the request in the logs of the API: quote it to support.</summary>
	public string? RequestId { get; }

	/// <summary>Creates an API error.</summary>
	public SculdocApiException(int status, string code, string message, IReadOnlyList<Issue> issues, string? requestId)
		: base(message)
	{
		Status = status;
		Code = code;
		Issues = issues;
		RequestId = requestId;
	}
}

/// <summary>400: malformed request (JSON, parameters).</summary>
public sealed class BadRequestException(int status, string code, string message, IReadOnlyList<Issue> issues, string? requestId)
	: SculdocApiException(status, code, message, issues, requestId);

/// <summary>401: missing or revoked API key.</summary>
public sealed class AuthenticationException(int status, string code, string message, IReadOnlyList<Issue> issues, string? requestId)
	: SculdocApiException(status, code, message, issues, requestId);

/// <summary>403: the API key may not do this (render key publishing, folder scope).</summary>
public sealed class PermissionDeniedException(int status, string code, string message, IReadOnlyList<Issue> issues, string? requestId)
	: SculdocApiException(status, code, message, issues, requestId);

/// <summary>404: template, version, render, job… not found in the organization of the key.</summary>
public sealed class NotFoundException(int status, string code, string message, IReadOnlyList<Issue> issues, string? requestId)
	: SculdocApiException(status, code, message, issues, requestId);

/// <summary>409: conflict with the current state (<c>idempotency.mismatch</c>: idempotency key reused with another request).</summary>
public sealed class ConflictException(int status, string code, string message, IReadOnlyList<Issue> issues, string? requestId)
	: SculdocApiException(status, code, message, issues, requestId);

/// <summary>410: archived version (<c>version.archived</c>), document deleted by the retention policy (<c>document.expired</c>), or not kept as its caller asked (<c>document.not_retained</c>, with its <see cref="Render"/>).</summary>
public sealed class GoneException(int status, string code, string message, IReadOnlyList<Issue> issues, string? requestId)
	: SculdocApiException(status, code, message, issues, requestId)
{
	/// <summary>Creates the error of an answer that carries a render (<c>document.not_retained</c>).</summary>
	public GoneException(int status, string code, string message, IReadOnlyList<Issue> issues, string? requestId, Render? render)
		: this(status, code, message, issues, requestId)
	{
		Render = render;
	}

	/// <summary><c>document.not_retained</c>: the render, with its manifest and the SHA-256 of the PDF; null for the other codes.</summary>
	public Render? Render { get; }
}

/// <summary>422: data refused by the contract of the version, unpinned version refused (<see cref="SculdocApiException.Issues"/>).</summary>
public sealed class ValidationException(int status, string code, string message, IReadOnlyList<Issue> issues, string? requestId)
	: SculdocApiException(status, code, message, issues, requestId);

/// <summary>429: rate limit of the key or quota of the organization (<c>quota.*</c>); retry after <see cref="RetryAfter"/> seconds.</summary>
public sealed class RateLimitException(int status, string code, string message, IReadOnlyList<Issue> issues, string? requestId, int? retryAfter)
	: SculdocApiException(status, code, message, issues, requestId)
{
	/// <summary>Seconds before the same request may succeed.</summary>
	public int? RetryAfter { get; } = retryAfter;
}

/// <summary>A job that ended in <c>failed</c>; <see cref="Job"/> tells why.</summary>
public sealed class JobFailedException(Job job)
	: SculdocException($"job {job.Id} failed{(job.Error is null ? "" : $": {job.Error.Code}: {job.Error.Message}")}")
{
	/// <summary>The failed job.</summary>
	public Job Job { get; } = job;
}

/// <summary><see cref="SculdocClient.WaitForJobAsync"/> gave up before the job ended (the job goes on).</summary>
public sealed class JobTimeoutException(Job job)
	: SculdocException($"job {job.Id} still {job.Status} after the wait timeout")
{
	/// <summary>The job as last seen.</summary>
	public Job Job { get; } = job;
}

/// <summary>A webhook delivery whose signature or timestamp does not check out.</summary>
public sealed class WebhookSignatureException(string message) : SculdocException(message);
