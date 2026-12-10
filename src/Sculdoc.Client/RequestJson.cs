using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Sculdoc.Client.Generated.Client;
using Sculdoc.Client.Generated.Model;

namespace Sculdoc.Client;

// JSON bodies of the requests, written from the generated models. The generated converters of openapi-generator
// 7.25.0 write unset optional enums unconditionally (`profile`, `output`: InvalidOperationException), so the requests
// are written here; `data` and `version` are serialized by their runtime type with the default System.Text.Json
// options (property names as declared, or by [JsonPropertyName]). The bodies of Sculdoc Sign are written here too:
// the generated converters write `signingOrder`, `locale`, `signaturePage`, `level`… even unset.
internal static class RequestJson
{
	private static readonly JsonSerializerOptions Data = new();

	public static byte[] Render(RenderRequest r) => Write(w =>
	{
		w.WriteString("template", r.Template);
		Common(w, r.VarVersionOption, r.DataOption, r.SampleOption, r.LocaleOption, r.SealOption, r.RetentionOption);
		if (r.ProfileOption.IsSet && r.Profile is { } profile) w.WriteString("profile", RenderRequest.ProfileEnumToJsonValue(profile));
	});

	public static byte[] Job(JobRequest r) => Write(w =>
	{
		w.WriteString("template", r.Template);
		Common(w, r.VarVersionOption, r.DataOption, r.SampleOption, r.LocaleOption, r.SealOption, r.RetentionOption);
		if (r.ProfileOption.IsSet && r.Profile is { } profile) w.WriteString("profile", JobRequest.ProfileEnumToJsonValue(profile));
		if (r.CallbackUrlOption.IsSet && r.CallbackUrl is { } url) w.WriteString("callbackUrl", url);
		if (r.OutputOption.IsSet && r.Output is { } output) w.WriteString("output", JobRequest.OutputEnumToJsonValue(output));
		if (r.ItemsOption.IsSet && r.Items is { } items)
		{
			w.WriteStartArray("items");
			foreach (var item in items)
			{
				w.WriteStartObject();
				Value(w, "data", item.DataOption);
				if (item.SampleOption.IsSet && item.Sample is { } sample) w.WriteString("sample", sample);
				if (item.FilenameOption.IsSet && item.Filename is { } filename) w.WriteString("filename", filename);
				if (item.MetadataOption.IsSet && item.Metadata is { } metadata)
				{
					w.WritePropertyName("metadata");
					JsonSerializer.Serialize(w, metadata, Data);
				}
				w.WriteEndObject();
			}
			w.WriteEndArray();
		}
	});

	public static byte[] Validate(ValidateRequest r) => Write(w =>
	{
		if (r.TemplateOption.IsSet && r.Template is { } template) w.WriteString("template", template);
		Value(w, "version", r.VarVersionOption);
		if (r.IrOption.IsSet && r.Ir is { } ir)
		{
			w.WritePropertyName("ir");
			JsonSerializer.Serialize(w, ir, Data);
		}
		Value(w, "data", r.DataOption);
		if (r.SampleOption.IsSet && r.Sample is { } sample) w.WriteString("sample", sample);
		if (r.LocaleOption.IsSet && r.Locale is { } locale) w.WriteString("locale", locale);
	});

	// The options of an envelope of Sculdoc Sign, without `renderId` and `document` (the multipart `envelope` part), or
	// with the given render id (`fromRender`). Only the options set are written: the API applies its defaults.
	public static byte[] SignEnvelope(SignEnvelopeCreate o, string? renderId = null) => Write(w =>
	{
		w.WriteString("title", o.Title);
		if (o.MessageOption.IsSet) NullableString(w, "message", o.Message);
		if (o.SigningOrderOption.IsSet && o.SigningOrder is { } order)
			w.WriteString("signingOrder", SignEnvelopeCreate.SigningOrderEnumToJsonValue(order));
		if (o.LocaleOption.IsSet && o.Locale is { } locale) w.WriteString("locale", SignEnvelopeCreate.LocaleEnumToJsonValue(locale));
		if (o.ExpiresInDaysOption.IsSet && o.ExpiresInDays is { } days) w.WriteNumber("expiresInDays", days);
		if (o.ReminderDaysOption.IsSet && o.ReminderDays is { } reminders)
		{
			w.WriteStartArray("reminderDays");
			foreach (var day in reminders) w.WriteNumberValue(day);
			w.WriteEndArray();
		}
		w.WriteStartArray("recipients");
		foreach (var r in o.Recipients) SignRecipient(w, r);
		w.WriteEndArray();
		if (o.FieldsOption.IsSet && o.Fields is { } fields)
		{
			w.WriteStartArray("fields");
			foreach (var f in fields) SignField(w, f);
			w.WriteEndArray();
		}
		if (o.AnchorsOption.IsSet && o.Anchors is { } anchors)
		{
			w.WriteStartObject("anchors");
			if (anchors.HideOption.IsSet && anchors.Hide is { } hide) w.WriteBoolean("hide", hide);
			w.WriteEndObject();
		}
		if (o.SignaturePageOption.IsSet && o.SignaturePage is { } page)
			w.WriteString("signaturePage", SignEnvelopeCreate.SignaturePageEnumToJsonValue(page));
		if (o.DocumentTypeOption.IsSet)
			NullableString(w, "documentType", o.DocumentType is { } type ? SignEnvelopeCreate.DocumentTypeEnumToJsonValue(type) : null);
		if (o.DocumentCountryOption.IsSet)
			NullableString(w, "documentCountry",
				o.DocumentCountry is { } country ? SignEnvelopeCreate.DocumentCountryEnumToJsonValue(country) : null);
		if (o.LevelAcknowledgedOption.IsSet && o.LevelAcknowledged is { } acknowledged) w.WriteBoolean("levelAcknowledged", acknowledged);
		if (o.KeepDocumentsOption.IsSet && o.KeepDocuments is { } keep) w.WriteBoolean("keepDocuments", keep);
		if (o.SendOption.IsSet && o.Send is { } send) w.WriteBoolean("send", send);
		if (renderId is not null) w.WriteString("renderId", renderId);
	});

	// The fields of a draft placed by hand; `signaturePage` only when set.
	public static byte[] SignFields(SignFieldsUpdate u) => Write(w =>
	{
		w.WriteStartArray("fields");
		foreach (var f in u.Fields)
		{
			w.WriteStartObject();
			if (f.SignFieldsUpdateFieldsInnerAnyOfOption.IsSet && f.SignFieldsUpdateFieldsInnerAnyOf is { } named)
			{
				w.WriteString("recipient", named.Recipient);
				w.WriteString("name", named.Name);
				if (named.TypeOption.IsSet && named.Type is { } type) w.WriteString("type", SignFieldTypeValueConverter.ToJsonValue(type));
			}
			else if (f.SignFieldsUpdateFieldsInnerAnyOf1Option.IsSet && f.SignFieldsUpdateFieldsInnerAnyOf1 is { } placed)
			{
				w.WriteString("recipient", placed.Recipient);
				w.WriteNumber("page", placed.Page);
				w.WriteStartArray("box");
				foreach (var n in placed.Box) w.WriteNumberValue(n);
				w.WriteEndArray();
				if (placed.TypeOption.IsSet && placed.Type is { } type) w.WriteString("type", SignFieldTypeValueConverter.ToJsonValue(type));
			}
			w.WriteEndObject();
		}
		w.WriteEndArray();
		if (u.SignaturePageOption.IsSet && u.SignaturePage is { } page)
			w.WriteString("signaturePage", SignFieldsUpdate.SignaturePageEnumToJsonValue(page));
	});

	// A small JSON object of strings and string arrays (bodies of the actions of Sculdoc Sign); null values are written
	// as JSON null.
	public static byte[] Properties(params (string Name, object? Value)[] properties) => Write(w =>
	{
		foreach (var (name, value) in properties)
		{
			switch (value)
			{
				case null:
					w.WriteNull(name);
					break;
				case string text:
					w.WriteString(name, text);
					break;
				case IEnumerable<string> items:
					w.WriteStartArray(name);
					foreach (var item in items) w.WriteStringValue(item);
					w.WriteEndArray();
					break;
				default:
					throw new System.ArgumentException($"unsupported value of {name}", nameof(properties));
			}
		}
	});

	// The terms of a draft changed (session 92): only the options set are written, the others stay as they are.
	public static byte[] SignEnvelopeUpdate(SignEnvelopeUpdate o) => Write(w =>
	{
		if (o.TitleOption.IsSet && o.Title is { } title) w.WriteString("title", title);
		if (o.MessageOption.IsSet) NullableString(w, "message", o.Message);
		if (o.SigningOrderOption.IsSet && o.SigningOrder is { } order)
			w.WriteString("signingOrder", Generated.Model.SignEnvelopeUpdate.SigningOrderEnumToJsonValue(order));
		if (o.LocaleOption.IsSet && o.Locale is { } locale)
			w.WriteString("locale", Generated.Model.SignEnvelopeUpdate.LocaleEnumToJsonValue(locale));
		if (o.ExpiresInDaysOption.IsSet && o.ExpiresInDays is { } days) w.WriteNumber("expiresInDays", days);
		if (o.ReminderDaysOption.IsSet && o.ReminderDays is { } reminders)
		{
			w.WriteStartArray("reminderDays");
			foreach (var day in reminders) w.WriteNumberValue(day);
			w.WriteEndArray();
		}
		if (o.RecipientsOption.IsSet && o.Recipients is { } recipients)
		{
			w.WriteStartArray("recipients");
			foreach (var r in recipients) SignRecipientUpdate(w, r);
			w.WriteEndArray();
		}
		if (o.DocumentTypeOption.IsSet)
			NullableString(w, "documentType",
				o.DocumentType is { } type ? Generated.Model.SignEnvelopeUpdate.DocumentTypeEnumToJsonValue(type) : null);
		if (o.DocumentCountryOption.IsSet)
			NullableString(w, "documentCountry",
				o.DocumentCountry is { } country ? Generated.Model.SignEnvelopeUpdate.DocumentCountryEnumToJsonValue(country) : null);
		if (o.LevelAcknowledgedOption.IsSet && o.LevelAcknowledged is { } acknowledged) w.WriteBoolean("levelAcknowledged", acknowledged);
		if (o.KeepDocumentsOption.IsSet && o.KeepDocuments is { } keep) w.WriteBoolean("keepDocuments", keep);
	});

	private static void SignRecipientUpdate(Utf8JsonWriter w, SignRecipientUpdate r)
	{
		w.WriteStartObject();
		if (r.IdOption.IsSet && r.Id is { } id) w.WriteString("id", id);
		w.WriteString("name", r.Name);
		w.WriteString("email", r.Email);
		if (r.KeyOption.IsSet && r.Key is { } key) w.WriteString("key", key);
		if (r.PhoneOption.IsSet) NullableString(w, "phone", r.Phone);
		if (r.RoleOption.IsSet && r.Role is { } role) w.WriteString("role", SignRoleValueConverter.ToJsonValue(role));
		if (r.RoutingOrderOption.IsSet && r.RoutingOrder is { } routing) w.WriteNumber("routingOrder", routing);
		if (r.VerificationsOption.IsSet && r.Verifications is { } verifications)
		{
			w.WriteStartArray("verifications");
			foreach (var v in verifications) w.WriteStringValue(SignVerificationKindValueConverter.ToJsonValue(v));
			w.WriteEndArray();
		}
		if (r.PresetOption.IsSet && r.Preset is { } preset) w.WriteString("preset", SignPresetValueConverter.ToJsonValue(preset));
		if (r.PhoneSourceOption.IsSet)
			NullableString(w, "phoneSource", r.PhoneSource is { } source ? SignPhoneSourceValueConverter.ToJsonValue(source) : null);
		if (r.LevelOption.IsSet && r.Level is { } level)
			w.WriteString("level", Generated.Model.SignRecipientUpdate.LevelEnumToJsonValue(level));
		w.WriteEndObject();
	}

	private static void SignRecipient(Utf8JsonWriter w, SignRecipientInput r)
	{
		w.WriteStartObject();
		w.WriteString("name", r.Name);
		w.WriteString("email", r.Email);
		if (r.KeyOption.IsSet && r.Key is { } key) w.WriteString("key", key);
		if (r.PhoneOption.IsSet) NullableString(w, "phone", r.Phone);
		if (r.RoleOption.IsSet && r.Role is { } role) w.WriteString("role", SignRoleValueConverter.ToJsonValue(role));
		if (r.RoutingOrderOption.IsSet && r.RoutingOrder is { } routing) w.WriteNumber("routingOrder", routing);
		if (r.VerificationsOption.IsSet && r.Verifications is { } verifications)
		{
			w.WriteStartArray("verifications");
			foreach (var v in verifications) w.WriteStringValue(SignVerificationKindValueConverter.ToJsonValue(v));
			w.WriteEndArray();
		}
		if (r.PresetOption.IsSet && r.Preset is { } preset) w.WriteString("preset", SignPresetValueConverter.ToJsonValue(preset));
		if (r.PhoneSourceOption.IsSet)
			NullableString(w, "phoneSource", r.PhoneSource is { } source ? SignPhoneSourceValueConverter.ToJsonValue(source) : null);
		if (r.LevelOption.IsSet && r.Level is { } level) w.WriteString("level", SignRecipientInput.LevelEnumToJsonValue(level));
		w.WriteEndObject();
	}

	private static void SignField(Utf8JsonWriter w, SignFieldInput f)
	{
		w.WriteStartObject();
		if (f.SignFieldInputAnyOfOption.IsSet && f.SignFieldInputAnyOf is { } named)
		{
			w.WriteString("recipient", named.Recipient);
			w.WriteString("name", named.Name);
			if (named.TypeOption.IsSet && named.Type is { } type) w.WriteString("type", SignFieldTypeValueConverter.ToJsonValue(type));
		}
		else if (f.SignFieldInputAnyOf1Option.IsSet && f.SignFieldInputAnyOf1 is { } placed)
		{
			w.WriteString("recipient", placed.Recipient);
			w.WriteNumber("page", placed.Page);
			w.WriteNumber("x", placed.X);
			w.WriteNumber("y", placed.Y);
			if (placed.TypeOption.IsSet && placed.Type is { } type) w.WriteString("type", SignFieldTypeValueConverter.ToJsonValue(type));
			if (placed.WOption.IsSet && placed.W is { } width) w.WriteNumber("w", width);
			if (placed.HOption.IsSet && placed.H is { } height) w.WriteNumber("h", height);
			if (placed.UnitOption.IsSet && placed.Unit is { } unit) w.WriteString("unit", SignFieldInputAnyOf1.UnitEnumToJsonValue(unit));
		}
		w.WriteEndObject();
	}

	private static void NullableString(Utf8JsonWriter w, string name, string? value)
	{
		if (value is null) w.WriteNull(name);
		else w.WriteString(name, value);
	}

	private static void Common(Utf8JsonWriter w, Option<object?> version, Option<object?> data, Option<string?> sample,
		Option<string?> locale, Option<RenderRequestSeal?> seal, Option<RetentionRequest?> retention)
	{
		Value(w, "version", version);
		Value(w, "data", data);
		if (sample.IsSet && sample.Value is { } s) w.WriteString("sample", s);
		if (locale.IsSet && locale.Value is { } l) w.WriteString("locale", l);
		if (seal.IsSet && seal.Value is { } level)
		{
			w.WriteStartObject("seal");
			if (level.LevelOption.IsSet && level.Level is { } value) w.WriteString("level", RenderRequestSeal.LevelEnumToJsonValue(value));
			w.WriteEndObject();
		}
		if (retention.IsSet && retention.Value is { } kept)
		{
			w.WriteStartObject("retention");
			w.WriteString("mode", RetentionRequest.ModeEnumToJsonValue(kept.Mode));
			if (kept.DaysOption.IsSet && kept.Days is { } days) w.WriteNumber("days", days);
			w.WriteEndObject();
		}
	}

	private static void Value(Utf8JsonWriter w, string name, Option<object?> option)
	{
		if (!option.IsSet || option.Value is null) return;
		w.WritePropertyName(name);
		JsonSerializer.Serialize(w, option.Value, option.Value.GetType(), Data);
	}

	private static byte[] Write(System.Action<Utf8JsonWriter> body)
	{
		using var stream = new MemoryStream();
		using (var w = new Utf8JsonWriter(stream))
		{
			w.WriteStartObject();
			body(w);
			w.WriteEndObject();
		}
		return stream.ToArray();
	}
}
