# Playing and hosting Cardbash

Use matching game builds on all machines. Friends need the complete game export and an invitation.

| Multiplayer action | What to enter or share |
| --- | --- |
| **Play Online** | Enter a display name, the Ubuntu server's hostname or IP, port and your private `id:key`. The first admitted friend owns the lobby. |
| **Host Local Game** | Enter a name, select the interface connected to your friends and choose a UDP port (default 7777). Share the displayed address, port and **Copy invite** value privately. |
| **Join Local Game** | Enter a name, the host’s numeric address, port and copied local invitation. Use 127.0.0.1 for two instances on one computer. |

For a LAN-only match, keep both computers on the same local network. The regular client binds the selected address, and guests connect directly. If needed, allow inbound UDP on that port on the host’s private-network firewall profile, restricted to the LAN subnet. The Ubuntu service can be offline throughout.

The owner selects the arena and match rules. Everyone chooses a deck and team and readies up. Players with no valid saved deck get a temporary starter deck. Choose different teams to play against each other. One ready player can start. The results screen lasts five seconds, then the same group returns to its lobby. An online owner who leaves passes ownership to the longest-connected remaining player. The last departure clears the online lobby. **End Local Game** disconnects all guests, invalidates the invite and releases the host port. Host loss returns guests to the menu after ENet detects the disconnect.

Online invite storage is opt-in. The checkbox saves a plaintext key under the current OS user’s game-data directory. Anyone with access to that file can use the invitation. Uncheck the box to delete it. Local invites last for one host session.

## Build and update

Run these commands from the project root on Linux after importing the project.
Use Python 3.10+, the Godot 4.7 .NET editor, matching .NET release templates
and the .NET SDK for net8.0. Set `GODOT_BIN` to the editor path if detection fails.

| Command | Output under `builds/` |
| --- | --- |
| `./cardbash build` | Linux client and server from one export |
| `./cardbash build all` | Both Linux packages and the Windows client |
| `./cardbash build client` | `Cardbash-client-linux.tar.gz` |
| `./cardbash build windows` | `Cardbash-client-windows.zip` |
| `./cardbash build server` | `Cardbash-server-linux.tar.gz` |

Extract each package into its own empty directory. Launch `CardBash.exe` on
Windows or `./CardBash.x86_64` on Linux. For manual dedicated startup run
`./start-server.sh` after creating the configuration described below.
The server uses the same Linux executable with the headless server arguments.

### Update an existing Ubuntu server

The updater expects the systemd installation below, SSH access with sudo,
and standard Ubuntu tools including `ss`, `flock`, `tar` and `sha256sum`.
Use an SSH config alias for a custom port or identity file. Run this when
players have finished because restarting the service disconnects everyone.

```sh
./cardbash update user@host --windows
```

Omit `--windows` when you only need Linux builds. To remember the SSH destination,
add `export CARDBASH_SSH=user@host` to your local shell profile. Then run
`./cardbash update` or `./cardbash update --windows`. Share the matching client
archive with players after the update.

The command rebuilds locally, uploads the server and installer, verifies checksums
and stages the release before stopping the service. It replaces the entire
`/opt/cardbash` directory. Keep custom configuration and invitations in
`/etc/cardbash`. The update leaves that directory, systemd unit and service state
under `/var/lib/cardbash` untouched.

If the service fails to open a UDP socket within 15 seconds or exits during
the startup check, the installer attempts to restore and restart the previous
installation. Check `sudo journalctl -u cardbash -n 30` on failure.
Successful updates print the previous installation's path under
`/opt/cardbash-release.*/previous`. Backups accumulate until you remove them.
Confirm a client can join before discarding old backups.

## Ubuntu service

1. For a first installation, build and extract the Linux server package on the development machine.

   ```sh
   ./cardbash build server
   mkdir -p ../cardbash-linux
   tar -xzf builds/Cardbash-server-linux.tar.gz -C ../cardbash-linux
   ```

2. Check the export log for .NET publish errors and copy the **whole export directory**, including the PCK and managed runtime directory, to `/opt/cardbash`. Keep the files root-owned and executable/readable by the service account. Create the service user and configuration directory on Ubuntu.

   ```sh
   sudo useradd --system --user-group --home-dir /var/lib/cardbash --shell /usr/sbin/nologin cardbash
   sudo install -d -o root -g cardbash -m 0750 /etc/cardbash
   sudo install -o root -g cardbash -m 0640 deploy/server.example.json /etc/cardbash/server.json
   sudo install -o root -g cardbash -m 0640 deploy/players.example.json /etc/cardbash/players.json
   ```

3. In a private editor replace the placeholder in `players.json`. Give each friend a unique case-sensitive ID (1–32 ASCII letters, digits, underscores or hyphens) and a unique key. For each friend generate **32 random bytes**. For example, in a private PowerShell 7 session run `[Convert]::ToHexString([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))`. Store those 64 hex characters as the JSON value. Privately deliver only that friend's `id:key` and the endpoint. Keep the allowlist outside the project, game export, shell arguments and logs.

4. The example policy listens on UDP 7777 with 16 transport slots and a maximum of eight lobby members. Set `bind` to a specific local interface address to restrict the listener. The owner can lower the seat limit while retaining enough seats for admitted and reserved players. Configuration loads at startup. To rotate a key, replace its value and deliver the new invitation. To revoke access, remove that ID. Restart the service to disconnect existing sessions and load the edited list. An empty or invalid list prevents startup.

5. Install the supplied unit and run it under systemd.

   ```sh
   sudo install -m 0644 deploy/cardbash.service /etc/systemd/system/
   sudo systemctl daemon-reload
   sudo systemctl enable --now cardbash
   systemctl status cardbash
   sudo journalctl -u cardbash -f
   sudo systemctl restart cardbash
   sudo systemctl stop cardbash
   ```

   The unit starts `/opt/cardbash/CardBash.x86_64 --headless -- --server`. systemd creates the writable state directory under `/var/lib/cardbash`. For an isolated test, set `CARDBASH_CONFIG_DIR` to a directory containing disposable `server.json` and `players.json`.

6. Verify the listener with `ss -lun`. For an existing UFW configuration, preserve the current SSH rule (including any custom SSH port) before changing inbound rules. Allow only the chosen UDP game port for game traffic, e.g. `sudo ufw allow 7777/udp`. Also check the provider firewall. Behind NAT, forward that UDP port to the Ubuntu machine's LAN address. Give friends a reachable public address or hostname and verify admission from outside the LAN using the game. With carrier-grade NAT, router forwarding alone cannot provide public inbound access. Use a host with a reachable address or arrange one with the provider. [Ubuntu firewall guide](https://ubuntu.com/server/docs/how-to/security/firewalls/)

## Transport and admission

Both modes use Godot high-level ENet over UDP. The server issues a fresh challenge during SceneMultiplayer authentication. The client proves possession of the appropriate key using HMAC-SHA256. A captured proof fails against a fresh challenge. Server-side admission reserves identities and seats before exposing the lobby to a peer. The five-second authentication timeout also covers peers that fail to complete the exchange. [Godot authentication API](https://docs.godotengine.org/en/stable/classes/class_scenemultiplayer.html)

Game traffic is unencrypted. A network intermediary can inspect, tamper with or actively relay traffic. The invitation protocol provides no server certificate or transport integrity. Certificate-validated DTLS requires configuring the low-level ENet connection before connecting. This project uses the existing high-level ENet client and keeps peer relay for gameplay synchronizers. [Godot ENet connection API](https://docs.godotengine.org/en/stable/classes/class_enetconnection.html)

## Verification

Run the commands from the project root after importing the project. Set `GODOT_BIN` to the Godot 4.7 .NET editor if it is outside the bridge’s search path. The Python tests create isolated profiles and use disposable invitations. Run the build before the session tests. For a packaged release, point `--server-binary` at the extracted executable.

| Command | Result on Linux |
| --- | --- |
| `dotnet build --no-restore` | Passed with zero warnings and errors. |
| `python3 -m unittest discover -s tools/playtest -v` | All 14 playtest bridge and policy tests passed. |
| `DOTNET_ROLL_FORWARD=Major dotnet run --project tools/session-tests` | Passed proof verification, replay, malformed and oversized packets, duplicate keys and IDs, seat reservations, ownership and setting checks. |
| `python3 tools/playtest/session_test.py` | Passed dedicated startup, bind failure, admission, consecutive matches, movement replication, owner succession, idle cleanup, revocation after restart, local invite cleanup and switching modes. |
| `python3 tools/playtest/session_test.py --server-binary .godot/session-export/build/CardBash.x86_64` | Passed against the Linux release. Includes a stalled authentication, three clients competing for two seats, late join refusal, two completed matches, opposing-team combat with starter decks, movement replication and clean SIGTERM. |
| `python3 tools/playtest/session_loss_test.py` | Passed with a graphical listen host and a separate guest. Verified two matches in one lobby, one camera and HUD per player, owner enforcement, loading timeout, clean exit and host process loss. |
| `python3 tools/playtest/four_peer_test.py` | Passed four-player gameplay and departures during loading and play. |
| `python3 tools/playtest/smoke_test.py --rendered` | Passed the graphical gameplay suite, including damage, card and reward behavior, ability swaps, lost packets, reconnecting to a new lobby and teardown. |

One earlier packet-loss run saw a second charge consumed during the simultaneous-input test. A separate run exposed a HUD reading an avatar during teardown. The client now stops match processing when its local avatar leaves the scene. The full suite subsequently passed without runtime errors. The charge timing failure remains intermittent.

Two ordinary Linux exports also joined through the graphical menus with separate clean profiles, a copied invitation and only loopback available in an isolated network namespace. The online service was offline. These checks cover separate processes on a single machine. Physical LAN routing, public inbound connectivity, Ubuntu service installation and live firewall rules remain operator checks.
