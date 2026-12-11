using Microsoft.Extensions.Primitives;

namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// The response body of a request with an idempotency key while its endpoint runs: it writes to the response and keeps a copy of what is written, up to a
/// limit, so that the answer can be remembered.
/// </summary>
/// <remarks>
/// Writes that fail because the client went away are ignored, so that the endpoint finishes as it would have and its answer is still remembered for the
/// request that the client sends again.
/// </remarks>
internal sealed class IdempotencyKeyCaptureStream(Stream inner, int maxSize, IHeaderDictionary responseHeaders, CancellationToken requestAborted) : Stream
{
    private readonly MemoryStream _copy = new();
    private bool _isClientGone;
    private bool _hasForwarded;
    private StringValues _contentEncoding;

    /// <summary>
    /// Gets the response's <c>Content-Encoding</c> as it was before the stream forwarded anything to the stream under it: the encoding of the bytes it
    /// keeps. A response compression under it adds its own encoding when the first write or flush reaches it, which the kept bytes don't have.
    /// </summary>
    public StringValues ContentEncoding => _hasForwarded ? _contentEncoding : responseHeaders.ContentEncoding;

    /// <summary>
    /// Gets a value indicating whether more than the limit was written.
    /// </summary>
    public bool IsOverLimit { get; private set; }

    /// <summary>
    /// Gets the number of bytes written, within the limit or not.
    /// </summary>
    public long WrittenLength { get; private set; }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>
    /// Gets what was written, if it is within the limit.
    /// </summary>
    public byte[] GetCopy() => _copy.ToArray();

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        Keep(buffer);

        if (_isClientGone)
            return;

        BeforeForward();

        try
        {
            inner.Write(buffer);
        }
        catch (Exception ex) when (IsClientGone(ex))
        {
            _isClientGone = true;
        }
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Keep(buffer.Span);

        if (_isClientGone)
            return;

        BeforeForward();

        try
        {
            await inner.WriteAsync(buffer, cancellationToken);
        }
        catch (Exception ex) when (IsClientGone(ex))
        {
            _isClientGone = true;
        }
    }

    public override void Flush()
    {
        if (_isClientGone)
            return;

        BeforeForward();

        try
        {
            inner.Flush();
        }
        catch (Exception ex) when (IsClientGone(ex))
        {
            _isClientGone = true;
        }
    }

    public override async Task FlushAsync(CancellationToken cancellationToken)
    {
        if (_isClientGone)
            return;

        BeforeForward();

        try
        {
            await inner.FlushAsync(cancellationToken);
        }
        catch (Exception ex) when (IsClientGone(ex))
        {
            _isClientGone = true;
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    private void BeforeForward()
    {
        if (!_hasForwarded)
        {
            _hasForwarded = true;
            _contentEncoding = responseHeaders.ContentEncoding;
        }
    }

    private void Keep(ReadOnlySpan<byte> buffer)
    {
        WrittenLength += buffer.Length;

        if (IsOverLimit)
            return;

        if (_copy.Length + buffer.Length > maxSize)
        {
            IsOverLimit = true;
            _copy.SetLength(0);
            return;
        }

        _copy.Write(buffer);
    }

    private bool IsClientGone(Exception exception) =>
        requestAborted.IsCancellationRequested && exception is OperationCanceledException or IOException;
}
