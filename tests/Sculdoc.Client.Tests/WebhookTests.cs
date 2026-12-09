using System;
using Xunit;

namespace Sculdoc.Client.Tests;

public class WebhookTests
{
	private const string Secret = "whsec_test";
	private const string Body = """{"id":"evt_01","type":"job.completed","createdAt":"2026-10-04T12:00:00.000Z","organizationId":"org_01","data":{"jobId":"job_01","status":"succeeded"}}""";
	private const string Signature = "t=1791115200,v1=7821363be60f94fbf29213bc52d0edcf9bd23b9b45f7f0a2b50d2200afc0b8de";
	private static readonly DateTimeOffset At = DateTimeOffset.FromUnixTimeSeconds(1791115200 + 60);

	[Fact]
	public void AcceptsASignedDelivery()
	{
		var e = Webhooks.Verify(Secret, Signature, Body, now: At);
		Assert.Equal(("evt_01", "job.completed", "org_01"), (e.Id, e.Type, e.OrganizationId));
		Assert.Equal("job_01", e.Data.GetProperty("jobId").GetString());
	}

	[Fact]
	public void RefusesATamperedBodyAWrongSecretOrAMalformedHeader()
	{
		Assert.Throws<WebhookSignatureException>(() => Webhooks.Verify(Secret, Signature, Body.Replace("job_01", "job_02"), now: At));
		Assert.Throws<WebhookSignatureException>(() => Webhooks.Verify("whsec_other", Signature, Body, now: At));
		Assert.Throws<WebhookSignatureException>(() => Webhooks.Verify(Secret, "v1=abc", Body, now: At));
		Assert.Throws<WebhookSignatureException>(() => Webhooks.Verify(Secret, null, Body, now: At));
	}

	[Fact]
	public void RefusesAnOldDelivery()
	{
		var e = Assert.Throws<WebhookSignatureException>(() =>
			Webhooks.Verify(Secret, Signature, Body, now: DateTimeOffset.FromUnixTimeSeconds(1791115200 + 301)));
		Assert.Contains("tolerance", e.Message);
	}
}
