using SeekAndDecode.Infrastructure.Network;

namespace SeekAndDecode.Integration.Tests;

/// <summary>
/// The real Windows Credential Manager with a fictitious server name (never a real host), always cleaned up.
/// Proves the password goes to Windows and the app can check for and delete it.
/// </summary>
public class WindowsCredentialStoreTests
{
    private static string FictitiousServer() => $"sad-test-{Guid.NewGuid():N}.invalid";

    [Fact]
    public void Save_read_user_name_and_delete()
    {
        var store = new WindowsCredentialStore();
        var server = FictitiousServer();
        try
        {
            Assert.Null(store.GetUserName(server));

            store.Save(server, @"WORKGROUP\editor", "not-a-real-password-é\U0001F511");
            Assert.Equal(@"WORKGROUP\editor", store.GetUserName(server));

            store.Save(server, "other", "second");
            Assert.Equal("other", store.GetUserName(server));
        }
        finally
        {
            store.Delete(server);
        }

        Assert.Null(store.GetUserName(server));
        Assert.False(store.Delete(server));
    }

    [Fact]
    public void An_account_without_a_password_is_saved_with_an_empty_one()
    {
        // Requests 9: an empty password box means no password, like the Windows login prompt
        var store = new WindowsCredentialStore();
        var server = FictitiousServer();
        try
        {
            store.Save(server, "guest-user", "");
            Assert.Equal("guest-user", store.GetUserName(server));
        }
        finally
        {
            store.Delete(server);
        }

        Assert.Null(store.GetUserName(server));
    }

    [Fact]
    public void Test_connection_to_a_server_that_does_not_exist_fails_with_a_message()
    {
        var result = new WindowsNetworkConnector().TestConnection(FictitiousServer(), "nobody", "nothing");

        Assert.False(result.Success);
        Assert.False(result.Cancelled);
        Assert.Contains("error", result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1326, "Check the user name and password.")]
    [InlineData(1219, "another user name")]
    [InlineData(1272, "guest access")]
    [InlineData(53, "reachable")]
    public void Error_descriptions_carry_advice(int code, string advice)
    {
        Assert.Contains(advice, WindowsNetworkConnector.Describe(code), StringComparison.Ordinal);
    }
}
