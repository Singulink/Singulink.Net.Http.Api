#if __IOS__
using Foundation;
using Security;

namespace Singulink.Net.Http.Api.Client;

/// <content>
/// The iOS storage: keychain items that only this device can read, once it has been unlocked since it was turned on. Their accessibility keeps backups
/// from carrying them to other devices.
/// </content>
internal static partial class SessionTokenStoreNative
{
    // Readable and writable while the device is locked, as long as it has been unlocked since it was turned on, so that a session token that changes while
    // the app runs on a locked device is still stored. Items that earlier versions added "when unlocked" move to it at their next write.
    private const SecAccessible Accessibility = SecAccessible.AfterFirstUnlockThisDeviceOnly;

    private static bool IsSupportedCore => true;

    private static string? ReadCore(string name)
    {
        var record = SecKeyChain.QueryAsRecord(CreateQuery(name), out var status);

        if (status is SecStatusCode.ItemNotFound)
            return null;

        if (status is not SecStatusCode.Success)
            throw new InvalidOperationException($"The session token could not be read from the keychain ({status}).");

        return record?.ValueData?.ToString(NSStringEncoding.UTF8);
    }

    private static void WriteCore(string name, string? token)
    {
        if (token is null)
        {
            var removeStatus = SecKeyChain.Remove(CreateQuery(name));

            if (removeStatus is not (SecStatusCode.Success or SecStatusCode.ItemNotFound))
                throw new InvalidOperationException($"The session token could not be removed from the keychain ({removeStatus}).");

            return;
        }

        var data = NSData.FromString(token, NSStringEncoding.UTF8);

        // The item is changed in place, so that a write that fails leaves the item as it was. The update also sets the accessibility, which moves an item
        // that an earlier version added.
        var status = SecKeyChain.Update(CreateQuery(name), new SecRecord { ValueData = data, Accessible = Accessibility });

        if (status is SecStatusCode.ItemNotFound)
        {
            status = SecKeyChain.Add(new SecRecord(SecKind.GenericPassword) {
                Service = StoreName,
                Account = name,
                Accessible = Accessibility,
                ValueData = data,
            });
        }

        if (status is not SecStatusCode.Success)
            throw new InvalidOperationException($"The session token could not be stored in the keychain ({status}).");
    }

    private static SecRecord CreateQuery(string name) => new(SecKind.GenericPassword) { Service = StoreName, Account = name };
}
#endif
