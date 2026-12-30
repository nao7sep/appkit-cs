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

        // SCREAMING_SNAKE, camelCase, and kebab-case credentials in free text.
        Assert.Equal(
            "OPENAI_API_KEY=[REDACTED] GITHUB_TOKEN=[REDACTED] DB_PASSWORD=[REDACTED] dbPassword=[REDACTED] secretKey=[REDACTED] awsSecretAccessKey=[REDACTED] secretary=alice",
            CredentialMask.Apply("OPENAI_API_KEY=sk-proj-123 GITHUB_TOKEN=ghp_abc123 DB_PASSWORD=hunter2 dbPassword=secret! secretKey=s1 awsSecretAccessKey=s2 secretary=alice"));

        Assert.Equal(
            "x-api-key: [REDACTED]",
            CredentialMask.Apply("x-api-key: sk-live-999"));

        // Benign token-count fields stay intact.
        Assert.Equal(
            "input_tokens=120 maxTokens=4096",
            CredentialMask.Apply("input_tokens=120 maxTokens=4096"));

        // Ordinary emails and paths stay intact.
        Assert.Equal(
            "Contact user@example.com at /tmp/file.txt",
            CredentialMask.Apply("Contact user@example.com at /tmp/file.txt"));
    }

    [Fact]
    public void CredentialMask_RedactsJsonObjectKeysRecursively()
    {
        var node = JsonNode.Parse("""
        {
          "apiKey": "sk-123",
          "id_token": "tok-abc",
          "githubToken": "ghp_12345",
          "sessionToken": "sess-999",
          "privateKey": "-----BEGIN PRIVATE KEY-----",
          "x-api-key": "sk-header",
          "OPENAI_API_KEY": "sk-openai",
          "x-goog-signature": "sig-999",
          "authorization": "Bearer secret",
          "input_tokens": 150,
          "maxTokens": 4096,
          "nested": { "client_secret": "shh", "secretKey": "k1", "awsSecretAccessKey": "k2", "secretary": "alice", "path": "/Users/test/doc.md" }
        }
        """)!;

        var masked = (JsonObject)CredentialMask.Apply(node)!;
        Assert.Equal("[REDACTED]", masked["apiKey"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", masked["id_token"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", masked["githubToken"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", masked["sessionToken"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", masked["privateKey"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", masked["x-api-key"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", masked["OPENAI_API_KEY"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", masked["x-goog-signature"]!.GetValue<string>());
        Assert.Equal("Bearer [REDACTED]", masked["authorization"]!.GetValue<string>());
        Assert.Equal(150, masked["input_tokens"]!.GetValue<int>());
        Assert.Equal(4096, masked["maxTokens"]!.GetValue<int>());
        Assert.Equal("[REDACTED]", masked["nested"]!["client_secret"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", masked["nested"]!["secretKey"]!.GetValue<string>());
        Assert.Equal("[REDACTED]", masked["nested"]!["awsSecretAccessKey"]!.GetValue<string>());
        Assert.Equal("alice", masked["nested"]!["secretary"]!.GetValue<string>());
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
