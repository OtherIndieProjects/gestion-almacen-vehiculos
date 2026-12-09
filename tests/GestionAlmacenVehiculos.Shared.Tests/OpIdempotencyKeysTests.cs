using GestionAlmacenVehiculos.Shared.Logi;
using Xunit;

namespace GestionAlmacenVehiculos.Shared.Tests;

public sealed class OpIdempotencyKeysTests
{
    [Fact]
    public void Next_returns_distinct_keys_with_shared_prefix()
    {
        var keys = new OpIdempotencyKeys();
        var a = keys.Next();
        var b = keys.Next();
        Assert.NotEqual(a, b);
        var prefix = a[..a.LastIndexOf('-')];
        Assert.StartsWith(prefix + "-", b, StringComparison.Ordinal);
        Assert.True(a.Length <= 200);
        Assert.True(b.Length <= 200);
    }
}
