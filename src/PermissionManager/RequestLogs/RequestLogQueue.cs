using System.Threading.Channels;

namespace PermissionManager.RequestLogs;

/// <summary>In-memory queue of request logs waiting to be written. When full, new entries are dropped.</summary>
internal sealed class RequestLogQueue
{
    private readonly Channel<PmRequestLog> _channel;
    private long _dropped;

    public RequestLogQueue(PermissionManager.Options.PermissionManagerOptions options)
    {
        _channel = Channel.CreateBounded<PmRequestLog>(new BoundedChannelOptions(Math.Max(100, options.RequestLogging.QueueCapacity))
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false
        });
    }

    public ChannelReader<PmRequestLog> Reader => _channel.Reader;

    public long Dropped => Interlocked.Read(ref _dropped);

    public void Enqueue(PmRequestLog entry)
    {
        if (!_channel.Writer.TryWrite(entry))
            Interlocked.Increment(ref _dropped);
    }

    public void Complete() => _channel.Writer.TryComplete();
}
