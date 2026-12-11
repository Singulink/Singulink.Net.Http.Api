namespace Singulink.Net.Http.Api.Client;

/// <summary>
/// The progress of an upload in chunks.
/// </summary>
public readonly record struct UploadProgress
{
    /// <summary>
    /// Initializes a new instance of the <see cref="UploadProgress"/> struct.
    /// </summary>
    /// <param name="bytesUploaded">The number of bytes in the chunks that the service has acknowledged, and on platforms other than the browser also the
    /// bytes that the requests of the chunks being sent have written so far (see <see cref="UploadOptions.Progress"/>).</param>
    /// <param name="length">The length of the content in bytes.</param>
    /// <param name="isProcessing">A value indicating whether the service has received every chunk and the upload is being completed.</param>
    public UploadProgress(long bytesUploaded, long length, bool isProcessing)
    {
        BytesUploaded = bytesUploaded;
        Length = length;
        IsProcessing = isProcessing;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UploadProgress"/> struct.
    /// </summary>
    /// <param name="bytesUploaded">The number of bytes in the chunks that the service has acknowledged, and on platforms other than the browser also the
    /// bytes that the requests of the chunks being sent have written so far (see <see cref="UploadOptions.Progress"/>).</param>
    /// <param name="length">The length of the content in bytes.</param>
    /// <param name="isProcessing">A value indicating whether the service has received every chunk and the upload is being completed.</param>
    /// <param name="isWaitingForResponse">A value indicating whether a request of the upload without file content has been sent and has no response
    /// yet.</param>
    public UploadProgress(long bytesUploaded, long length, bool isProcessing, bool isWaitingForResponse) : this(bytesUploaded, length, isProcessing)
    {
        IsWaitingForResponse = isWaitingForResponse;
    }

    /// <summary>
    /// Gets the number of bytes in the chunks that the service has acknowledged, and on platforms other than the browser also the bytes that the requests
    /// of the chunks being sent have written so far (see <see cref="UploadOptions.Progress"/>).
    /// </summary>
    public long BytesUploaded { get; }

    /// <summary>
    /// Gets the length of the content in bytes.
    /// </summary>
    public long Length { get; }

    /// <summary>
    /// Gets a value indicating whether the service has received every chunk and the upload is being completed.
    /// </summary>
    public bool IsProcessing { get; }

    /// <summary>
    /// Gets a value indicating whether a request of the upload without file content has been sent and has no response yet.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The requests without file content are creating an upload in chunks, reading its status, completing it (until the response starts) and cancelling its
    /// handler.
    /// </para>
    /// <para>
    /// While such a request is retried after a failure, the value stays <see langword="true"/> through the pauses between attempts, until an attempt is
    /// answered or the request fails for good. While a completion is retried, the status reads between its attempts also count as waiting.
    /// </para>
    /// <para>
    /// The value is <see langword="false"/> while chunks or a direct upload are being sent, whose written bytes <see cref="BytesUploaded"/> counts instead,
    /// including when a completion finds missing chunks and sends them again.
    /// </para>
    /// </remarks>
    public bool IsWaitingForResponse { get; }
}
