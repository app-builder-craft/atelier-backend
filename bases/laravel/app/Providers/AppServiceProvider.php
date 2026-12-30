<?php

namespace App\Providers;

use App\Models\PersonalAccessToken;
use Dedoc\Scramble\Scramble;
use Illuminate\Http\Resources\Json\JsonResource;
use Illuminate\Routing\Route;
use Illuminate\Support\ServiceProvider;
use Laravel\Sanctum\Sanctum;

class AppServiceProvider extends ServiceProvider
{
    public function register(): void
    {
        config(['app.name' => config('service.nom', config('app.name'))]);
        if (class_exists(Scramble::class)) {
            Scramble::ignoreDefaultRoutes();
            config([
                'scramble.servers' => config('service.serveurs', ['Local' => config('app.url')]),
                'scramble.info.version' => '0.1.0',
                'scramble.info.description' => config('service.description', 'Les corps de requête sont fermés.'),
            ]);
            Scramble::routes(fn (Route $route): bool => in_array('api', $route->middleware(), true));
            Scramble::configure()
                ->withOperationTransformers(ContratOpenApi::operation(...))
                ->withDocumentTransformers(ContratOpenApi::documenter(...));
        }
    }

    public function boot(): void
    {
        JsonResource::withoutWrapping();
        Sanctum::usePersonalAccessTokenModel(PersonalAccessToken::class);
    }
}
