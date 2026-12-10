<p align="center">
  <img src="web/static/logo.svg" alt="" width="88">
</p>

<h1 align="center">Atlan Breaker</h1>

<p align="center">Smart DNS server and web panel for reaching services that block your country.</p>

<p align="center">
  <img src="docs/screenshots/overview.png" alt="Atlan Breaker overview page" width="900">
</p>

Atlan Breaker answers the domains you pick with the address of one of your servers
abroad, which relays the connection. Everything else resolves normally. It is
made for services and games that block users by country, like Docker Hub,
Gemini and Spotify.

## Features

- DNS over UDP, TCP, TLS and HTTPS
- Domains, wildcards, regex and geosite categories
- Layer 7 (SNI) and Layer 4 (port) forwarding
- Remote nodes over mutual TLS, added with one command
- Client whitelist with data limits, speed caps and expiry dates
- Live stats and searchable logs
- Let's Encrypt for a domain or a plain IP, two-factor sign-in, Telegram alerts and backups
- Passive learning that files only sanction-blocked names, never names the national filter cuts
- Account page for each client: usage, quota, subscription state and the DNS address to set
- One-click updates and a full REST API
- Install script, or a Docker image for amd64 and arm64

<table>
  <tr>
    <td><img src="docs/screenshots/dns.png" alt="DNS groups"></td>
    <td><img src="docs/screenshots/nodes.png" alt="Nodes"></td>
    <td><img src="docs/screenshots/clients.png" alt="Clients"></td>
  </tr>
  <tr>
    <td align="center">DNS groups</td>
    <td align="center">Nodes</td>
    <td align="center">Clients</td>
  </tr>
</table>

## Requirements

- Linux (amd64 or arm64) with systemd
- Root access
- nftables (the installer adds it if missing)

## Install

Run as root on the panel server:

```sh
bash <(curl -fsSL https://raw.githubusercontent.com/Sir-MmD/dns-ui/main/install.sh)
```

The installer always installs the latest release. It asks for the sign-in
details and whether to use HTTPS, with Let's Encrypt for a domain or for the
server's IP address, then prints the panel address and password. Save the
password; it can be changed later but not shown again.

Run the same command again to update. It only installs when a newer release
exists, and keeps your data.

## Docker

Instead of the installer, you can run the image with Docker Compose. It uses the
host's network like the installer's service, so nothing else may use ports 53,
80 and 443.

```sh
curl -fsSLO https://raw.githubusercontent.com/Sir-MmD/dns-ui/main/compose.yaml
docker compose up -d
docker logs dns-ui
```

The first start prints the panel address and a random sign-in. To choose them,
set `DNS_UI_USERNAME`, `DNS_UI_PASSWORD`, `DNS_UI_PORT` and `DNS_UI_PATH` in
`compose.yaml` before that start. `DNS_UI_DOMAIN` (a domain or the server's IP)
and `DNS_UI_EMAIL` turn on HTTPS. Layer 4 needs IP forwarding on the host:
`sysctl -w net.ipv4.ip_forward=1`.

- Menu: `docker exec -it dns-ui dns-ui`
- Update: `docker compose pull && docker compose up -d`
- Nodes: the **Add node** dialog also shows a `docker run` command for the node

## Adding a node

In the panel, open **Nodes > Add node** and run the command it shows as root on
the new server. The command is valid for 30 minutes. The panel server itself can
forward too, as "This server".

## How it works

Clients use Atlan Breaker as their DNS server. Names in your DNS groups are answered
with a node's address, and the node relays the traffic. Other names resolve
normally.

### Layer 7

For TLS and HTTP (ports 443 and 80). The node reads the host name from the
connection and connects to the real site. It never decrypts the traffic.

```mermaid
sequenceDiagram
    autonumber
    participant C as Client
    participant D as Atlan Breaker
    participant N as Node (198.51.100.10)
    participant S as open.spotify.com
    C->>D: DNS query for open.spotify.com
    D-->>C: 198.51.100.10, the node
    C->>N: TLS to port 443, open.spotify.com in the hello
    Note over N,S: reads the name, checks the client<br/>may use this group, looks it up
    N->>S: opens open.spotify.com:443
    Note over C,S: the connection is relayed both ways, still encrypted
```

### Layer 4

For any other TCP or UDP port, such as game traffic. Each group gets a pool IP
on the node. On a lookup, the node maps that client to the real address, then
Atlan Breaker answers with the pool IP and nftables forwards the group's ports.

```mermaid
sequenceDiagram
    autonumber
    participant C as Client
    participant D as Atlan Breaker
    participant N as Node (pool IP 203.0.113.13)
    participant G as match.igamecj.com
    C->>D: DNS query for match.igamecj.com
    D->>N: map this client to match.igamecj.com
    Note over N,G: looks the name up and adds<br/>client → real IP to nftables
    D-->>C: 203.0.113.13, the pool IP
    C->>N: UDP to 203.0.113.13:17500, a port of the group
    N->>G: forwarded by nftables
    Note over C,G: replies come back the same way, through the node
```

## Learning new names

The panel can watch what its clients ask for and find domains a group is missing.
It keeps only counts in memory and writes nothing until it files a name.

A name is proposed when several clients ask it just after a group name, or when
one client asks it again and again with no group name before it. The panel then
probes the name from its own server, on 443 or on the ports of the group, before
anything is filed.

Only a sanction block is filed on its own:

- HTTP 451, or HTTP 403 whose page names a sanction, a country or a region.
- A name of a known sanctioned service, even when the probe only sees a cut: large
  exchanges (Binance, Coinbase, Kraken, Bybit, OKX, KuCoin, Crypto.com, Bitstamp,
  Bitfinex, Gemini) and Docker Hub. Iran cuts those at the connection level too, so
  the sanction page never shows.
- Layer 4 groups: a cut on every TCP port of the group.

Every other result is held back:

- A reset, a timeout or a TLS version or cipher mismatch is the national filter,
  not a sanction. A site filtered this way opens abroad without any relay of
  ours, so it stays out of the list for a day.
- A plain 403 is usually a bot or data-centre check. The list shows it as
  `403 · not sanction` and it is not filed.
- A name that opens, or does not resolve, is looked at again later.

The plain resolvers of Iran answer a blocked name with a filter address
(`10.10.34.x`), and that answer is cached everywhere. The node ignores such an
address and asks the name again over DNS over HTTPS through its own outbound,
which sees the real address. Without this, a learned name resolves to the right
address but its connection goes to nothing.

A filed name joins its own group, `یادگیری خودکار: <group>`, with the same relay
and ports as the group it was seen next to. The panel probes it again every 30
minutes and takes it back out after it opens twice in a row. Rejected names are
kept in the database, so a restart does not propose them again. Both switches
sit on the DNS page: **Learn names automatically** and **File sanction names**.

A repeated name with no group needs a group to join. Pick one under **Layer 4
group for names with no group** on the DNS page: the panel probes the name on the
ports of that group and files it as Layer 4, with the same ports. This is how a
sanctioned game that has no group yet is learned. Without a pick, such a name
goes to the Layer 7 relay, which a game cannot use.

## Ports

| Port | On | Used for |
|---|---|---|
| 53 UDP/TCP | panel | DNS |
| 853 TCP | panel | DNS over TLS (optional) |
| panel port | panel | Web panel, API, DNS over HTTPS (optional) |
| 80, 443 TCP | panel, nodes | Layer 7 forwarding, Let's Encrypt |
| 2097 TCP | nodes | Panel connection |
| group ports | pool IPs | Layer 4 forwarding |

## Managing the server

Run `dns-ui` as root for the server menu (with Docker: `docker exec -it dns-ui
dns-ui`): show the panel address, change the sign-in, port or path, turn off
two-factor, restart, stop, view the log or uninstall. Data lives in
`/etc/dns-ui` and the service is `dns-ui`.

Update the panel from **Settings > Update** or by running the install command again
(with Docker, pull the new image). Nodes then move to the panel's version on their
own, one at a time, including any that were offline once they are back. Nodes in
Docker update by pulling their image.

## If something does not open

The panel checks the relay itself every 10 minutes and warns on Telegram when a
name stops answering. A **Test** button beside each learned name shows the DNS
answer, the real address, the probe from this server and the relayed handshake.
See [docs/troubleshooting.md](docs/troubleshooting.md) for the common cases: a
`10.10.34.x` answer, an exit the site refuses, and a client with no address.

## API

Create a token in **Settings > API** and send it as a bearer token:

```sh
curl -H "Authorization: Bearer $TOKEN" https://panel.example.com:2053/secret/api/v1/groups
```

The **API** page in the panel documents every call.

## Building from source

Needs Go 1.27.4+, Node.js with npm, and curl.

```sh
git clone https://github.com/Sir-MmD/dns-ui.git
cd dns-ui
./build.sh
```

The binaries are written to `dist/`. To install one, point the installer at it:

```sh
DNS_UI_BIN=dist/dns-ui-linux-amd64 bash install.sh
```

## License

[PolyForm Perimeter License 1.0.1](LICENSE). Free to use and change, for
personal or commercial purposes, including running a paid DNS service. Selling
Atlan Breaker or a changed version of it is not allowed. Bundled geo files, flags and
libraries keep their own licenses.
