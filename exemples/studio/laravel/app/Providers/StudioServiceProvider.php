<?php

namespace App\Providers;

use App\Models\User;
use Dedoc\Scramble\Scramble;
use Dedoc\Scramble\Support\Generator\OpenApi;
use Dedoc\Scramble\Support\Generator\Reference;
use Dedoc\Scramble\Support\Generator\Response;
use Dedoc\Scramble\Support\Generator\Schema;
use Dedoc\Scramble\Support\Generator\Types\ArrayType;
use Dedoc\Scramble\Support\Generator\Types\ObjectType;
use Dedoc\Scramble\Support\Generator\Types\StringType;
use Illuminate\Support\Facades\Gate;
use Illuminate\Support\ServiceProvider;

class StudioServiceProvider extends ServiceProvider
{
    public function boot(): void
    {
        Gate::define('reserver', fn (User $user): bool => $user->profil === 'membre');

        if (class_exists(Scramble::class)) {
            Scramble::configure()->withDocumentTransformers(self::documenter(...));
        }
    }

    public static function documenter(OpenApi $api): void
    {
        foreach ($api->paths as $path) {
            foreach ($path->operations as $operation) {
                if (! in_array($operation->operationId, ['lister', 'reserver'], true)) {
                    continue;
                }
                foreach ($operation->responses ?? [] as $reponse) {
                    if ($reponse instanceof Response && $reponse->code === 200) {
                        self::referenceNonVide($reponse->content['application/json'] ?? null);
                    }
                }
            }
        }
    }

    private static function referenceNonVide(mixed $schema): void
    {
        if ($schema instanceof Schema && $schema->type instanceof ArrayType && $schema->type->items instanceof Reference) {
            $schema = $schema->type->items->resolve();
        }
        if ($schema instanceof Schema && $schema->type instanceof ObjectType
            && ($champ = $schema->type->properties['creneau'] ?? null) instanceof StringType) {
            $champ->setMin(1);
        }
    }
}
