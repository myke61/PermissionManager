namespace PermissionManager.Tests;

/// <summary>
/// Testlerin iptal token'ı. xUnit test iptal edildiğinde (ör. zaman aşımı) bekleyen HTTP/DB çağrıları da hemen durur.
/// </summary>
public static class TestCancellation
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;
}
