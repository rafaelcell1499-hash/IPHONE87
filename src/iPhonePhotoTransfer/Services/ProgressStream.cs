namespace iPhonePhotoTransfer.Services;

/// <summary>Write-only pass-through stream that reports the number of bytes written.</summary>
public sealed class ProgressStream : Stream
{
    private readonly Stream _inner;
    private readonly Action<long> _onProgress;
    private long _total;

    public ProgressStream(Stream inner, Action<long> onProgress) { _inner = inner; _onProgress = onProgress; }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _total;
    public override long Position { get => _total; set => throw new NotSupportedException(); }
    public override void Flush() => _inner.Flush();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
        _inner.Write(buffer, offset, count);
        _total += count;
        _onProgress(_total);
    }
}
