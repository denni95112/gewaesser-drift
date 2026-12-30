#!/bin/bash
# Takes over the core of the flight time program, so that both calculate the same: kern-uebernehmen.sh <its repository>
set -euo pipefail
FROM=$(cd "$1" && pwd)
cd "$(dirname "$0")/../src/FlightTime.Core"
rm -f ./*.cs
cp "$FROM"/src/FlightTime.Core/*.cs .
{ echo "Unverändert übernommen aus drohnen-flugzeit-kalkulation, Stand $(git -C "$FROM" describe --tags --always)"; sha256sum ./*.cs | sed 's#\./##'; } > HERKUNFT.txt
cat HERKUNFT.txt
