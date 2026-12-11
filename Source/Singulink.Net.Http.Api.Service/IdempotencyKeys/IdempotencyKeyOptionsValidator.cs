using Microsoft.Extensions.Options;

namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// Validates <see cref="IdempotencyKeyOptions"/> when the application starts (see <see cref="IdempotencyKeyOptions.Validate"/>). It checks options of every
/// name.
/// </summary>
internal sealed class IdempotencyKeyOptionsValidator : IValidateOptions<IdempotencyKeyOptions>
{
    public ValidateOptionsResult Validate(string? name, IdempotencyKeyOptions options)
    {
        var problems = options.GetProblems();
        return problems.Count is 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(problems);
    }
}
