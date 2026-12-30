#!/usr/bin/env bash
set -euo pipefail
[[ $# == 2 ]] || { echo "Usage : creer.sh <pile> <dossier neuf>" >&2; exit 1; }
pile=$1 cible=$2
racine=$(cd -- "$(dirname -- "$0")" && pwd)
revision=$(git -C "$racine" rev-parse HEAD)
[[ $pile =~ ^[a-z][a-z0-9-]*$ ]] && git -C "$racine" cat-file -e "$revision:bases/$pile/verifier" 2>/dev/null ||
    { echo "Pile inconnue : $pile" >&2; exit 1; }
mkdir -- "$cible"
for dossier in "bases/$pile" commun; do
    git -C "$racine" archive "$revision:$dossier" | tar -xf - -C "$cible"
done
git -C "$racine" show "$revision:profils/$pile.md" > "$cible/PROFIL.md"
printf '\n---\n\nPile : `%s`. Révision de l’atelier : `%s`.\n' "$pile" "$revision" >> "$cible/README.md"
git init -q -b main -- "$cible"
