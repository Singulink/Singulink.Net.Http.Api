using Singulink.Net.Http.Api.Service.Uploads;

namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// A provider of limits by user ID, which records the users that it was called for.
/// </summary>
public sealed class LimitsProvider : IUploadLimitsProvider
{
    private readonly Dictionary<string, UploadLimits?> _limits = [];
    private readonly List<string> _calls = [];

    public ApiException? Failure { get; init; }

    public List<string> Calls
    {
        get {
            lock (_calls)
                return [.. _calls];
        }
    }

    public UploadLimits? this[string userId]
    {
        set {
            lock (_limits)
                _limits[userId] = value;
        }
    }

    public ValueTask<UploadLimits?> GetLimitsAsync(HttpContext context, string userId, CancellationToken cancellationToken)
    {
        context.Request.Path.Value.ShouldNotBeNull().ShouldContain("/uploads");

        lock (_calls)
            _calls.Add(userId);

        if (Failure is not null)
            throw Failure;

        lock (_limits)
            return new(_limits.GetValueOrDefault(userId));
    }
}
