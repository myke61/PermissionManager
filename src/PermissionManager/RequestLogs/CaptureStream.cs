namespace PermissionManager.RequestLogs;

/// <summary>
/// Keeps a copy of the first N bytes while writing the response to the real stream. The response isn't
/// buffered in memory; it keeps flowing to the client.
/// </summary>
internal sealed class CaptureStream : Stream
{
    private readonly Stream _inner;
    private readonly MemoryStream _captured = new();
    private readonly int _limit;

    public CaptureStream(Stream inner, int limit)
    {
        _inner = inner;
        _limit = limit;
    }

    public long TotalBytes { get; private set; }
    public bool Truncated => TotalBytes > _captured.Length;
    public byte[] Captured => _captured.ToArray();

    private void Capture(ReadOnlySpan<byte> data)
    {
        TotalBytes += data.Length;
        var room = _limit - (int)_captured.Length;
        if (room > 0)
            _captured.Write(data[..Math.Min(room, data.Length)]);
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        _inner.Write(buffer, offset, count);
        Capture(buffer.AsSpan(offset, count));
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        _inner.Write(buffer);
        Capture(buffer);
    }

    public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        await _inner.WriteAsync(buffer.AsMemory(offset, count), cancellationToken);
        Capture(buffer.AsSpan(offset, count));
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await _inner.WriteAsync(buffer, cancellationToken);
        Capture(buffer.Span);
    }

    public override void Flush() => _inner.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => TotalBytes;
    public override long Position { get => TotalBytes; set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        // The real stream belongs to ASP.NET Core; it isn't closed here.
        if (disposing) _captured.Dispose();
        base.Dispose(disposing);
    }
}
