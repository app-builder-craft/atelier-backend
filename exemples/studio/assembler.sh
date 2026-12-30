#!/usr/bin/env bash
# assembler.sh <pile> <dossier neuf> : crée le studio complet dans un dossier à part.
# La base de la pile d'abord (bases/<pile>), les fichiers métier du studio par-dessus.
# Tant qu'une pile n'a pas de base, son studio est encore complet et il est copié tel quel.
set -euo pipefail
pile=${1:?pile} cible=${2:?dossier neuf}
racine=$(cd "$(dirname "$0")/../.." && pwd)
[[ $pile =~ ^[a-z][a-z0-9-]*$ && -d $racine/exemples/studio/$pile ]] || { echo "Pile inconnue : $pile" >&2; exit 1; }
[[ ! -e $cible ]] || { echo "Le dossier existe déjà : $cible" >&2; exit 1; }
# Seulement ce que Git suit : ni dépendances installées, ni fichier de travail oublié.
copier() { (cd "$racine/$1" && git ls-files -z | tar --null -T - -cf -) | tar -xf - -C "$2"; }
mkdir -p "$cible/$pile"
[[ ! -d $racine/bases/$pile ]] || copier "bases/$pile" "$cible/$pile"
copier "exemples/studio/$pile" "$cible/$pile"
copier exemples/studio/essais "$(mkdir -p "$cible/essais" && echo "$cible/essais")"
for commun in ATTENTES.md BANC.md contrat-prevu.yaml donnees.json base-jetable.sh; do cp -p "$racine/exemples/studio/$commun" "$cible/"; done
