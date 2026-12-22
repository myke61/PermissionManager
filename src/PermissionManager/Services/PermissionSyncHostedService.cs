using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace PermissionManager.Services;

/// <summary>
/// After the application has started (when every controller and minimal API endpoint is mapped), runs the
/// full permission sync. Needed because minimal APIs are mapped in Program.cs after
/// InitializePermissionManagerAsync.
/// </summary>
internal sealed class PermissionSyncHostedService : IHostedLifecycleService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PermissionSyncHostedService> _logger;

    public PermissionSyncHostedService(IServiceScopeFactory scopes, ILogger<PermissionSyncHostedService> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    public async Task StartedAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var initializer = scope.ServiceProvider.GetRequiredService<PermissionManagerInitializer>();
            await initializer.RetryOnConflictAsync(() => initializer.SyncPermissionsAsync(full: true, cancellationToken), cancellationToken);
            await scope.ServiceProvider.GetRequiredService<IPermissionService>().InvalidateCacheAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex,
                "PermissionManager: couldn't sync permissions. Make sure " +
                "'await app.InitializePermissionManagerAsync();' is called before app.Run() in Program.cs.");
        }
    }

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
