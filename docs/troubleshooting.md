# Troubleshooting

## A learned name is on the list but does not open

Open **DNS groups**, find the name in **Learned domains**, and press **Test**.
The row shows four lines:

- `relay` – a TLS handshake with the name through the outbound. `ok` means the
  whole path works.
- `real IP` – the address the outbound reads. `failed` means the name could not
  be resolved even through the tunnel.
- `here` – the panel's own probe from this server.
- `DNS` – the answer this server gives clients.

Match the failing line to one of the cases below.

## The DNS answer is 10.10.34.x

`10.10.34.0/24` is the Iranian filter's address for a name it cuts, and every
plain resolver here returns it. A relayed connection to that address goes
nowhere. The node ignores such an answer and asks the name again over DNS over
HTTPS through its own outbound (Cloudflare, then Google). If `real IP` still
fails, the outbound itself is down: check the node's outbound on the **Nodes**
page.

## The exit refuses the site (WARP)

Some services (Binance, other exchanges) refuse the Cloudflare WARP addresses
that the exit nodes use, so the exit cannot open them. A name on the known
sanctioned list is filed on this server's own outbound instead of the exits: its
learned group has `This server` as the node and no exit servers. Add more
services to that list on the **DNS groups** page, in **Known sanctioned
services**.

When every exit of a group fails, the relay also tries this server's own
outbound as the last way out.

## A client gets no answer

A client is matched by address. With the whitelist on, a client that has no IP
and no announced address is answered with `REFUSED`. The **Clients** page marks
such a row `no address`. Fix it by adding an IP to the client, or have the client
open its portal link, which announces its current address.

The relay check also sends a Telegram message once a day for a client without an
address.

## The relay check and its alerts

The panel reaches up to two domains of every Layer 7 group through the outbound
every 10 minutes and logs `relay check`. On a change it sends a Telegram message
(`DNS-UI: <name> cannot be reached through the relay`) and another one when the
name works again. Telegram must be on in **Settings > Telegram**.

A client close to its quota (80% by default) also gets one message a day.

## A new release must reach the nodes

Bump the version on every change. The build script accepts it directly:

```sh
DNS_UI_VERSION=v0.2.12 ./build.sh
```

Nodes move to the panel's version on their own, one at a time, when **Update
nodes too** is on.
