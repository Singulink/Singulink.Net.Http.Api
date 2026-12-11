using Singulink.IO;
#if WINDOWS
using System.Reflection;
#elif !__WASM__
using Windows.Storage;
#endif

namespace Singulink.Net.Http.Api.Client;

/// <summary>
/// Keeps the token of a persistent session between app launches, for the session token and the session token changed callback of an API client.
/// </summary>
/// <remarks>
/// <para>
/// The token is kept:
/// </para>
/// <list type="table">
/// <listheader><term>Platform</term><description>Storage</description></listheader>
/// <item><term>Android</term><description>In the app's password vault, which encrypts it with an Android Keystore key.</description></item>
/// <item><term>iOS</term><description>In a keychain item that only this device can read, available from the first unlock after the device
/// starts.</description></item>
/// <item><term>Uno Platform desktop</term><description>In the app's local settings, encrypted for the Windows user with DPAPI on Windows and unencrypted on
/// Linux and macOS.</description></item>
/// <item><term>Windows App SDK, packaged or not</term><description>In a file encrypted for the Windows user with DPAPI, by default in a folder named after the
/// app's entry assembly in the user's local application data folder (see <see cref="FolderPath"/>).</description></item>
/// <item><term>WebAssembly</term><description>Nowhere, since the browser holds the session cookie: <see cref="Read"/> returns <see langword="null"/> and
/// <see cref="Write(string?)"/> does nothing.</description></item>
/// </list>
/// <para>
/// Reading and writing are best effort: a token that can't be read or written, such as in a keychain before the first unlock after the device starts, is
/// reported to the error handler instead of throwing, so that the session goes on in memory. A stored token that can't be decrypted, such as
/// one that a backup carried to another device or Windows user, reads as <see langword="null"/>. It is removed then, except on Android, where it stays
/// until the next write.
/// </para>
/// <para>
/// A write that fails leaves the token that was stored before it: on iOS the stored item is changed in place, and elsewhere the stored token is replaced as a
/// whole. If the service had refreshed the session since the stored token was written, the stored token is out of date. Unless a later write succeeds, the app
/// presents it at its next launch, and the service treats it as stolen and ends the session. On Android before version 6.0, the password vault can't be used,
/// so reads and writes fail and no token is stored.
/// </para>
/// <para>
/// On iOS and Android, a token that an earlier version kept in the app's local settings under <see cref="Name"/>, unencrypted, is moved into the keychain
/// or the password vault, and removed from the settings, when they have no token.
/// </para>
/// </remarks>
public sealed class SessionTokenStore
{
    private const string DefaultName = "SessionToken";

    private readonly Action<Exception>? _errorHandler;

#if !__WASM__ && !WINDOWS
    private readonly Func<IDictionary<string, object>> _getSettings;

    // The iOS and Android storage, or null on other platforms.
    private readonly ISessionTokenStorage? _platformStorage;
#endif

    /// <summary>
    /// Initializes a new instance of the <see cref="SessionTokenStore"/> class.
    /// </summary>
    /// <param name="name">The name that the token is stored under: the user name in the password vault on Android, which compares names ignoring case, the
    /// account of the keychain item on iOS, the key in the local settings on Uno Platform desktop, and the name of the file in Windows App SDK apps, with a
    /// <c>.dat</c> extension. In Windows App SDK apps it must therefore be a valid file name that doesn't start with a space and isn't a name that Windows
    /// reserves for a device, such as <c>NUL</c>. Default is <c>"SessionToken"</c>.</param>
    /// <param name="errorHandler">A callback that receives the exceptions of reads and writes that failed. Default is <see langword="null"/>, which ignores
    /// them.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty, or in Windows App SDK apps, not a valid file name, starts with a space or is a
    /// name that Windows reserves for a device.</exception>
    public SessionTokenStore(string name = DefaultName, Action<Exception>? errorHandler = null)
#if !__WASM__ && !WINDOWS
        : this(name, errorHandler, () => ApplicationData.Current.LocalSettings.Values, PlatformSessionTokenStorage.Create(name))
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SessionTokenStore"/> class that keeps the token in the specified iOS or Android storage, or in the
    /// specified settings if there is none.
    /// </summary>
    /// <param name="name">The name that the token is stored under.</param>
    /// <param name="errorHandler">A callback that receives the exceptions of reads and writes that failed.</param>
    /// <param name="getSettings">Gets the app's local settings.</param>
    /// <param name="platformStorage">The iOS or Android storage, which the token stored in the settings is moved to, or <see langword="null"/> to keep the
    /// token in the settings.</param>
    internal SessionTokenStore(string name, Action<Exception>? errorHandler, Func<IDictionary<string, object>> getSettings,
        ISessionTokenStorage? platformStorage = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        Name = name;
        _errorHandler = errorHandler;
        _getSettings = getSettings;
        _platformStorage = platformStorage;
    }
#else
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

#if WINDOWS
        if (!PathFormat.Current.IsValidEntryName(name + ".dat", PathOptions.NoUnfriendlyNames))
            throw new ArgumentException($"The name '{name}' is not a valid file name.", nameof(name));
#endif

        Name = name;
        _errorHandler = errorHandler;
    }
#endif

    /// <summary>
    /// Gets the name that the token is stored under.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the folder that Windows App SDK apps keep the token's file in, or <see langword="null"/> for a folder named after the app's entry assembly in
    /// the user's local application data folder. Other platforms don't use it. Default is <see langword="null"/>.
    /// </summary>
    public IAbsoluteDirectoryPath? FolderPath { get; init; }

    /// <summary>
    /// Reads the stored token.
    /// </summary>
    /// <remarks>
    /// Returns <see langword="null"/> if there is none, or if it can't be read, which is reported to the error handler.
    /// </remarks>
    public string? Read()
    {
        try
        {
            return ReadCore();
        }
        catch (Exception ex)
        {
            _errorHandler?.Invoke(ex);
            return null;
        }
    }

    /// <summary>
    /// Stores the token, or removes the stored one if it is <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// A failure is reported to the error handler. Matches the session token changed callback of an API client.
    /// </remarks>
    /// <param name="token">The token to store, or <see langword="null"/> to remove the stored token.</param>
    public void Write(string? token)
    {
        try
        {
            WriteCore(token);
        }
        catch (Exception ex)
        {
            _errorHandler?.Invoke(ex);
        }
    }

#if __WASM__
    private string? ReadCore() => null;

    private void WriteCore(string? token)
    {
    }
#elif WINDOWS
    private string? ReadCore() => FileSessionTokenStorage.Read(GetFile());

    private void WriteCore(string? token) => FileSessionTokenStorage.Write(GetFile(), token);

    private IAbsoluteFilePath GetFile()
    {
        var folder = FolderPath ?? DirectoryPath.GetSpecialFolder(Environment.SpecialFolder.LocalApplicationData).CombineDirectory(
            Assembly.GetEntryAssembly()?.GetName().Name ?? AppDomain.CurrentDomain.FriendlyName, PathOptions.None);

        return folder.CombineFile(Name + ".dat", PathOptions.NoUnfriendlyNames);
    }
#else
    private string? ReadCore()
    {
        if (_platformStorage is null)
            return SettingsSessionTokenStorage.Read(_getSettings(), Name);

        if (_platformStorage.Read() is { } token)
            return token;

        // Versions that kept the token in the app's settings on iOS and Android, such as Uno Platform apps with the Skia renderer on version 4.0.0 of this
        // library, stored it unencrypted, so it is moved over and removed from the settings.
        var settings = _getSettings();

        if (SettingsSessionTokenStorage.Read(settings, Name) is not { } settingsToken)
            return null;

        try
        {
            _platformStorage.Write(settingsToken);
            settings.Remove(Name);
        }
        catch (Exception ex)
        {
            // The token stays in the settings, so that the next read moves it, and the session goes on with it.
            _errorHandler?.Invoke(ex);
        }

        return settingsToken;
    }

    private void WriteCore(string? token)
    {
        if (_platformStorage is null)
        {
            SettingsSessionTokenStorage.Write(_getSettings(), Name, token);
            return;
        }

        // A token that a failed move left in the settings is out of date once there is another token or none, and would otherwise be moved over once the
        // session ends. When the token is removed, both go even if the other fails. After a new token, it goes once the token is stored, so that a write
        // that fails keeps it.
        if (token is null)
        {
            try
            {
                _getSettings().Remove(Name);
            }
            finally
            {
                _platformStorage.Write(null);
            }

            return;
        }

        _platformStorage.Write(token);
        _getSettings().Remove(Name);
    }
#endif
}
