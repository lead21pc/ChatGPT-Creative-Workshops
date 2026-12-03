using RevampNext.Core;
using Xunit;

namespace RevampNext.Tests;

public sealed class CredentialManagerTests
{
    [Fact]
    public void WindowsCredentialManager_RoundTripWriteReadDelete_WorksAndCleansUp()
    {
        var store = new WindowsCredentialManagerStore();
        var tempTarget = $"RevampNext:test:{Guid.NewGuid():N}";
        const string sentinel = "sk-wcm-roundtrip-check-12345";

        try
        {
            Assert.False(store.IsReadable(tempTarget));
            Assert.Null(store.ReadSecret(tempTarget));

            store.WriteSecret(tempTarget, "revamp-test", sentinel);

            Assert.True(store.IsReadable(tempTarget));
            Assert.Equal(sentinel, store.ReadSecret(tempTarget));
        }
        finally
        {
            store.DeleteSecret(tempTarget);
        }

        Assert.False(store.IsReadable(tempTarget));
    }
}
