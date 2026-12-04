# Telegram keys for Paper AI

Paper AI reads Telegram channels through your own account. Telegram requires every user to have their own "application" with two keys: `api_id` (a number) and `api_hash` (a 32-character string). The keys are free and are issued once.

Paper AI only reads: it never posts, never joins channels and never marks messages as read.

## Getting the keys

1. Open <https://my.telegram.org> in a browser and sign in with your phone number. The confirmation code comes to the Telegram app (the "Telegram" chat), not by SMS.
2. Choose **API development tools**.
3. Fill in the form:
   - **App title**: any name, for example `Paper AI reader`;
   - **Short name**: 5 to 32 Latin letters and digits without spaces, for example `paperai2026`;
   - **URL**: may stay empty;
   - **Platform**: Desktop;
   - **Description**: a few words, for example `Reads my channels`.
4. Press **Create application**. The page shows **App api_id** and **App api_hash**.

Do not give `api_hash` to anyone: together with your sign-in it can act on behalf of your account.

## If my.telegram.org answers with an error

The site often answers with a bare "ERROR" or a message about too many attempts, even on the very first one. There is no official explanation; what helps, according to users:

- **Do not press the button again.** Wait a few hours, better until the next day: every attempt seems to extend the block.
- **Change the network.** Turn off VPNs and proxies or, the other way round, try another network; mobile internet often helps.
- **Change the browser.** Use a private window without extensions (ad blockers break the form) or a phone.
- **Check the form.** Short name: Latin letters and digits only, at least 5 characters; the description is not empty.
- **Try another account.** Very new accounts sometimes cannot create applications.

## Setting up Paper AI

1. Open the **Plugins** screen → **Telegram**.
2. Paste `api_id` and `api_hash` and press **Save**. `api_hash` is stored encrypted for your Windows account (on Linux and macOS, in a file only you can read).
3. Press **Sign in** and enter, one after another:
   - the phone number with the country code, for example `+15551234567`;
   - the code from the Telegram app;
   - the cloud password, if two-step verification is on.
4. Channels are added on the **Sources** screen → **Add** → **Telegram**. Search by a part of the title (your subscriptions come first, then public channels), by `@username` or by a `t.me/...` link.

The sign-in session is stored the same way. After moving the Paper AI folder to another computer, another Windows account or another system, enter `api_hash` and sign in again.

When you stop using Paper AI, end its session in the Telegram app: **Settings → Devices**.

## Proxy

If Telegram cannot be reached directly, enter a proxy in the **Proxy** field of the **Telegram** card on the **Plugins**
screen (**Set up**):

- SOCKS5: `socks5://login:password@server:port`, with the login and the password only if the proxy asks for them
  (`socks5://server:port`). A link shared in Telegram works too: `https://t.me/socks?server=…&port=…&user=…&pass=…`.
- MTProxy: a `https://t.me/proxy?server=…&port=…&secret=…` or `tg://proxy?…` link.

The field is stored encrypted, like `api_hash`, and is not shown back after saving: to change the proxy, paste the text
again; to turn it off, press **Remove** under the field. The sign-in line tells which proxy is in use: "Signed in as …,
through the proxy SOCKS5 server:port".

Only the connection to Telegram, sign-in included, goes through the proxy; RSS feeds and the model connect directly. If
the proxy does not answer or does not let Paper AI in, the card says why.
