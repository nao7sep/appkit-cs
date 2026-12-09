using System.Text.Json.Nodes;
using AppKit.Core.Logging;
using Xunit;

namespace AppKit.Core.Tests;

public sealed class CredentialMaskAndDiagnosticTests
{
    [Fact]
    public void CredentialMask_RedactsHeadersQueryParamsJsonAuthAndUrlUserInfo()
    {
        Assert.Equal(
            "Authorization: Bearer [REDACTED]",
            CredentialMask.Apply("Authorization: Bearer sk-live-secret-123"));

        Assert.Equal(
            "Proxy-Authorization: Basic [REDACTED]",
            CredentialMask.Apply("Proxy-Authorization: Basic dXNlcjpwYXNz"));

        Assert.Equal(
            "Cookie: [REDACTED]\nX-Other: ok",
            CredentialMask.Apply("Cookie: sid=abc; theme=dark\nX-Other: ok"));

        // JSON single-line credentials must not eat neighboring fields.
        Assert.Equal(
            """{"authorization":"Bearer [REDACTED]","ok":true}""",
            CredentialMask.Apply("""{"authorization":"Bearer secret-token","ok":true}"""));

        Assert.Equal(
            "https://[REDACTED]@api.example.com/v1?api_key=[REDACTED]&x-amz-signature=[REDACTED]&page=2",
            CredentialMask.Apply("https://alice:hunter2@api.example.com/v1?api_key=sk-999&x-amz-signature=abc123&page=2"));

        Assert.Equal(
            "https://[REDACTED]@git.example.com/repo.git",
            CredentialMask.Apply("https://ghp_secretToken@git.example.com/repo.git"));

        Assert.Equal(
            "Failed with Bearer [REDACTED] on host",
            CredentialMask.Apply("Failed with Bearer eyJhbGciOiJIUzI1NiJ9.abc.def on host"));

        // Ordinary emails and paths stay intact.
        Assert.Equal(
            "Contact yoshinao@inoguchi.com at /tmp/file.txt",
            CredentialMask.Apply("Contact yoshinao@inoguchi.com at /tmp/file.txt"));
    }

    [Fact]
    public void CredentialMask_RedactsJsonObjectKeysRecursively()
    {
        var node = JsonNode.Parse("""
        {
          "apiKey": "sk-123",
          "id_token": "tok-abc",
          "x-goog-signature": "sig-999",
          "authorization": "Bearer secret",
          "nested": { "client_secret": "shh", "path": "/Users/test/doc.md" }
        }
        """)!;

        var masked = (JsonObject)CredentialMask.Apply(node)!;
        Assert.Equal("[REDACTED]", masked["apiKey"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", masked["id_token"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", masked["x-goog-signature"]!.GetValue<string>());
        Assert.Equal("Bearer [REDACTED]", masked["authorization"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", masked["nested"]!["client_secret"]!.GetValue<string>());
        Assert.Equal("/Users/test/doc.md", masked["nested"]!["path"]!.GetValue<string>());
    }

    [Fact]
    public void ErrorDiagnostic_CapturesMaskedMessageDataAndCauseChains()
    {
        var inner1 = new InvalidOperationException("token=secret1");
        var inner2 = new IOException("https://u:p@example.com/x");
        var agg = new AggregateException("Multiple failures", inner1, inner2);
        agg.Data["password"] = "hunter2";
        agg.Data["file"] = "/tmp/config.json";

        var obj = ErrorDiagnostic.ToJsonObject(agg);
        Assert.Equal("System.AggregateException", obj["name"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", obj["data"]!["password"]!.GetValue<string>());
        Assert.Equal("/tmp/config.json", obj["data"]!["file"]!.GetValue<string>());

        var causes = obj["causes"]!.AsArray();
        Assert.Equal(2, causes.Count);
        Assert.Equal("token=[REDACTED]", causes[0]!["message"]!.GetValue<string>());
        Assert.Equal("https://[REDACTED]@example.com/x", causes[1]!["message"]!.GetValue<string>());
    }
}
