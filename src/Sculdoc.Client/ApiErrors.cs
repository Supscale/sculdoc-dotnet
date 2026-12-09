using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using Sculdoc.Client.Generated.Model;

namespace Sculdoc.Client;

// Maps a non-2xx answer to the typed exception of its status. The body is read leniently: a proxy may answer with
// something else than the JSON error of the API.
internal static class ApiErrors
{
	public static SculdocApiException From(HttpResponseMessage response, string body, JsonSerializerOptions models)
	{
		var status = (int)response.StatusCode;
		var code = $"http.{status}";
		var message = $"HTTP {status}";
		var issues = new List<Issue>();
		string? requestId = null;
		int? retryAfter = null;
		Render? render = null;
		try
		{
			using var doc = JsonDocument.Parse(body);
			var root = doc.RootElement;
			if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
			{
				if (error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String) code = c.GetString()!;
				if (error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) message = m.GetString()!;
				if (error.TryGetProperty("issues", out var list) && list.ValueKind == JsonValueKind.Array)
					foreach (var i in list.EnumerateArray())
						issues.Add(new Issue(Text(i, "path"), Text(i, "message")));
				if (error.TryGetProperty("retryAfter", out var r) && r.ValueKind == JsonValueKind.Number) retryAfter = r.GetInt32();
				if (root.TryGetProperty("requestId", out var id) && id.ValueKind == JsonValueKind.String) requestId = id.GetString();
				if (root.TryGetProperty("render", out var r2) && r2.ValueKind == JsonValueKind.Object) render = ReadRender(r2, models);
			}
		}
		catch (JsonException)
		{
			// not the JSON error of the API: status only
		}
		if (retryAfter is null && response.Headers.TryGetValues("Retry-After", out var values)
			&& int.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
			retryAfter = seconds;
		return status switch
		{
			400 => new BadRequestException(status, code, message, issues, requestId),
			401 => new AuthenticationException(status, code, message, issues, requestId),
			403 => new PermissionDeniedException(status, code, message, issues, requestId),
			404 => new NotFoundException(status, code, message, issues, requestId),
			409 => new ConflictException(status, code, message, issues, requestId),
			410 => new GoneException(status, code, message, issues, requestId, render),
			422 => new ValidationException(status, code, message, issues, requestId),
			429 => new RateLimitException(status, code, message, issues, requestId, retryAfter),
			_ => new SculdocApiException(status, code, message, issues, requestId),
		};
	}

	// The render beside the error of `document.not_retained`, read by the converters of the generated models.
	private static Render? ReadRender(JsonElement element, JsonSerializerOptions models)
	{
		try
		{
			return element.Deserialize<Render>(models);
		}
		catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException or FormatException)
		{
			return null; // not a render as the generated model reads it: the error keeps its code
		}
	}

	private static string Text(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
}
