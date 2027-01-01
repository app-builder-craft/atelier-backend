#!/usr/bin/env bash
# Éprouve les deux contrôles des PR sur des cas connus, avec le texte exact des workflows.
set -euo pipefail
cd "$(dirname "$0")/.."
racine=$PWD travail=$(mktemp -d) echecs=0
trap 'rm -rf "$travail"' EXIT
script() { ruby -ryaml -e 'puts YAML.load_file(ARGV[0])["jobs"][ARGV[1]]["steps"].map { |e| e["run"] }.compact.last' "$1" "$2"; }
script .github/workflows/garde.yml garde > "$travail/garde.sh"
script commun/.github/workflows/garde.yml garde > "$travail/service.sh"
script .github/workflows/verify.yml portee > "$travail/portee.sh"
script .github/workflows/verify.yml verify > "$travail/verify.sh"
juger() { # libellé, attendu, obtenu
  if [ "$2" = "$3" ]; then echo "OK  $1"; else echo "KO  $1 : attendu « $2 », obtenu « $3 »"; echecs=1; fi
}

# garde.yml : la liste des fichiers vient de GitHub, remplacée ici par une réponse connue.
gh() { case "$*" in *files*) cat "$travail/pr.json" ;; *trees*) cat "$travail/arbre-gh.json" ;; *--jq*) echo "${TETE_LUE:-c}" ;; esac; }
export -f gh; export travail
SERVICE=.; export SERVICE
garde() { # libellé, attendu, fichiers séparés par des espaces, [mode d'un fichier], [ligne retirée d'ATTENTES]
  jq -n --arg f "$3" --arg r "${5:-}" --arg statut "${STATUT:-modified}" '[$f | split(" ")[] | {filename: ., status: $statut, patch: (if test("ATTENTES|attentes/") then $r else "" end)}]' > "$travail/pr.json"
  # Par défaut, chaque fichier de la PR existe dans son arbre.
  jq --arg m "${4:-100644}" --arg retire "${RETIRE:-aucun}" '{truncated: false, tree: [.[] | select(.filename | contains("/\($retire)/") | not) | {path: .filename, mode: $m}]}' "$travail/pr.json" > "$travail/arbre-gh.json"
  local n; n=$(jq length "$travail/pr.json")
  (cd "$travail" && DEPOT=a/b NUMERO=1 NOMBRE=${NOMBRE:-$n} SOURCE=a/b TETE=c bash "${SCRIPT_GARDE:-garde.sh}" > garde.log 2>&1) && obtenu=accepte || obtenu=refuse
  juger "garde · $1" "$2" "$obtenu"
}
S=exemples/studio
garde 'un service seul' accepte "$S/go/api.go profils/go.md"
garde 'les attentes et leurs essais' accepte "$S/ATTENTES.md $S/essais/studio.spec.mjs"
garde 'les contrôles seuls' accepte ".github/workflows/verify.yml commun/essais/base-jetable.sh"
garde 'un service et une attente' refuse "$S/go/api.go $S/ATTENTES.md"
garde 'un service et le workflow' refuse "$S/go/api.go .github/workflows/verify.yml"
garde 'un service et la base jetable' refuse "$S/axum/src/main.rs commun/essais/base-jetable.sh"
garde 'un service et les données' refuse "$S/aspnet/banc $S/donnees.json"
garde 'un service nouveau et les essais' refuse "$S/rust/src/main.rs $S/essais/résumé.mjs"
garde 'une base et le studio qui en vient' accepte "bases/go/main.go $S/go/metier.go"
garde 'une base et les attentes' refuse "bases/go/main.go $S/ATTENTES.md"
garde 'un lien symbolique' refuse "$S/go/api.go" 120000
garde 'un sous-module' refuse 'commun' 160000
NOMBRE=4000 garde 'une liste incomplète' refuse "$S/go/api.go"
TETE_LUE=d garde 'une PR changée pendant le contrôle' refuse "$S/go/api.go"
RETIRE=go garde 'un service entièrement retiré avec sa déclaration' accepte "$S/go/api.go .github/workflows/verify.yml"
garde 'une attente retirée est annoncée' accepte "$S/ATTENTES.md" 100644 '-| R01 | nina | nord |'
juger 'garde · le nom de l’attente retirée' 1 "$(grep -c 'Attentes retirées.*R01' "$travail/garde.log" || true)"
garde 'une règle de page retirée est annoncée' accepte 'commun/attentes/PAGES.md' 100644 '-| PG17 | refus |'
juger 'garde · le nom de la règle de page retirée' 1 "$(grep -c 'Attentes retirées.*PG17' "$travail/garde.log" || true)"
jq -n '[{filename: "exemples/studio/essais/a\n::warning::faux\tb.mjs"}, {filename: "exemples/studio/go/a"}]' > "$travail/pr.json"
jq -n '{truncated: false, tree: [{path: "exemples/studio/go/a", mode: "100644"}]}' > "$travail/arbre-gh.json"
(cd "$travail" && DEPOT=a/b NUMERO=1 NOMBRE=2 SOURCE=a/b TETE=c bash "${SCRIPT_GARDE:-garde.sh}" > garde.log 2>&1) && obtenu=accepte || obtenu=refuse
juger 'garde · un nom de fichier piégé reste une seule annonce' 'refuse 0' "$obtenu $(grep -c '^::warning::faux' "$travail/garde.log" || true)"
garde 'une base et les attentes d’une pile' refuse "bases/go/main.go bases/go/attentes/donnees.json"
garde 'une base et les outils d’une pile' refuse "bases/go/main.go bases/go/.github/actions/outils/action.yml"
garde 'une base et son lanceur' refuse "bases/go/main.go bases/go/verifier"
garde 'base · documentation et lanceur' accepte "bases/go/README.md bases/go/verifier"
garde 'studio · code et lanceur' refuse "$S/go/main.go $S/go/verifier"
garde 'studio · code et documentation de la pile' accepte "$S/go/main.go $S/go/README.md"
garde 'studio · code et documentation des contrôles' refuse "$S/go/main.go $S/README.md"
SCRIPT_GARDE=service.sh
garde 'livré · code et lanceur' refuse 'main.go verifier'
garde 'livré · guide et règles' accepte 'AGENTS.md attentes/ATTENTES.md'
garde 'livré · documentation et lanceur' accepte 'README.md verifier'
garde 'livré · Markdown imbriqué et lanceur' refuse 'dossier/notice.md verifier'
garde 'livré · code seul' accepte 'main.go banc README.md'
garde 'livré · attentes et essais seuls' accepte 'attentes/ATTENTES.md essais/metier.spec.mjs'
garde 'livré · code et attentes' refuse 'main.go attentes/ATTENTES.md'
garde 'livré · code et essais' refuse 'main.go essais/metier.spec.mjs'
garde 'livré · code et workflow' refuse 'main.go .github/workflows/verify.yml'
C=attentes/en-service/android-100.json
STATUT=added garde 'livré · enregistrer une version' accepte "$C"
garde 'livré · réécrire une version' refuse "$C"
STATUT=removed garde 'livré · retirer une version dans sa propre PR' accepte "$C"
juger 'garde · livré · décision de retrait signalée' 1 "$(grep -c 'Retrait de contrats mobiles à décider' "$travail/garde.log" || true)"
STATUT=removed garde 'livré · mêler retrait et service' refuse "$C main.go"
SERVICE=projet/backend garde 'imbriqué · mêler instantané et service' refuse "projet/backend/$C projet/backend/main.go"
SERVICE=projet/backend STATUT=added garde 'imbriqué · ajouter un instantané' accepte "projet/backend/$C"
SERVICE=projet/backend STATUT=removed garde 'imbriqué · mêler retrait et réglage' refuse "projet/backend/$C .github/workflows/verify.yml"
SERVICE=projet/backend garde 'imbriqué · une modification du web seule' accepte 'web/main.ts'
garde 'livré · lien' refuse 'main.go' 120000
garde 'livré · sous-module' refuse 'module' 160000
NOMBRE=4000 garde 'livré · liste incomplète' refuse 'main.go'
TETE_LUE=d garde 'livré · tête changée' refuse 'main.go'
garde 'livré · attente retirée' accepte 'attentes/ATTENTES.md' 100644 '-  | R01 |'
juger 'garde · livré · attente retirée annoncée' 1 "$(grep -c 'Attentes retirées.*R01' "$travail/garde.log" || true)"
garde 'livré · règle à venir retirée' accepte 'attentes/ATTENTES.md' 100644 '-| CP01 **à venir** | A |'
juger 'garde · livré · règle à venir retirée annoncée' 1 "$(grep -c 'Attentes retirées.*CP01' "$travail/garde.log" || true)"
jq -n '[{filename:"main.go", previous_filename:"essais/ancien.mjs"}]' > "$travail/pr.json"
jq -n '{truncated:false, tree:[]}' > "$travail/arbre-gh.json"
(cd "$travail" && DEPOT=a/b NUMERO=1 NOMBRE=1 SOURCE=a/b TETE=c bash service.sh > garde.log 2>&1) && obtenu=accepte || obtenu=refuse
juger 'garde · livré · ancien chemin d’un renommage' refuse "$obtenu"
unset SCRIPT_GARDE
unset -f gh

# verify.yml : un vrai dépôt, un vrai commit de fusion à deux parents.
depot=$travail/depot; mkdir -p "$depot"; cd "$depot"; git init -q -b main
git config user.name essai; git config user.email essai@example.test
mkdir -p $S/essais $S/axum $S/go .github; touch $S/essais/a $S/axum/a $S/go/a $S/ATTENTES.md $S/BANC.md $S/donnees.json .github/a AGENTS.md
git add -A; git commit -qm base
portee() { # libellé, attendu, fichiers changés
  git checkout -q -B pr main; for f in $3; do mkdir -p "$(dirname "$f")"; echo x >> "$f"; done; git add -A; git commit -qm pr
  git checkout -q --detach main; git merge -q --no-ff -m fusion pr
  GITHUB_OUTPUT=$travail/sortie; export GITHUB_OUTPUT; : > "$GITHUB_OUTPUT"
  bash "$travail/portee.sh" > /dev/null 2>&1 && obtenu=$(tr '\n' ' ' < "$GITHUB_OUTPUT") || obtenu='refus '
  juger "portée · $1" "$2 " "$obtenu"
}
portee 'Go seul' 'piles=["go"]' "$S/go/a"
portee 'documentation seule' 'piles=[]' 'AGENTS.md profils/go.md'
portee 'attentes' 'piles=["go","axum"]' "$S/ATTENTES.md"
portee 'règles des pages seules' 'piles=["go","axum"]' 'commun/attentes/PAGES.md'
portee 'essais, nom accentué' 'piles=["go","axum"]' "$S/essais/résumé.mjs"
portee 'contrôles' 'piles=["go","axum"]' '.github/a'
portee 'service déclaré ajouté' 'piles=["aspnet"]' "$S/aspnet/a"
portee 'Rust seul' 'piles=["axum"]' "$S/axum/src/main.rs"
portee 'base de Go seule' 'piles=["go"]' 'bases/go/main.go'
portee 'base non déclarée' refus 'bases/inconnu/a'
portee 'service non déclaré' 'refus' "$S/inconnu/a"
git checkout -q -B pr main; git rm -rq $S/go; git commit -qm pr; git checkout -q --detach main; git merge -q --no-ff -m fusion pr; : > "$GITHUB_OUTPUT"
bash "$travail/portee.sh" > /dev/null 2>&1 && obtenu=accepte || obtenu=refus
juger 'portée · service déclaré disparu' refus "$obtenu"
cd "$racine"

verdict() { # libellé, attendu, résultats des services
  RESULTATS=$3 bash "$travail/verify.sh" > /dev/null 2>&1 && obtenu=vert || obtenu=rouge
  juger "verdict · $1" "$2" "$obtenu"
}
p='"portee":{"result":"success","outputs":{"piles":"[\"go\"]"}}'
verdict 'un service sans résultat' rouge "{$p}"
verdict 'le service concerné est vert' vert "{$p,\"services\":{\"result\":\"success\"}}"
verdict 'le service concerné est rouge' rouge "{$p,\"services\":{\"result\":\"failure\"}}"
verdict 'le service concerné est sauté' rouge "{$p,\"services\":{\"result\":\"skipped\"}}"
verdict 'le calcul a échoué' rouge '{"portee":{"result":"failure","outputs":{}},"services":{"result":"skipped"}}'
verdict 'un service hors portée est sauté' vert '{"portee":{"result":"success","outputs":{"piles":"[]"}},"services":{"result":"skipped"}}'
# Un nouveau service ordinaire reste sans kit. L’option livre un seul fichier de schéma.
./creer.sh go "$travail/base" >/dev/null
./creer.sh go "$travail/divkit" --divkit >/dev/null
test ! -e "$travail/base/essais/divkit"
test "$(find "$travail/divkit/essais/divkit" -name '*.json' | wc -l | tr -d ' ')" = 1
test -s "$travail/divkit/essais/divkit/schema.json"
exit $echecs
