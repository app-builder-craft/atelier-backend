# Profil Laravel

## Documentation installée

Lis `php --version`, `composer show` et `composer.lock`. Prends la branche de documentation correspondant à la majeure installée, puis vérifie l’API au tag exact ou dans `vendor/`. Lis aussi `php artisan help <commande>`. [Requêtes Laravel 13 en Markdown](https://raw.githubusercontent.com/laravel/docs/refs/heads/13.x/requests.md), [source Laravel v13.50.0](https://raw.githubusercontent.com/laravel/framework/v13.50.0/src/Illuminate/Http/Request.php), [Sanctum v4.5.0](https://raw.githubusercontent.com/laravel/sanctum/v4.5.0/src/Guard.php), [Scramble v0.13.55](https://raw.githubusercontent.com/dedoc/scramble/v0.13.55/README.md).

Garde `CorpsBorne` (8 Mio) sur le JSON. Pour la seule route du fichier, utilise `withoutMiddleware(CorpsBorne::class)` et valide la taille du fichier sur cette route. Le point d’entrée transmet `$_FILES` à `Request`. Règle `upload_max_filesize` et `post_max_size` côté PHP pour admettre cette taille et l’enveloppe multipart. [Laravel](https://raw.githubusercontent.com/laravel/docs/refs/heads/13.x/middleware.md#excluding-middleware) · [PHP](https://www.php.net/manual/en/ini.core.php#ini.post-max-size)

Pour un service, pars du README de la base. Ce qui suit dit comment elle a été créée, et ce qui trompe.

Crée d'abord le projet, puis lis les aides que Laravel Boost y installe (`AGENTS.md` et ses compétences). Retire Boost et ce qui ne sert pas avant la remise.

## Versions disponibles

Depuis la racine du service, lance cette consultation en dehors de `./verifier`.

```sh
composer outdated --direct || printf '%s\n' 'Consultation des versions indisponible.' >&2
```

Pour inclure les dépendances indirectes, retire `--direct`. [Documentation](https://getcomposer.org/doc/03-cli.md#outdated)

## Créer

Versions vérifiées le 30 décembre 2026. Relis les dernières versions stables avant de les reprendre.

```bash
composer create-project -n --prefer-dist --no-install --no-scripts laravel/laravel laravel 13.11.0
cd laravel
composer require -n --no-update laravel/framework:13.50.0 laravel/sanctum:4.5.0
composer require -n --dev --no-update phpunit/phpunit:13.5.7 laravel/pint:1.33.0 \
  phpstan/phpstan:2.4.1 larastan/larastan:3.16.0 dedoc/scramble:0.13.55 laravel/boost:2.11.2
composer update -n --prefer-dist
APP_KEY="$(php artisan key:generate --show --no-ansi -n)"; export APP_KEY
php artisan install:api --without-migration-prompt -n
printf '%s\n' '{"agents":["codex"],"cloud":false,"nightwatch":false}' > boost.json
APP_ENV=local php artisan boost:install --guidelines --skills -n
```

## Ce que Laravel fait déjà

| Besoin | Mécanisme natif |
|---|---|
| Créer le projet | `composer create-project laravel/laravel`, puis `php artisan install:api` |
| Session Bearer | Sanctum, middleware `auth:sanctum` |
| Droit par action | Policy et `can` ; `denyAsNotFound()` pour la cible d'un autre client |
| Saisie validée | Form Request `CorpsFerme` de la base |
| Forme des refus | `withExceptions()` dans `bootstrap/app.php` |
| Sortie explicite | API Resource |
| Écritures liées | `DB::transaction` et contrainte unique dans la migration |
| Connexion limitée | `RateLimiter` et middleware `throttle` |
| OpenAPI | Scramble, `php artisan scramble:export --fail-on-unknown` |
| Contrôles | Pint, Larastan, PHPUnit, `composer audit`. Larastan refuse les formes dépassées grâce à [l’extension de PHPStan](https://github.com/phpstan/phpstan-deprecation-rules). |

## Ce qui trompe

- Une route du groupe `api` est **publique** tant que `auth:sanctum` n'y est pas. `install:api` ajoute le préfixe `/api`.
- Des routes arrivent seules : `sanctum/csrf-cookie`, fichiers locaux, documentation de Scramble. Lis `php artisan route:list -vv` et éteins-les.
- Sans en-tête `Accept`, un inconnu reçoit une erreur 500 : Laravel cherche la page `login`. Règle `redirectGuestsTo(fn () => null)` et `shouldRenderJsonWhen`.
- Sanctum : les jetons **n'expirent pas** par défaut (`expiration`, en minutes, ou `expiresAt` à la création), chaque lecture écrit `last_used_at` si on le laisse faire, et la garde `web` passe avant le Bearer. Pour un service en Bearer seul, `'guard' => []`.
- Une session valide ne vaut pas un droit : sans Policy appelée, tout connecté peut agir.
- `authorize()` d'un Form Request passe avant la validation. Garde cet ordre : le refus de droit ne dépend pas de la saisie.
- `failOnUnknownFields()` laisse passer `_token`, `_method` et tout champ `*_confirmation`, et un Form Request mélange le corps et l'adresse. La base valide le JSON seul et vérifie les clés imbriquées avec les règles développées par Laravel.
- Le format de date par défaut perd les fractions de seconde. Écris-le quand un début ou une échéance compte.
- Une relation chargée part dans la réponse d'un modèle sérialisé.
- Le groupe API applique `ConvertEmptyStringsToNull`. La base désactive `TrimStrings` pour conserver les espaces saisis.
- `php artisan test` appelle l'application **sans serveur** et vise SQLite en mémoire par défaut. Vise PostgreSQL.
- PHP écrit ses propres avertissements dans la réponse, avec un statut 200, si `display_errors` est allumé : une demande trop grosse semble alors réussir. Éteins `display_errors` et `display_startup_errors`, comme dans `php.ini-production`.
- `APP_DEBUG=true` montre le SQL et les chemins dans les erreurs JSON. Prouve les refus avec `APP_DEBUG=false`.
- Dans PostgreSQL, une erreur d'unicité rend la transaction inutilisable. Relis **après** l'avoir annulée.
- Scramble ne documente la protection que si `security_strategy` est réglé, a besoin de la base migrée, et **ne devine pas** les refus que tu mets en forme toi-même ni ceux d'une transaction. Déclare-les, puis prouve la description : chaque réponse réelle est comparée au contrat exporté.
- Scramble décrit un tableau écrit en dur comme une suite figée (`prefixItems`, `const`), que l'écran ne sait pas lire. Déclare sa forme juste au-dessus : `/** @var list<array{titre: string, chemin: string}> */`.
- Larastan demande souvent plus de mémoire : `--memory-limit=512M`.

Pour une dépréciation consentie, place `@phpstan-ignore` avec l’identifiant exact et la raison entre parenthèses à l’appel. [PHPStan](https://phpstan.org/user-guide/ignoring-errors)

La relecture conditionnelle toutes les cinq secondes suffit sur PHP-FPM, où chaque flux SSE occuperait un processus pendant toute la requête. Pour un signal instantané, Laravel propose [Reverb](https://laravel.com/docs/13.x/reverb), à exploiter dans un processus distinct avec des abonnements privés.
