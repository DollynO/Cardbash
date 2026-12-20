#!/bin/bash
# Called over SSH by ./cardbash update after upload and checksum verification.
set -euo pipefail

live=/opt/cardbash
service=cardbash.service
systemctl cat "$service" >/dev/null
command -v ss >/dev/null
exec 9>/run/cardbash-update.lock
flock -n 9 || { echo "Another Cardbash update is running." >&2; exit 1; }
if [[ ! -x "$live/CardBash.x86_64" || -L "$live" ]]; then
    echo "Expected an existing installation at $live. See docs/multiplayer.md." >&2
    exit 1
fi

release=$(mktemp -d /opt/cardbash-release.XXXXXXXXXX)
previous=$release/previous
mkdir "$release/new"
cp -R --no-preserve=ownership game/. "$release/new/"
if [[ -n $(find "$release/new" ! -type d ! -type f -print -quit) ]]; then
    echo "Unexpected file type in release." >&2
    exit 1
fi
chmod -R u+rwX,go+rX,go-w "$release/new"
chmod 755 "$release/new/"{CardBash.x86_64,start-server.sh}
test -s "$release/new/CardBash.pck"
test -s "$release/new/data_CardBase_linuxbsd_x86_64/CardBase.dll"

rollback() {
    echo "Update failed. Restoring the previous installation." >&2
    if [[ -d "$previous" ]]; then
        systemctl stop "$service"
        if [[ -d "$live" ]]; then mv "$live" "$release/failed"; fi
        mv "$previous" "$live"
    fi
    systemctl start "$service"
    echo "Check sudo journalctl -u $service -n 30" >&2
}

trap rollback EXIT
systemctl stop "$service"
mv "$live" "$previous"
mv "$release/new" "$live"
systemctl start "$service"
for attempt in {1..15}; do
    sleep 1
    pid=$(systemctl show -p MainPID --value "$service")
    if [[ "$pid" =~ ^[1-9][0-9]*$ ]] && ss -H -lunp | grep -F "pid=$pid," >/dev/null; then
        sleep 2
        if systemctl is-active --quiet "$service" && [[ $(systemctl show -p MainPID --value "$service") == "$pid" ]]; then
            trap - EXIT
            echo "Cardbash is listening. Previous installation saved in $previous"
            exit 0
        fi
    fi
done
echo "Cardbash did not start listening on UDP." >&2
exit 1
