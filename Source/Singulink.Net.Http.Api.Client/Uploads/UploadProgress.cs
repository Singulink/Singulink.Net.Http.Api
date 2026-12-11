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
    /// The requests without file content are the creation of an upload in chunks, the reads of its status, its completion until the response starts, and
    /// the cancellation of its handler. A request that is made again after a failure waits through the waits between its attempts, until one is answered
    /// or it fails for good, and the completion also through the reads of the status between its attempts. The value is <see langword="false"/> while
    /// chunks and direct uploads are sent, whose written bytes <see cref="BytesUploaded"/> counts instead, so the completion's wait ends when chunks are sent
    /// again.
    /// </remarks>
    public bool IsWaitingForResponse { get; }
}
