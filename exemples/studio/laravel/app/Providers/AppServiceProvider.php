<?php

namespace App\Providers;

use App\Models\PersonalAccessToken;
use Dedoc\Scramble\Scramble;
use Dedoc\Scramble\SecurityDocumentation\MiddlewareAuthSecurityStrategy;
use Dedoc\Scramble\Support\Generator\SecurityScheme;
use Illuminate\Http\Resources\Json\JsonResource;
use Illuminate\Routing\Route;
use Illuminate\Support\ServiceProvider;
use Laravel\Sanctum\Sanctum;

class AppServiceProvider extends ServiceProvider
{
    public function register(): void
    {
        if (class_exists(Scramble::class)) {
            Scramble::ignoreDefaultRoutes();
            config([
                'scramble.security_strategy' => [MiddlewareAuthSecurityStrategy::class, [
                    'scheme' => SecurityScheme::http('bearer')->as('JetonStudio')
                        ->setDescription('Jeton individuel obtenu par entrer.'),
                ]],
                'scramble.servers' => ['Démo' => 'https://studio-lucioles.example'],
                'scramble.info.version' => '0.1.0',
                'scramble.info.description' => 'Créneaux de 30 minutes, affichés en UTC. Les corps de requête sont fermés.',
            ]);
            Scramble::routes(fn (Route $route): bool => in_array('api', $route->middleware(), true));
            Scramble::configure()->withDocumentTransformers(StudioOpenApi::documenter(...));
        }
    }

    public function boot(): void
    {
        JsonResource::withoutWrapping();
        Sanctum::usePersonalAccessTokenModel(PersonalAccessToken::class);
    }
}
