namespace Singulink.Net.Http.Api.Service.Uploads;

/// <summary>
/// Provides the options of an upload endpoint mapped with <c>MapChunkedUpload</c>.
/// </summary>
/// <remarks>
/// The upload endpoint checks the options when it takes them, after which they can't be changed, and their setters throw an
/// <see cref="InvalidOperationException"/>.
/// </remarks>
public sealed class ChunkedUploadEndpointOptions
{
    /// <summary>
    /// Gets or sets the largest upload of the endpoint, in bytes, or <see langword="null"/> for <see cref="ChunkedUploadOptions.MaxSize"/>. Must be at
    /// least zero. Default is <see langword="null"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public long? MaxSize {
        get;
        set {
            EnsureNotFrozen();
            if (value is { } size)
                ArgumentOutOfRangeException.ThrowIfNegative(size, nameof(value));

            field = value;
        }
    }

    /// <summary>
    /// Gets or sets the function that gets the ID of the user that a request of the endpoint is made for, or <see langword="null"/> for the session's user.
    /// Default is <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An endpoint with the function reads no session. The function is called with the request's context on every request of the endpoint's uploads: the
    /// creation, each chunk, the status, the cancellation, the completion and the direct upload. It can be called for several requests at the same time.
    /// </para>
    /// <para>
    /// The endpoint's uploads belong to the ID that the function returns, as the uploads of other endpoints belong to the session's user. A request finds
    /// only the uploads of its ID, so the ID must stay the same for every request of an upload until the upload finishes or expires. The limits of a user's
    /// open uploads apply to the ID, which an <see cref="IUploadLimitsProvider"/> receives.
    /// </para>
    /// <para>
    /// The request's origin is checked before the function is called, as a read of the session token checks it. The user ID precondition (see
    /// <see cref="SessionHandlingOptions.UserIdPreconditionQueryName"/>) is not checked.
    /// </para>
    /// <para>
    /// The function refuses a request by throwing an <see cref="ApiException"/>, which fails the request as an exception of an endpoint does. An ID that is
    /// <see langword="null"/> or empty fails the request with an <see cref="InvalidOperationException"/>.
    /// </para>
    /// <para>
    /// Users are told apart by their IDs alone: an ID that the function returns which is also the ID of a session's user, or one that the function of
    /// another endpoint returns, is the same user for the limits of open uploads and in the upload store. An upload is still found only on the endpoint and
    /// route values it was created with.
    /// </para>
    /// </remarks>
    public Func<HttpContext, ValueTask<string>>? UserIdResolver {
        get;
        set {
            EnsureNotFrozen();
            field = value;
        }
    }

    /// <summary>
    /// Gets a value indicating whether the options are in use: the upload endpoint checked them (see <see cref="Validate"/>) when it took them, and they can no
    /// longer be changed.
    /// </summary>
    public bool IsFrozen { get; private set; }

    /// <summary>
    /// Checks the options as the upload endpoint does when it takes them.
    /// </summary>
    /// <remarks>
    /// Each value is checked when it is set, and no rule involves more than one of them, so this does not throw.
    /// </remarks>
    public void Validate()
    {
        var problems = GetProblems();

        if (problems.Count > 0)
            throw new InvalidOperationException(string.Join(" ", problems));
    }

    /// <summary>
    /// Checks the options (see <see cref="Validate"/>) and keeps them from being changed from then on, when the upload endpoint takes them. Options that are
    /// frozen already stay as they are.
    /// </summary>
    /// <exception cref="InvalidOperationException">The options are not valid. The message lists every problem.</exception>
    internal void Freeze()
    {
        if (IsFrozen)
            return;

        Validate();
        IsFrozen = true;
    }

    /// <summary>
    /// Gets the problems of the options, which <see cref="Validate"/> reports.
    /// </summary>
    internal List<string> GetProblems()
    {
        return [];
    }

    private void EnsureNotFrozen()
    {
        if (IsFrozen)
            throw new InvalidOperationException($"The {nameof(ChunkedUploadEndpointOptions)} are in use, so they can no longer be changed.");
    }
}
