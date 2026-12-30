# Construire un service

Enregistre d’abord le dépôt livré tel quel avec `git add . && git commit -m 'chore: enregistrer la base livrée'`.

## Écrire ses attentes

La demande tient en une phrase du propriétaire. Ajoute une ligne par exemple dans `attentes/ATTENTES.md`. Donne un identifiant stable, l’acteur, son client, l’état initial, l’appel exact, la réponse et l’effet en base. Écris autant de cas interdits que permis, avec au moins un refus pour une personne connectée sans le droit de chaque action. Nomme chaque opération publique et son exemple dans la section prévue.

Le propriétaire relit une page, `attentes/A-RELIRE.md`, sans mot technique : ce que chacun peut faire, ce qui est toujours refusé, qui connaît quoi, et ce que **personne** ne pourra faire depuis l’application. Montre-lui chaque choix fait à sa place qui change son usage, avec ta recommandation.

Fais relire et geler les attentes et le contrat prévu avant d’écrire le métier. Celui qui écrit les essais ne lit pas le service. Celui qui écrit le service ne lit pas les essais. Corrige une attente ambiguë dans une PR séparée du service.

Pour un ajout, ouvre trois PR.

1. **Les règles.** Écris `**à venir**` dans la ligne de chaque nouvel exemple, et `x-stability-level: draft` sous la nouvelle opération du contrat prévu. Écris et joue l’essai dès cette PR. Seul son échec fonctionnel est toléré. GitHub Actions signale le nombre de règles à venir.
2. **Le service.** Le bilan dit quelles règles à venir sont déjà tenues.
3. **L'exigence.** Retire ces marques : les règles bloquent désormais toute PR.

## Règles du service

- **Fermé par défaut, et dit pour chaque opération.** Toute opération exige une session. Le contrat prévu dit laquelle exige en plus un droit : `security: [{ Jeton: ['/page#action'] }]`, sous le nom que l’écran lit dans le menu. Si l’action apparaît sur deux pages, publie la première dans l’ordre du menu. Une opération publique, ou ouverte à toute personne connectée, est nommée dans les attentes avec son exemple. Un droit oublié dans le code ou une route en trop fait donc échouer A07. Pour chaque opération avec droit, prouve un succès et un refus 403 avec une session valide. Le code du refus est `interdit`.
- **Trois questions distinctes, dans cet ordre.** Qui est-ce (401) ? A-t-il le droit de cette action (403) ? Cette cible est-elle à son client (404, comme si elle n'existait pas) ? Voir une liste ne donne pas le droit d'agir dessus.
- **La personne et le client viennent de la session**, jamais de la demande : ni du corps, ni de l'adresse, ni d'un en-tête. Un relais ou une passerelle placés devant peuvent filtrer des en-têtes ; le service reste sûr sans eux. Filtre aussi les listes. Relis le droit à chaque appel : une session ouverte ne garde pas un droit retiré.
- **Corps fermé.** Un champ inconnu est refusé (422), à tous les niveaux.
- **Réponse explicite.** Énumère les champs de sortie. Ne renvoie jamais un enregistrement entier.
- **Refus au standard RFC 9457** (`application/problem+json`), avec un `type` stable que l'écran peut traduire. Aucun détail interne : requête SQL, chemin de fichier, trace.
- **La base garantit l'unicité**, pas un contrôle fait avant l'écriture. Écritures liées dans une seule transaction. Lis l'heure, l'état et le droit qui décident **après** avoir obtenu le verrou.
- **Une reprise après réponse perdue** retrouve le premier résultat, sans seconde écriture. `PUT` et `DELETE` se rejouent par nature (RFC 9110). Réserve une clé de reprise aux créations qu’aucune contrainte unique ne protège.
- **La connexion est limitée**, les sessions expirent et se révoquent.
- **Seul son titulaire choisit et connaît un mot de passe.** Celui qui crée un compte, ou répond à un oubli, reçoit une seule fois un code imprévisible, à usage unique et de courte durée, à remettre à la personne. Elle choisit alors son mot de passe, 15 caractères au moins sans règle de composition (NIST SP 800-63B). Elle peut le changer en donnant l’actuel. Tout remplacement ferme ses autres sessions.
- Menu, chemins et actions permises viennent du service. Cacher une action à l'écran ne protège rien : c'est le service qui refuse.

## Preuves

- Les essais du contrat appellent le vrai serveur par HTTP, avec la vraie base. Les essais internes de la pile les complètent, ils ne les remplacent pas.
- Une écriture refusée se prouve en relisant la base, pas avec le seul statut.
- Deux appels lancés ensemble ne prouvent pas la concurrence. Montre qu'ils se chevauchaient au moment critique, par exemple que les deux attendaient, l'un derrière l'autre ou derrière le même verrou.
- Un serveur qui ne démarre pas n'est jamais une faute détectée ni un refus réussi.
- Toutes les attentes gelées sont jouées, une fois chacune, sans reprise ni omission.

## Contrôler

Exporte l’OpenAPI depuis le code et corrige les écarts à la source. Éprouve le service sur une base PostgreSQL jetable, dans cet ordre.

1. `./verifier`
2. `oasdiff breaking --fail-on ERR attentes/contrat-prevu.yaml contrat.json`
3. `cd essais && bun install --frozen-lockfile --ignore-scripts && bun run test`

Le contrat exporté décrit la forme des réponses et fait foi pour l’écran.

## Fautes surprises avant la remise

Un agent neuf, qui n’a lu ni les attentes ni les essais, choisit une vingtaine de fautes plausibles en lisant le service. Il les pose une par une, joue les contrôles et retire chaque faute avant la suivante. Toute faute grave qui passe ajoute une attente. Un pourcentage ne bloque jamais la remise.

## Remise

Révision, versions, commandes, attentes jouées et réussies, écarts du contrat, durée totale, et ce qui n'est pas prouvé. Écris « non vérifié » quand c'est le cas.
