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
for fichier in langues.json textes-studio.json; do
    if git -C "$racine" cat-file -e "$studio/$fichier" 2>/dev/null; then
        git -C "$racine" show "$studio/$fichier" > "$2/$fichier"
    fi
done
# Les opérations de session du studio suivent le contrat prévu de sa base.
plan_base="$revision:bases/$1/attentes/contrat-prevu.yaml"
plan_studio="$2/attentes/contrat-prevu.yaml"
git -C "$racine" show "$plan_base" | awk '
  /# début relecture$/ { bloc = "relecture"; next }
  /# début signal$/ { bloc = "signal"; next }
  /# fin (relecture|signal)$/ { bloc = ""; next }
  NR == FNR {
    if (bloc != "") {
      sub("#/components/responses/Probleme", "#/components/responses/ProblemeInstantane")
      texte[bloc] = texte[bloc] $0 "\n"
    }
    next
  }
  /# relecture de la base$/ { printf "%s", texte["relecture"]; next }
  /# signal de la base$/ { printf "%s", texte["signal"]; next }
  { print }
' - "$plan_studio" > "$plan_studio.tmp"
mv "$plan_studio.tmp" "$plan_studio"
if git -C "$racine" cat-file -e "$studio/pages.json" 2>/dev/null; then
    mkdir -p "$2/pages"
    git -C "$racine" show "$studio/pages.json" > "$2/pages/candidat.json"
    git -C "$racine" show "$studio/pages-politique.json" > "$2/pages/politique.json"
fi
# Une publication propre à une pile peut illustrer le contrat facultatif des images.
if [[ -f "$2/pages/avec-images.json" ]]; then
    for fichier in candidat politique; do
        jq --slurpfile formes "$2/pages/avec-images.json" --arg fichier "$fichier" \
            '. + ($formes[0] | map_values(.[$fichier]))' "$2/pages/$fichier.json" > "$2/pages/$fichier.tmp"
        mv "$2/pages/$fichier.tmp" "$2/pages/$fichier.json"
    done
    awk -v images="$2/essais/contrat-images.yaml" '
        { print }
        /^paths:$/ { while ((getline ligne < images) > 0) print ligne; close(images) }
    ' "$plan_studio" > "$plan_studio.tmp"
    mv "$plan_studio.tmp" "$plan_studio"
fi
