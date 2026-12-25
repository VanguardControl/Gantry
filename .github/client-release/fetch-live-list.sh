#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
# Downloads the client list that players get into the file $1, from the address the launcher uses.
# Or another live file: $2 is where it is, such as launcher-info/rings.json.
# Exits with 3 if there is none, and with 1 if we can't tell.
set -euo pipefail

url="https://github.com/VanguardControl/Gantry/releases/download/${2:-client-list/manifest.json}"
status="$(curl --silent --show-error --location --retry 5 --retry-all-errors --output "$1" --write-out '%{http_code}' "$url")" || {
  # Not curl's own number: its 3 would read as "there is none".
  echo "::error::The live list could not be downloaded"
  exit 1
}

case "$status" in
  200) echo "Downloaded the live list" ;;
  404) rm -f "$1"; echo "There is no live list"; exit 3 ;;
  *) echo "::error::GitHub answered $status for the live list"; exit 1 ;;
esac
