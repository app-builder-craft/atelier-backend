<?php

namespace App\Providers;

use App\Http\Probleme;
use Dedoc\Scramble\Support\Generator\Header;
use Dedoc\Scramble\Support\Generator\OpenApi;
use Dedoc\Scramble\Support\Generator\Operation;
use Dedoc\Scramble\Support\Generator\Parameter;
use Dedoc\Scramble\Support\Generator\Reference;
use Dedoc\Scramble\Support\Generator\Response;
use Dedoc\Scramble\Support\Generator\Schema;
use Dedoc\Scramble\Support\Generator\SecurityRequirement;
use Dedoc\Scramble\Support\Generator\SecurityScheme;
use Dedoc\Scramble\Support\Generator\Types\ArrayType;
use Dedoc\Scramble\Support\Generator\Types\IntegerType;
use Dedoc\Scramble\Support\Generator\Types\ObjectType;
use Dedoc\Scramble\Support\Generator\Types\StringType;
use Dedoc\Scramble\Support\Generator\Types\Type;
use Dedoc\Scramble\Support\RouteInfo;
use Illuminate\Auth\Middleware\Authenticate;
use Illuminate\Auth\Middleware\Authorize;
use Illuminate\Contracts\Http\Kernel;
use Illuminate\Routing\Router;

class ContratOpenApi
{
    public static function operation(Operation $operation, RouteInfo $route): void
    {
        app(Kernel::class); // Initialise les groupes et alias du noyau HTTP dans Artisan.
        $middlewares = app(Router::class)->gatherRouteMiddleware($route->route);
        $protegee = in_array(Authenticate::class.':sanctum', $middlewares, true);
        $prefixe = Authorize::class.':';
        $droits = [];
        foreach ($middlewares as $middleware) {
            if (! is_string($middleware) || ! str_starts_with($middleware, $prefixe)) {
                continue;
            }
            [$action] = explode(',', substr($middleware, strlen($prefixe)), 2);
            $nom = $action;
            foreach (config('service.menu', []) as $entree) {
                if (in_array($action, $entree['actions'], true)) {
                    $nom = $entree['chemin'].'#'.$action;
                    break;
                }
            }
            $droits[] = $nom;
        }

        if (! $protegee) {
            $operation->security = [];
        } elseif ($droits !== []) {
            $operation->security = [new SecurityRequirement(['Jeton' => array_values(array_unique($droits))])];
        }
        $operation->setAttribute('session', $protegee);
        $operation->setAttribute('droit', $droits !== []);
        if ($route->route->getName() === 'relireSession') {
            $operation->setExtensionProperty('session-refresh', ['pollIntervalSeconds' => 5]);
            $operation->addParameters([Parameter::make('If-None-Match', 'header')
                ->setSchema(Schema::fromType(new StringType))]);
        }
    }

    public static function documenter(OpenApi $api): void
    {
        $api->secure(SecurityScheme::http('bearer')->as('Jeton')
            ->setDescription('Jeton individuel obtenu par entrer.'));

        $schema = $api->components->addSchema('Probleme', Schema::fromType((new ObjectType)
            ->addProperty('type', (new StringType)->enum(Probleme::types()))
            ->addProperty('title', new StringType)
            ->addProperty('status', new IntegerType)
            ->setRequired(['type', 'title', 'status'])));

        foreach ($api->paths as $path) {
            foreach ($path->operations as $operation) {
                self::completerOperation($operation, $schema);
            }
        }

        foreach (['ValidationException', 'AuthenticationException', 'ModelNotFoundException', 'AuthorizationException'] as $nom) {
            $api->components->removeResponse($nom);
        }
    }

    private static function completerOperation(Operation $operation, Reference $probleme): void
    {
        $refus = [];
        if ($operation->getAttribute('session')) {
            $refus[401] = 'Identification requise.';
        }
        if ($operation->getAttribute('droit')) {
            $refus[403] = 'Action interdite.';
        }
        if ($corps = $operation->requestBodyObject?->content['application/json'] ?? null) {
            self::fermer($corps instanceof Schema ? $corps->type : $corps);
            $refus[413] = 'Corps trop volumineux.';
            $refus[422] = 'Corps absent, illisible ou non conforme.';
        }

        $succes = [];
        foreach ($operation->responses ?? [] as $resultat) {
            $reponse = $resultat instanceof Reference ? $resultat->resolve() : $resultat;
            if ((int) $reponse->code >= 400) {
                if (isset($reponse->content[Probleme::MEDIA])) {
                    $refus[(int) $reponse->code] = $reponse->description;
                }

                continue;
            }
            if ($schema = $reponse->content['application/json'] ?? null) {
                self::fermer($schema instanceof Schema ? $schema->type : $schema, $operation->operationId === 'entrer');
            }
            if ($reponse->description === '' || $reponse->code === 200) {
                $reponse->setDescription('Demande traitée.');
            }
            if ($operation->operationId === 'relireSession' && in_array((int) $reponse->code, [200, 304], true)) {
                if ((int) $reponse->code === 304) {
                    $reponse->content = [];
                }
                foreach (['ETag', 'Cache-Control'] as $nom) {
                    $reponse->addHeader($nom, new Header(required: true, schema: Schema::fromType(new StringType)));
                }
            }
            $succes[] = $resultat;
        }

        $operation->responses = $succes;
        ksort($refus);
        foreach ($refus as $statut => $description) {
            $reponse = Response::make($statut)->setDescription($description)->setContent(Probleme::MEDIA, $probleme);
            if ($statut === 401) {
                $reponse->addHeader('WWW-Authenticate', new Header(required: true,
                    schema: Schema::fromType((new StringType)->const('Bearer'))));
            }
            if ($statut === 429) {
                $reponse->addHeader('Retry-After', new Header(required: true,
                    schema: Schema::fromType(new IntegerType)));
            }
            $operation->addResponse($reponse);
        }
    }

    private static function fermer(Type $type, bool $session = false): void
    {
        if ($type instanceof Reference) {
            self::fermer($type->resolve()->type, $session);
        } elseif ($type instanceof ArrayType) {
            self::fermer($type->items, $session);
            foreach ($type->prefixItems as $item) {
                self::fermer($item, $session);
            }
        } elseif ($type instanceof ObjectType) {
            $type->additionalProperties(new class('boolean') extends Type
            {
                public function serializeAs31(): bool
                {
                    return false;
                }

                public function serializeAs32(): bool
                {
                    return false;
                }
            });
            foreach (array_filter($type->properties) as $nom => $champ) {
                if ($session && $champ instanceof StringType && in_array($nom, ['jeton', 'identifiant'], true)) {
                    $champ->setMin(1);
                }
                self::fermer($champ, $session);
            }
        }
    }
}
