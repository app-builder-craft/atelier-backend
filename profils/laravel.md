# Profil Laravel

Lis d'abord les aides de Laravel Boost installées dans le projet (`AGENTS.md` et ses compétences), puis `php artisan help <commande>`. En cas de doute, lis le code sous `vendor/`.

## Ce que Laravel fait déjà

| Besoin | Mécanisme natif |
|---|---|
| Créer le projet | `composer create-project laravel/laravel`, puis `php artisan install:api` |
| Session Bearer | Sanctum, middleware `auth:sanctum` |
| Droit par action | Policy et `can` ; `denyAsNotFound()` pour la cible d'un autre client |
| Saisie fermée | Form Request et `FormRequest::failOnUnknownFields()` |
| Forme des refus | `withExceptions()` dans `bootstrap/app.php` |
| Sortie explicite | API Resource |
| Écritures liées | `DB::transaction` et contrainte unique dans la migration |
| Connexion limitée | `RateLimiter` et middleware `throttle` |
| OpenAPI | Scramble, `php artisan scramble:export --fail-on-unknown` |
| Contrôles | Pint, Larastan, PHPUnit, `composer audit` |

## Ce qui trompe

- Une route du groupe `api` est **publique** tant que `auth:sanctum` n'y est pas.
- Sanctum : les jetons **n'expirent pas** par défaut (`expiration`), et la garde `web` passe avant le Bearer. Pour un service en Bearer seul, `'guard' => []`.
- Une session valide ne vaut pas un droit : sans Policy appelée, tout connecté peut agir.
- `authorize()` d'un Form Request passe avant la validation. Garde cet ordre : le refus de droit ne dépend pas de la saisie.
- Une relation chargée part dans la réponse d'un modèle sérialisé.
- `TrimStrings` retire les espaces autour des chaînes et `ConvertEmptyStringsToNull` change `""` en `null`. Seuls `password`, `current_password` et `password_confirmation` échappent au premier. Un mot de passe sous un autre nom se déclare avec `TrimStrings::except()`.
- `php artisan test` appelle l'application **sans serveur** et vise SQLite en mémoire par défaut. Vise PostgreSQL.
- `APP_DEBUG=true` montre le SQL et les chemins dans les erreurs JSON. Prouve les refus avec `APP_DEBUG=false`.
- Dans PostgreSQL, une erreur d'unicité rend la transaction inutilisable. Relis **après** l'avoir annulée.
- Scramble ne documente la protection que si `security_strategy` est réglé.
