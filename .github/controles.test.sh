#!/usr/bin/env bash
# Éprouve les deux contrôles des PR sur des cas connus, avec le texte exact des workflows.
set -euo pipefail
cd "$(dirname "$0")/.."
racine=$PWD travail=$(mktemp -d) echecs=0
trap 'rm -rf "$travail"' EXIT
script() { ruby -ryaml -e 'puts YAML.load_file(ARGV[0])["jobs"][ARGV[1]]["steps"].map { |e| e["run"] }.compact.last' ".github/workflows/$1.yml" "$2"; }
script garde garde > "$travail/garde.sh"
script verify portee > "$travail/portee.sh"
script verify verify > "$travail/verify.sh"
juger() { # libellé, attendu, obtenu
  if [ "$2" = "$3" ]; then echo "OK  $1"; else echo "KO  $1 : attendu « $2 », obtenu « $3 »"; echecs=1; fi
}

# garde.yml : la liste des fichiers vient de GitHub, remplacée ici par une réponse connue.
gh() { case "$*" in *files*) cat "$travail/pr.json" ;; *trees*) cat "$travail/arbre-gh.json" ;; *--jq*) echo "${TETE_LUE:-c}" ;; esac; }
export -f gh; export travail
garde() { # libellé, attendu, fichiers séparés par des espaces, [mode d'un fichier], [ligne retirée d'ATTENTES]
  jq -n --arg f "$3" --arg r "${5:-}" '[$f | split(" ")[] | {filename: ., patch: (if . == "exemples/studio/ATTENTES.md" then $r else "" end)}]' > "$travail/pr.json"
  # Par défaut, chaque fichier de la PR existe dans son arbre.
  jq --arg m "${4:-100644}" --arg retire "${RETIRE:-aucun}" '{truncated: false, tree: [.[] | select(.filename | contains("/\($retire)/") | not) | {path: .filename, mode: $m}]}' "$travail/pr.json" > "$travail/arbre-gh.json"
  local n; n=$(jq length "$travail/pr.json")
  (cd "$travail" && DEPOT=a/b NUMERO=1 NOMBRE=${NOMBRE:-$n} SOURCE=a/b TETE=c bash garde.sh > garde.log 2>&1) && obtenu=accepte || obtenu=refuse
  juger "garde · $1" "$2" "$obtenu"
}
S=exemples/studio
garde 'un service seul' accepte "$S/go/api.go profils/go.md"
garde 'les attentes et leurs essais' accepte "$S/ATTENTES.md $S/essais/studio.spec.mjs"
garde 'les contrôles seuls' accepte ".github/workflows/verify.yml $S/base-jetable.sh"
garde 'un service et une attente' refuse "$S/go/api.go $S/ATTENTES.md"
garde 'un service et le workflow' refuse "$S/go/api.go .github/workflows/verify.yml"
garde 'un service et la base jetable' refuse "$S/laravel/routes/api.php $S/base-jetable.sh"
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
jq -n '[{filename: "exemples/studio/essais/a\n::warning::faux\tb.mjs"}, {filename: "exemples/studio/go/a"}]' > "$travail/pr.json"
jq -n '{truncated: false, tree: [{path: "exemples/studio/go/a", mode: "100644"}]}' > "$travail/arbre-gh.json"
(cd "$travail" && DEPOT=a/b NUMERO=1 NOMBRE=2 SOURCE=a/b TETE=c bash garde.sh > garde.log 2>&1) && obtenu=accepte || obtenu=refuse
juger 'garde · un nom de fichier piégé reste une seule annonce' 'refuse 0' "$obtenu $(grep -c '^::warning::faux' "$travail/garde.log" || true)"
unset -f gh

# verify.yml : un vrai dépôt, un vrai commit de fusion à deux parents.
depot=$travail/depot; mkdir -p "$depot"; cd "$depot"; git init -q -b main
git config user.name essai; git config user.email essai@example.test
mkdir -p $S/essais $S/laravel $S/go .github; touch $S/essais/a $S/laravel/a $S/go/a $S/ATTENTES.md $S/BANC.md $S/donnees.json .github/a AGENTS.md
git add -A; git commit -qm base
portee() { # libellé, attendu, fichiers changés
  git checkout -q -B pr main; for f in $3; do mkdir -p "$(dirname "$f")"; echo x >> "$f"; done; git add -A; git commit -qm pr
  git checkout -q --detach main; git merge -q --no-ff -m fusion pr
  GITHUB_OUTPUT=$travail/sortie; export GITHUB_OUTPUT; : > "$GITHUB_OUTPUT"
  bash "$travail/portee.sh" > /dev/null 2>&1 && obtenu=$(tr '\n' ' ' < "$GITHUB_OUTPUT") || obtenu='refus '
  juger "portée · $1" "$2 " "$obtenu"
}
portee 'Go seul' 'laravel=non go=oui aspnet=non axum=non' "$S/go/a"
portee 'documentation seule' 'laravel=non go=non aspnet=non axum=non' 'AGENTS.md profils/go.md'
portee 'attentes' 'laravel=oui go=oui aspnet=non axum=non' "$S/ATTENTES.md"
portee 'essais, nom accentué' 'laravel=oui go=oui aspnet=non axum=non' "$S/essais/résumé.mjs"
portee 'contrôles' 'laravel=oui go=oui aspnet=non axum=non' '.github/a'
portee 'service déclaré ajouté' 'laravel=non go=non aspnet=oui axum=non' "$S/aspnet/a"
portee 'Rust ajouté' 'laravel=non go=non aspnet=non axum=oui' "$S/axum/src/main.rs"
portee 'base de Go seule' 'laravel=non go=oui aspnet=non axum=non' 'bases/go/main.go'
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
p='"portee":{"result":"success","outputs":{"laravel":"non","go":"oui"}}'
verdict 'un service sans résultat' rouge "{$p,\"go\":{\"result\":\"success\"}}"
verdict 'le service concerné est vert' vert "{$p,\"laravel\":{\"result\":\"skipped\"},\"go\":{\"result\":\"success\"}}"
verdict 'le service concerné est rouge' rouge "{$p,\"laravel\":{\"result\":\"skipped\"},\"go\":{\"result\":\"failure\"}}"
verdict 'le service concerné est sauté' rouge "{$p,\"laravel\":{\"result\":\"skipped\"},\"go\":{\"result\":\"skipped\"}}"
verdict 'le calcul a échoué' rouge '{"portee":{"result":"failure","outputs":{}},"go":{"result":"skipped"}}'
exit $echecs
