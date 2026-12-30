<?php

namespace App\Http;

use Illuminate\Auth\AuthenticationException;
use Illuminate\Http\JsonResponse;
use Illuminate\Validation\ValidationException;
use Symfony\Component\HttpKernel\Exception\HttpExceptionInterface;
use Throwable;

class Probleme
{
    public const MEDIA = 'application/problem+json';

    private const MOTIFS = [
        400 => ['invalide', 'Demande invalide'],
        401 => ['identification', 'Identification requise'],
        403 => ['interdit', 'Action interdite'],
        404 => ['introuvable', 'Ressource introuvable'],
        413 => ['invalide', 'Demande trop volumineuse'],
        422 => ['invalide', 'Demande invalide'],
        429 => ['trop-de-tentatives', 'Trop de tentatives'],
        500 => ['erreur-interne', 'Erreur interne'],
    ];

    public static function type(string $motif): string
    {
        return config('service.prefixe_refus', 'urn:service:').$motif;
    }

    /** @return list<string> */
    public static function types(): array
    {
        return array_values(array_unique(array_map(self::type(...), [
            ...array_column(self::MOTIFS, 0),
            ...array_keys(config('service.refus', [])),
        ])));
    }

    public static function rendre(Throwable $exception): JsonResponse
    {
        $status = match (true) {
            $exception instanceof AuthenticationException => 401,
            $exception instanceof ValidationException => 422,
            $exception instanceof HttpExceptionInterface => $exception->getStatusCode(),
            default => 500,
        };
        [$motif, $titre] = self::MOTIFS[$status] ?? self::MOTIFS[500];
        $refus = config('service.refus', []);
        foreach ([$motif, $exception->getMessage()] as $cle) {
            if (($refus[$cle][0] ?? null) === $status) {
                [$motif, $titre] = [$cle, $refus[$cle][1]];
                break;
            }
        }
        $headers = $exception instanceof HttpExceptionInterface ? $exception->getHeaders() : [];

        return response()->json(
            ['type' => self::type($motif), 'title' => $titre, 'status' => $status],
            $status,
            [...$headers, ...($status === 401 ? ['WWW-Authenticate' => 'Bearer'] : []), 'Content-Type' => self::MEDIA],
        );
    }
}
