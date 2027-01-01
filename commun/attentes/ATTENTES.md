# Attentes du service

Chaque ligne repart des deux comptes fictifs de `donnees.json`, A et B dans cet ordre.
E(A) désigne le JSON `{identifiant, mot_de_passe}` du compte A. Une session valide peut être présentée par Bearer à `DELETE /sessions`.
Les refus suivent le contrat prévu, ne divulguent aucun secret et laissent les tables métier intactes.

## Opérations publiques

- `POST /sessions` (C01)

## Opérations ouvertes à toute session

- `DELETE /sessions` (D01)
- `GET /sessions` (I01)
- `GET /sessions/signal` (I02)

## Exemples

| ID | Acteur et état initial | Appel et réponse attendue | Effet en base |
|---|---|---|---|
| C01 | A, sans session | `POST /sessions E(A)` → 200, identité de A et nouveau jeton utilisable | Une session pour A |
| C04 | A, déjà connecté | `POST /sessions E(A)` → 200, jeton distinct, premier jeton encore utilisable | Une deuxième session pour A |
| C05 | A, mauvais mot de passe | `POST /sessions` → 401 | Aucune session |
| C06 | Identifiant inconnu | `POST /sessions` → même 401 que C05 | Aucune session |
| C08 | A, sans session | `POST /sessions E(A)` avec un champ `profil` → 422 | Aucune session |
| C10 | A, sans session | `POST /sessions {"identifiant":` → 400 ou 422 | Aucune session |
| C11 | A, sans session | Cinq `POST /sessions` avec le mauvais mot de passe en moins d'une minute → cinq 401 | Seuls les échecs sont comptés |
| C12 | A, après C11 | `POST /sessions E(A)` → 429 avec `Retry-After` | Aucune session |
| C13 | B sans session, A connecté puis limité comme en C12 | `POST /sessions E(B)` → 200 et `DELETE /sessions` avec les deux jetons → 204 chacun, pendant la limite | Une session pour B, puis révocation des jetons présentés |
| C14 | A après C12 et son `Retry-After` | `POST /sessions E(A)` → 200 | Une session pour A |
| C15 | Identifiant inconnu | Six `POST /sessions` en moins d'une minute → cinq 401 puis 429 | Seuls les échecs sont comptés |
| C17 | A, sans session | `POST /sessions E(A)` avec un caractère nul dans l'identifiant → 401 ou 422 | Aucune session |
| C18 | A, sans session | `POST /sessions E(A)` avec un mot de passe de 32 Mio → 413 | Aucune session |
| C19 | A, sans session | `POST /sessions E(A)` avec un espace ajouté à la fin du bon mot de passe → 401 | Aucune session |
| D01 | A avec deux sessions et B avec une session | `DELETE /sessions` avec le premier jeton de A → 204, toutes les opérations fermées avec ce jeton → 401, les deux autres jetons → 204 chacun | Chaque appel réussi révoque uniquement le jeton présenté |
| A02 | Anonyme avec un jeton inventé | `DELETE /sessions` → 401 | Aucune révocation |
| A03 | A avec une session à durée courte | Toutes les opérations fermées après expiration → 401 | Aucune révocation |
| A07 | Anonyme | Toutes les opérations protégées du contrat publié → 401. Chaque opération stable du contrat prévu est publiée. L'accès publié de chaque opération est celui du contrat prévu, et les listes ci-dessus correspondent au contrat prévu, brouillons compris. | Aucune écriture métier |
| A11 | A avec un jeton valide | `DELETE /sessions` sous le schéma `Basic` → 401, sous `Bearer` → 204 | Seul l'appel sous Bearer révoque le jeton |
| I01 <!-- contrat: GET /sessions --> | A connecté, même projection | `GET /sessions` avec Bearer → 200, réponse de connexion sans jeton, `ETag`, `Cache-Control: private, no-store`. Même appel avec `If-None-Match` correspondant → 304 vide et mêmes en-têtes. | Aucune écriture |
| I02 <!-- contrat: GET /sessions/signal --> | A avec deux sessions et deux flux ouverts | `GET /sessions/signal` → 200 SSE, première trame `relis` vide. `DELETE /sessions` avec le premier jeton → 204. Premier flux → `relis` puis fin. `GET /sessions` conditionnel → 401 pour le premier jeton, 200 pour le second. | Seul le premier jeton est révoqué |
| I03 <!-- contrat: GET /sessions/signal --> | A avec quatre flux simultanés sur une instance | Cinquième `GET /sessions/signal` avec son autre jeton → 429 avec `Retry-After: 5`. | Aucune écriture |
| I04 <!-- contrat: GET /sessions/signal --> | A avec une session valide | Garder `GET /sessions/signal` ouvert. Après la première trame `relis`, recevoir un commentaire SSE à 15 s. | Aucune écriture |

## Langue du service

Choisir les langues au briefing. Les déclarer dans `langues.json`, avec `fr` en premier. Ajouter les textes de l’application dans `textes.json`. Chaque clé est le texte français et chaque valeur associe les autres langues à leur traduction.

| ID | Acteur | État initial | Appel exact | Réponse et effet |
|---|---|---|---|---|
| LG01 **à venir** | anonyme | base livrée | `GET /sessions` sans langue, puis `en` et `fr` | 401 historique pour les deux premiers. Pour `fr`, en-têtes de langue et même refus. Aucune écriture. |
