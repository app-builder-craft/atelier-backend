# Studio des lucioles

Installer PHP 8.5 avec `pdo_pgsql`, Composer et PostgreSQL 16, puis lancer `composer install` ici.

Sur une base PostgreSQL **jetable**, définir `PGHOST`, `PGPORT`, `PGUSER` et `PGDATABASE` avant de lancer le banc.

```sh
./banc demarrer --session 3600
./banc preparer
curl -i -H 'Accept: application/json' http://127.0.0.1:8110/creneaux
./banc arreter
```

La sonde retourne 401. Les identifiants fictifs sont dans [donnees.json](../donnees.json). Le banc écoute sur 8110 et 8111 par défaut, configurables avec `BANC_PORT_A` et `BANC_PORT_B`.

Pour les contrôles, créer une seconde base jetable nommée `studio_tests`. Les tests PHPUnit la reconstruisent.

```sh
export DB_HOST="$PGHOST" DB_PORT="$PGPORT" DB_USERNAME="$PGUSER"
vendor/bin/pint --test
vendor/bin/phpstan analyse --memory-limit=512M
vendor/bin/phpunit
composer audit
DB_CONNECTION=pgsql DB_DATABASE="$PGDATABASE" php artisan scramble:export --fail-on-unknown --path=contrat.json
```

Pour lancer Laravel hors du banc, copier `.env.example` vers `.env`, renseigner PostgreSQL puis exécuter `php artisan key:generate`, `php artisan migrate` et `php artisan serve`.
