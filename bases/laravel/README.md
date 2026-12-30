# Partir de la base Laravel

Copie le dossier dans un projet neuf. Depuis le dépôt de l’atelier, à la révision choisie, utilise `git archive REV:bases/laravel | tar -xf - -C "$cible"` avec un dossier cible déjà créé. Installe PHP 8.5 avec `pdo_pgsql`, Composer et PostgreSQL 16. Lance `composer install`.

Pour lancer le service, copie `.env.example` vers `.env`, renseigne PostgreSQL, puis exécute `php artisan key:generate`, `php artisan migrate` et `php artisan serve`. Le service expose `POST /sessions` et `DELETE /sessions`. Il faut créer les comptes du service avec un mot de passe produit par `Hash::make()`. La session fournit le client, l’identité et le profil courants.

## Écrire le métier

1. Renseigne `config/service.php` avec `nom`, `serveurs` (libellé vers URL), `description` et `prefixe_refus` (séparateur final compris). Dans `refus`, associe chaque motif métier à `[statut, titre]` et lève-le avec `abort(statut, 'motif')`. Le motif `introuvable` garde le même corps pour une cible absente ou hors client. Pour reprendre un contrat existant, `schema_bearer` conserve le nom de son composant Bearer.
2. Écris les migrations dans `database/migrations`, les modèles et les contrôleurs dans `app`. Inscris les routes dans `routes/metier.php`. Chaque route exige une session. Déclare une route publique avec `->withoutMiddleware('auth:sanctum')`.
3. Déclare les droits avec `Gate::define` dans un fournisseur ajouté à `bootstrap/providers.php`. Utilise `->can('action')` sur la route. Dans `service.menu`, chaque entrée a `titre`, `chemin`, `actions` (noms des mêmes droits) et éventuellement `droit` pour filtrer l’entrée elle-même.
4. Pour un objet JSON, utilise un Form Request qui étend `CorpsFerme` et déclare ses champs dans `rules()`. Filtre les cibles par le client de la session et énumère les champs renvoyés. Décris les refus particuliers dans le contrôleur avec `#[Response(statut, 'description', Probleme::MEDIA)]` de Scramble.
5. Prépare les données fictives dans la fonction de `database/preparer.php`. Le banc reconstruit d’abord la base jetable et restitue le résultat JSON de cette fonction, qui reçoit les options Artisan. Déclare les éventuels drapeaux dans `service.options_preparation`. Dans `service.preuves`, déclare `tables` et `lectures` si tes essais doivent observer les écritures.

## Contrôler

Mets la base PostgreSQL jetable du banc dans `PGHOST`, `PGPORT`, `PGUSER`, `PGDATABASE`. Utilise `./banc demarrer --session 3600`, `./banc preparer` et enfin `./banc arreter`. Les deux ports se règlent avec `BANC_PORT_A` et `BANC_PORT_B`.

Pour `composer verify`, exporte `DB_HOST="$PGHOST" DB_PORT="$PGPORT" DB_USERNAME="$PGUSER" DB_DATABASE=service_tests` et crée cette seconde base jetable. Après un changement voulu, migre-la et lance `php artisan scramble:export --fail-on-unknown --path=contrat.json`, puis relis l’écart. Le contrôle écrit son export dans `storage/framework` et le compare à la publication.

Si une écriture attend un verrou, relis après l’attente le droit (`Gate::forUser($user->refresh())->authorize('action')`), l’heure et l’état qui décident.

Garde le démarrage HTTP, la garde, la borne de 8 Mio, les sessions, le rendu des refus, le banc et la commande de contrôle dans le socle. Éprouve le métier avec de nouveaux essais, dont au moins un refus de droit et une lecture des effets en base.
