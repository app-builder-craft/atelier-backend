# Service Laravel

Installe PHP 8.5 avec `pdo_pgsql`, Composer et PostgreSQL 19, puis lance `composer install`.

Le banc reste sur PHP 8.5. Le serveur intégré de PHP 8.6 renvoie un 413 HTML
dès que le corps dépasse `post_max_size`. C18 exige la réponse
`application/problem+json` de Laravel pour le corps JSON trop grand.
[Serveur intégré de PHP 8.6.1](https://github.com/php/php-src/blob/php-8.6.1/sapi/cli/php_cli_server.c)

## Écrire le métier

Configure le nom, les serveurs, le préfixe des refus et le menu dans `config/service.php`. Chaque entrée de menu associe `titre`, `chemin`, `actions` et éventuellement le `droit` qui la filtre. Déclare les refus métier dans `service.refus` sous la forme `motif => [statut, titre]`. Les routes de `routes/metier.php` exigent une session. Sans droit déclaré, une opération est ouverte à **toute** session. L’écran lit le droit de `can(...)` sous la forme `chemin#action` si le menu porte l’action, ou `action` seule. Pour une route publique, retire explicitement `auth:sanctum` avec `withoutMiddleware`.

### Exemple complet : modifier une cible

Il change le profil d’un compte du même client. La table `users` est fournie par la base. Chaque morceau va dans son fichier : une classe ou un droit déclarés dans les routes disparaissent quand la production met les routes en cache.

`app/Http/Requests/ChangerProfilRequest.php`

```php
<?php

namespace App\Http\Requests;

class ChangerProfilRequest extends CorpsFerme
{
    /** @return array<string, list<string>> */
    public function rules(): array
    {
        return ['profil' => ['required', 'string', 'in:membre,lecteur']];
    }
}
```

`app/Http/Controllers/CompteController.php`

```php
<?php

namespace App\Http\Controllers;

use App\Http\Probleme;
use App\Http\Requests\ChangerProfilRequest;
use App\Models\User;
use Dedoc\Scramble\Attributes\Response;
use Illuminate\Support\Facades\DB;

class CompteController extends Controller
{
    /**
     * Change le profil d’un compte du même client.
     *
     * @return array{id: int, profil: string}
     */
    #[Response(404, 'Compte introuvable.', Probleme::MEDIA)]
    #[Response(409, 'Profil protégé.', Probleme::MEDIA)]
    public function update(ChangerProfilRequest $request, string $id): array
    {
        $id = filter_var($id, FILTER_VALIDATE_INT);
        abort_if($id === false, 404);
        /** @var User $acteur */
        $acteur = $request->user();

        return DB::transaction(function () use ($acteur, $request, $id): array {
            $cible = User::where('client', $acteur->client)->lockForUpdate()->findOrFail($id);
            abort_unless($acteur->relireAcces('changer-profil')->client === $cible->client, 404);
            abort_if($cible->profil === 'admin', 409, 'profil-protege');
            $cible->profil = (string) $request->validated('profil');
            $cible->save();

            return ['id' => $cible->id, 'profil' => $cible->profil];
        }, attempts: 3);
    }
}
```

`app/Providers/MetierServiceProvider.php`

```php
<?php

namespace App\Providers;

use App\Models\User;
use Illuminate\Support\Facades\Gate;
use Illuminate\Support\ServiceProvider;

class MetierServiceProvider extends ServiceProvider
{
    public function boot(): void
    {
        Gate::define('changer-profil', fn (User $user): bool => $user->profil === 'admin');
    }
}
```

`bootstrap/providers.php`

```php
<?php

use App\Providers\MetierServiceProvider;

return [MetierServiceProvider::class];
```

`routes/metier.php`

```php
<?php

use App\Http\Controllers\CompteController;
use Illuminate\Support\Facades\Route;

Route::patch('/comptes/{id}', [CompteController::class, 'update'])->whereNumber('id')->can('changer-profil');
```

`config/service.php`

```php
<?php

return [
    'refus' => ['profil-protege' => [409, 'Profil protégé']],
    'menu' => [
        ['titre' => 'Comptes', 'chemin' => '/comptes', 'actions' => ['changer-profil']],
    ],
];
```

Pour publier l’opération, décris les refus particuliers avec `#[Response(statut, 'description', Probleme::MEDIA)]` de Scramble. Place les données fictives dans `database/preparer.php`, dont la fonction reçoit les options de `banc preparer`, et les lectures utiles aux essais dans `service.preuves`.

## Mettre en ligne

- Installe les dépendances avec `composer install --no-dev --optimize-autoloader`.
- Copie `.env.example` en `.env`, règle `APP_ENV=production` et `APP_DEBUG=false`, puis génère `APP_KEY` avec `php artisan key:generate`.
- Renseigne PostgreSQL dans `DB_HOST`, `DB_PORT`, `DB_DATABASE`, `DB_USERNAME` et `DB_PASSWORD`.
- Applique les migrations avec `php artisan migrate --force`.
- Crée le premier compte de ton service dans `users` avec `identifiant`, `client`, `profil` et `password` produit par `Hash::make()`. Bcrypt lit 72 octets au plus : `Hash::make()` refuse au-delà. Annonce cette limite là où une personne choisit son mot de passe.
- Expose `public/` avec PHP-FPM sur une socket locale ou sur `127.0.0.1:9000`.
- Place un relais HTTPS devant le service, à l’adresse publique du nom de domaine, port 443.
- En HTTP/1.x, nginx 1.28 renvoie 400 pour deux lignes `Authorization`. Le lecteur HTTP/1.x d’Apache 2.4 les fusionne. [nginx](https://github.com/nginx/nginx/blob/release-1.28.0/src/http/ngx_http_request.c#L133-L135) [Refus nginx](https://github.com/nginx/nginx/blob/release-1.28.0/src/http/ngx_http_request.c#L1821-L1843) [Apache](https://github.com/apache/httpd/blob/2.4.x/server/protocol.c#L1241-L1247)
- Exclus du déploiement `banc`, `database/preparer.php` et `tests/`. Les comptes d’essai sont créés uniquement par le banc.
- La connexion passe par `POST /sessions` avec `identifiant` et `mot_de_passe`. `DELETE /sessions` révoque le jeton présenté.

## Contrôler

Renseigne `PGHOST`, `PGPORT`, `PGUSER`, `PGDATABASE` pour le banc. Lance `./banc demarrer --session 3600`, `./banc preparer` et `./banc arreter`. Les ports se règlent par `BANC_PORT_A` et `BANC_PORT_B`.

Pour `./verifier`, utilise une base jetable dont le nom finit par `_tests`. Après un changement voulu, migre-la et exporte avec `php artisan scramble:export --fail-on-unknown --path=contrat.json`.
