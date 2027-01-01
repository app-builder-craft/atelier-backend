#!/usr/bin/env bash
set -euo pipefail
[[ $# == 2 || ( $# == 3 && ${3-} == --divkit ) ]] ||
    { echo "Usage : creer.sh <pile> <dossier neuf> [--divkit]" >&2; exit 1; }
pile=$1 cible=$2
racine=$(cd -- "$(dirname -- "$0")" && pwd)
revision=$(git -C "$racine" rev-parse HEAD)
[[ $pile =~ ^[a-z][a-z0-9-]*$ ]] && git -C "$racine" cat-file -e "$revision:bases/$pile/verifier" 2>/dev/null ||
    { echo "Pile inconnue : $pile" >&2; exit 1; }
parent=$(cd -- "$(dirname -- "$cible")" && pwd -P)
cible="$parent/$(basename -- "$cible")"
mkdir -- "$cible"
trap 'rm -rf -- "$cible"' EXIT
trap 'exit 1' HUP INT TERM
for dossier in "bases/$pile" commun; do
    git -C "$racine" archive "$revision:$dossier" | tar -xf - -C "$cible"
done
if [[ ${3-} == --divkit ]]; then
    git -C "$racine" archive --prefix=essais/divkit/ "$revision:exemples/studio/essais/divkit" | tar -xf - -C "$cible"
fi
git -C "$racine" show "$revision:profils/$pile.md" > "$cible/PROFIL.md"
printf '\n---\n\nPile : `%s`. Révision de l’atelier : `%s`.\n' "$pile" "$revision" >> "$cible/README.md"
printf '%s\n' "$revision" > "$cible/.atelier-revision"
printf '%s\n' "$pile" > "$cible/.atelier-pile"
if [[ $(git -C "$parent" rev-parse --is-inside-work-tree 2>/dev/null) != true ]]; then
    git init -q -b main -- "$cible"
fi
trap - EXIT HUP INT TERM
