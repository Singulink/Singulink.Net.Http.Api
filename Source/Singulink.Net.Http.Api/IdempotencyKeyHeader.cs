using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Singulink.Net.Http.Api;

/// <summary>
/// The request header that carries an idempotency key, which the client of the <c>Singulink.Net.Http.Api.Client</c> package sends and the
/// <c>Singulink.Net.Http.Api.Service</c> package reads. Its value is a structured field string, as in the IETF draft of the <c>Idempotency-Key</c> header:
/// the key in double quotes, with a backslash before each double quote and backslash in it.
/// </summary>
internal static class IdempotencyKeyHeader
{
    /// <summary>
    /// The name of the header.
    /// </summary>
    public const string Name = "Idempotency-Key";

    /// <summary>
    /// The longest key, in characters.
    /// </summary>
    public const int MaxKeyLength = 255;

    /// <summary>
    /// Gets the value of the header for a key of printable ASCII characters.
    /// </summary>
    public static string Format(string key)
    {
        var builder = new StringBuilder(key.Length + 2).Append('"');

        foreach (char c in key)
        {
            if (c is '"' or '\\')
                builder.Append('\\');

            builder.Append(c);
        }

        return builder.Append('"').ToString();
    }

    /// <summary>
    /// Reads the key of a value of the header: a structured field string, or, as clients that don't quote it send it, a value without quotes. A key is
    /// from 1 to <see cref="MaxKeyLength"/> printable ASCII characters, and a key without quotes has no space, double quote or backslash.
    /// </summary>
    public static bool TryParse(string value, [NotNullWhen(true)] out string? key)
    {
        key = null;

        if (value.Length is 0)
            return false;

        if (value[0] is not '"')
        {
            foreach (char c in value)
            {
                if (c is <= ' ' or > '~' or '"' or '\\')
                    return false;
            }

            if (value.Length > MaxKeyLength)
                return false;

            key = value;
            return true;
        }

        var builder = new StringBuilder(value.Length);

        for (int i = 1; i < value.Length; i++)
        {
            char c = value[i];

            if (c is '"')
            {
                if (i != value.Length - 1 || builder.Length is 0 or > MaxKeyLength)
                    return false;

                key = builder.ToString();
                return true;
            }

            if (c is '\\')
            {
                if (++i == value.Length || value[i] is not ('"' or '\\'))
                    return false;

                c = value[i];
            }
            else if (c is < ' ' or > '~')
            {
                return false;
            }

            builder.Append(c);
        }

        return false;
    }
}
