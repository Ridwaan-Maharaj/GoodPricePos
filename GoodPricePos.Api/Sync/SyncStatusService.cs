namespace GoodPricePos.Api.Sync;

public sealed record SyncStatusSnapshot(
    bool IsOnline,
    int PendingCount,
    DateTime? LastSyncedUtc,
    string? LastError);

public sealed class SyncStatusService
{
    private readonly object _lock = new();
    private bool _isOnline;
    private int _pendingCount;
    private DateTime? _lastSyncedUtc;
    private string? _lastError;
    private volatile bool _syncRequested;

    public void RequestSyncNow() => _syncRequested = true;

    public bool ConsumeSyncRequested()
    {
        if (!_syncRequested)
            return false;

        _syncRequested = false;
        return true;
    }

    public void UpdateState(bool isOnline, int pendingCount, DateTime? lastSyncedUtc = null, string? lastError = null)
    {
        lock (_lock)
        {
            _isOnline = isOnline;
            _pendingCount = pendingCount;
            if (lastSyncedUtc.HasValue)
                _lastSyncedUtc = lastSyncedUtc.Value;
            _lastError = lastError;
        }
    }

    public SyncStatusSnapshot GetSnapshot()
    {
        lock (_lock)
        {
            return new SyncStatusSnapshot(_isOnline, _pendingCount, _lastSyncedUtc, _lastError);
        }
    }
}