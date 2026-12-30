#!/usr/bin/env bash
set -euo pipefail
[[ $# == 2 ]] || { echo "Usage : assembler.sh <pile> <dossier neuf>" >&2; exit 1; }
racine=$(cd -- "$(dirname -- "$0")/../.." && pwd)
"$racine/creer.sh" "$1" "$2"
revision=$(git -C "$racine" rev-parse HEAD)
studio="$revision:exemples/studio"
git -C "$racine" archive "$studio/$1" | tar -xf - -C "$2"
git -C "$racine" archive --prefix=essais/ "$studio/essais" | tar -xf - -C "$2"
git -C "$racine" archive --prefix=attentes/ "$studio" ATTENTES.md contrat-prevu.yaml donnees.json | tar -xf - -C "$2"
