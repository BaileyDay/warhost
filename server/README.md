# The Warhost dedicated server

A small console program that players' games connect to. It keeps rooms, and in a match it
passes every player's orders to every player in step. It does not run the game itself, needs
none of the game's files, and keeps nothing on disk. How it works is in CLAUDE.md under
"Online play".

One server holds many rooms at once. A relayed match costs it almost nothing: with one
three-sided match running it used 38 MB of memory and half a percent of one processor core
(measured 3 December 2026).

## Build it

From the repo root, for a Linux machine:

```
dotnet publish server -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o build/server/linux-x64
```

That makes one file, `build/server/linux-x64/Warhost.Server` (about 65 MB, because it carries
.NET inside it: the machine it runs on needs nothing installed). For a Windows machine use
`-r win-x64`, for an ARM Linux machine `-r linux-arm64`.

## Run it

```
./Warhost.Server                     # listens on port 7420
./Warhost.Server --port 9000         # or on another port
./Warhost.Server --wait-seconds 60   # how long a match waits for a player whose connection dropped (default 90)
./Warhost.Server --start-seconds 5   # pause between Start and the first turn (default 3)
```

It prints a line when a room opens, a match starts, a player drops or comes back, and when
two players' games disagree. Ctrl+C (or `systemctl stop`) stops it. Matches in progress end
when it stops: it keeps nothing, so restarting it empties every room.

## Put it on a server

1. Copy `Warhost.Server` to the machine, for example to `/opt/warhost/`.
2. Open TCP port 7420 in the machine's firewall (and in the host's control panel, if it
   has one of its own).
3. To have it start with the machine and restart itself if it ever stops, copy
   `warhost-server.service` (in this folder) to `/etc/systemd/system/`, then:

   ```
   sudo useradd --system --no-create-home warhost
   sudo systemctl daemon-reload
   sudo systemctl enable --now warhost-server
   journalctl -u warhost-server -f        # watch its log
   ```

4. Give players the machine's address. In the game: Play online, type a name, the address,
   and a room word they have agreed on. The first one into a room is its host.

To update it, copy the new file over the old one and `sudo systemctl restart warhost-server`.
It only needs updating when the wire format changes (`Protocol.Version` in
`net/Protocol.cs`). Changes to the game's rules or data do not touch it.

## Where it runs now

Since 3 December 2026 the studio's server is a DigitalOcean droplet (Ubuntu 24.04, 1 vCPU,
1 GB, New York) at `134.209.217.159`, port 7420, set up exactly as above. The game offers
that address in the Server box (`DefaultServer` in `view/OnlineMenu.cs`). The owner's SSH key
is on it as root.

```
ssh root@134.209.217.159 journalctl -u warhost-server -f      # watch it
# update it after a change to the wire format:
dotnet publish server -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o build/server/linux-x64
scp build/server/linux-x64/Warhost.Server root@134.209.217.159:/opt/warhost/Warhost.Server.new
ssh root@134.209.217.159 'mv /opt/warhost/Warhost.Server.new /opt/warhost/Warhost.Server && systemctl restart warhost-server'
```

Restarting it ends any match in progress.

## What it checks, and what it does not

- Every player in a room must have the same build of the game and the same data files.
  The server compares one number the games send and turns away anyone whose number differs
  from the room's.
- Who gave an order comes from the connection, never from what a game claims, so a player
  cannot give orders for another side.
- It compares the state hashes the games report (twice a second) and tells them all if two
  differ. It cannot tell which one is right: it does not run the game.
- There are no accounts and no passwords. A room is as private as its word is hard to
  guess. A player who lost their connection gets their seat back by name; while the server
  still thinks they are connected, only their own game can take the seat (it holds a key).
- It is not hardened against a determined attacker. It limits message sizes, orders per
  turn, connections (2,000) and rooms (500), and drops connections that send nonsense or go
  quiet, which is enough for playtests among people who know each other.
