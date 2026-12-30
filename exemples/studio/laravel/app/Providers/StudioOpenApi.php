<?php

namespace App\Providers;

use Dedoc\Scramble\Support\Generator\Header;
use Dedoc\Scramble\Support\Generator\OpenApi;
use Dedoc\Scramble\Support\Generator\Operation;
use Dedoc\Scramble\Support\Generator\Reference;
use Dedoc\Scramble\Support\Generator\RequestBodyObject;
use Dedoc\Scramble\Support\Generator\Response;
use Dedoc\Scramble\Support\Generator\Schema;
use Dedoc\Scramble\Support\Generator\Types\ArrayType;
use Dedoc\Scramble\Support\Generator\Types\IntegerType;
use Dedoc\Scramble\Support\Generator\Types\ObjectType;
use Dedoc\Scramble\Support\Generator\Types\StringType;
use Dedoc\Scramble\Support\Generator\Types\Type;

class StudioOpenApi
{
    private const REFUS = [
        401 => 'Identification requise.',
        403 => 'Droit actuel de réserver absent.',
        404 => 'Créneau absent ou hors client.',
        409 => 'Début atteint ou créneau futur réservé par autrui.',
        413 => 'Corps trop volumineux.',
        422 => 'Corps absent, illisible ou non conforme.',
        429 => 'Limite de connexion atteinte pour cet identifiant.',
        500 => 'Erreur interne. Les écritures de réservation et de trace sont annulées.',
    ];

    public static function documenter(OpenApi $api): void
    {
        $probleme = (new ObjectType)
            ->addProperty('type', (new StringType)->enum([
                'urn:studio:identification', 'urn:studio:interdit', 'urn:studio:introuvable',
                'urn:studio:occupe', 'urn:studio:commence', 'urn:studio:invalide',
                'urn:studio:trop-de-tentatives', 'urn:studio:erreur-interne',
            ]))
            ->addProperty('title', new StringType)
            ->addProperty('status', new IntegerType)
            ->setRequired(['type', 'title', 'status']);
        $schema = $api->components->addSchema('Probleme', Schema::fromType($probleme));

        foreach ($api->paths as $path) {
            foreach ($path->operations as $operation) {
                self::completerOperation($operation, $schema);
            }
        }

        // Ces composants décrivent le rendu par défaut, remplacé dans bootstrap/app.php.
        foreach (['ValidationException', 'AuthenticationException', 'ModelNotFoundException', 'AuthorizationException'] as $nom) {
            $api->components->removeResponse($nom);
        }
    }

    private static function completerOperation(Operation $operation, Reference $probleme): void
    {
        $corps = $operation->requestBodyObject;
        if ($corps instanceof RequestBodyObject && isset($corps->content['application/json'])) {
            $schema = $corps->content['application/json'];
            self::fermer($schema instanceof Schema ? $schema->type : $schema);
        }

        $operation->responses = array_values(array_filter($operation->responses ?? [], function (Response|Reference $resultat): bool {
            $reponse = $resultat instanceof Reference ? $resultat->resolve() : $resultat;
            if ((int) $reponse->code >= 400) {
                return false;
            }

            $schema = $reponse->content['application/json'] ?? null;
            if ($schema !== null) {
                self::fermer($schema instanceof Schema ? $schema->type : $schema);
            }
            if ($reponse->description === '' || $reponse->code === 200) {
                $reponse->setDescription('Demande traitée.');
            }

            return true;
        }));

        $statuts = match ($operation->operationId) {
            'entrer' => [401, 413, 422, 429],
            'reserver' => [401, 403, 404, 409, 413, 422, 500],
            default => [401],
        };

        foreach ($statuts as $statut) {
            $reponse = Response::make($statut)->setDescription(self::REFUS[$statut])
                ->setContent('application/problem+json', $probleme);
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

    private static function fermer(Type $type): void
    {
        if ($type instanceof Reference) {
            self::fermer($type->resolve()->type);
        } elseif ($type instanceof ArrayType) {
            self::fermer($type->items);
            foreach ($type->prefixItems as $item) {
                self::fermer($item);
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
            foreach ($type->properties as $nom => $champ) {
                if ($champ instanceof StringType && $nom === 'debut') {
                    $champ->format('date-time')->nullable(false);
                }
                if ($champ instanceof StringType && in_array($nom, ['creneau', 'identifiant', 'jeton'], true)) {
                    $champ->setMin(1);
                }
                if ($champ !== null) {
                    self::fermer($champ);
                }
            }
        }
    }
}
