using AppKit.Core;
using Xunit;

namespace AppKit.Core.Tests;

public sealed class IdGeneratorTests
{
    [Fact]
    public void New_ProducesUrlSafeIdOfRequestedLength()
    {
        var id = IdGenerator.New();
        Assert.Equal(IdGenerator.DefaultLength, id.Length);
        Assert.All(id, ch => Assert.Contains(ch, IdGenerator.UrlSafeAlphabet));

        var custom = IdGenerator.New(8);
        Assert.Equal(8, custom.Length);
        Assert.All(custom, ch => Assert.Contains(ch, IdGenerator.UrlSafeAlphabet));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void New_RejectsNonPositiveLength(int length)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => IdGenerator.New(length));
    }

    [Fact]
    public void NewUnique_AvoidsExistingIdsCaseInsensitively()
    {
        var existing = new[] { "abc", "DEF" };
        var id = IdGenerator.NewUnique(existing, length: 12);
        Assert.Equal(12, id.Length);
        Assert.DoesNotContain(id, existing, StringComparer.OrdinalIgnoreCase);

        // Exhausting all 1-character IDs throws instead of looping indefinitely.
        var allSingleChars = IdGenerator.UrlSafeAlphabet.Select(c => c.ToString()).ToArray();
        Assert.Throws<InvalidOperationException>(() => IdGenerator.NewUnique(allSingleChars, length: 1, maxAttempts: 10));
    }

    [Fact]
    public void New_GeneratesDistinctIdsAcrossBatch()
    {
        var batch = Enumerable.Range(0, 200).Select(_ => IdGenerator.New()).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(200, batch.Count);
    }
}
