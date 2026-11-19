<div class="article">

# Passkey Page Protocol

This article specifies how a native app opens the passkey page and what the page returns, how sign-ins are bound to the app that began them, and the exports of `passkeys.js`. [Passkeys on the Service](../guides/passkeys.md#passkey-page) shows how to map the page.

## Opening the Page

The app opens the page with the ceremony's options:

```text
GET /passkey?op={get|create}&options={options}&redirect={callback}&state={state}
```

| Parameter | Value |
| --- | --- |
| `op` | `get` for a sign-in or verification, and `create` for a registration. |
| `options` | The ceremony's <xref:Singulink.Net.Http.Api.DataContracts.PasskeyCeremony.OptionsJson> in UTF-8, base64url encoded without padding. |
| `redirect` | The app's callback address. Unless it is allowed, the page shows an error and never navigates away. |
| `state` | An optional value of at most 256 characters, returned unchanged. |

## What the Page Returns

The page shows a Continue button (some browsers only run WebAuthn after a tap) and a Cancel button. It then navigates to the callback address with these query parameters added:

| Result | Parameters |
| --- | --- |
| Success | `state` and `credential`: the credential JSON in UTF-8, base64url encoded without padding. |
| Failure or cancel | `state`, `error` and `message`, where `error` is the name of the browser's error (see below). |

| `error` | Means |
| --- | --- |
| `NotAllowedError` | The browser refused, or the prompt was dismissed or timed out. |
| `AbortError` | Also used when the user cancels. |
| `InvalidStateError` | The device already has a passkey for the user. |
| `NotSupportedError` | |
| `SecurityError` | |
| `ConstraintError` | |
| `UnknownError` | Also used for an error that does not come from WebAuthn, such as options that cannot be read. Such an error returns to the app at once. |

If the user closes the browser's passkey prompt, the page offers to try again instead of returning at once.

#### Returning to the app

Some browsers only hand an address to an app when the user taps a link, not when a script navigates to it:

| Page | Shows |
| --- | --- |
| Still showing 2 seconds after it navigated to the callback address | A link that returns to the app with the same address. |
| Hidden after it navigated there, such as behind the app | Only that the tab can be closed. It never offers the link again. |

## Binding Sign-Ins With PKCE

Every sign-in is bound to a PKCE code challenge when it begins (see [Bind sign-ins to the app that started them](../guides/passkeys.md#bind-sign-ins-to-the-app-that-started-them)). A wrong or missing verifier fails the sign-in and uses up the ceremony. A sign-in code issued for the verified passkey is bound to the same challenge (<xref:Singulink.Net.Http.Api.Service.Passkeys.VerifiedPasskey.CodeChallenge>), so the app redeems it with the same verifier.

#### Its limit

The binding stops an app that only receives the callback. It does not stop an app that registers the same scheme and begins a sign-in of its own:

1. That app opens the page with the options of its own ceremony.
2. The user sees your page and their passkey prompt as usual.
3. The credential returns to that app, which holds the verifier.

The page cannot tell which app opened it. [RFC 8252](https://www.rfc-editor.org/rfc/rfc8252#section-8.6) describes this limit of custom schemes for OAuth on native apps.

## passkeys.js

Browser apps run WebAuthn in their own page with the shared `passkeys.js` module, an ES module, which the passkey page also serves at `{pattern}/passkeys.js`. It exports:

| Export | Does |
| --- | --- |
| `isSupported()` | Tells whether the browser supports passkeys. |
| `getCredential(optionsJson)` and `createCredential(optionsJson)` | Take the ceremony's options JSON and resolve to the credential JSON. They reject with an `Error` whose message is `"{error name}: {message}"`, such as `"NotAllowedError: ..."`. |

## Further Reading

These articles cover the related topics in more depth:

- [Passkeys on the Service](../guides/passkeys.md) - The ceremonies and mapping the passkey page.
- [Passkeys in Client Apps](../guides/passkeys-client.md) - The client side of the passkey page.

</div>
