<?php

use Illuminate\Auth\AuthenticationException;
use Illuminate\Foundation\Application;
use Illuminate\Foundation\Configuration\Exceptions;
use Illuminate\Foundation\Configuration\Middleware;
use Illuminate\Foundation\Http\FormRequest;
use Illuminate\Http\JsonResponse;
use Illuminate\Validation\ValidationException;
use Symfony\Component\HttpFoundation\Request;
use Symfony\Component\HttpKernel\Exception\HttpExceptionInterface;

FormRequest::failOnUnknownFields();
Request::setAllowedHttpMethodOverride([]);

return Application::configure(basePath: dirname(__DIR__))
    ->withRouting(api: __DIR__.'/../routes/api.php', commands: __DIR__.'/../routes/console.php', apiPrefix: '')
    ->withMiddleware(function (Middleware $middleware): void {
        $middleware->redirectGuestsTo(fn () => null);
        $middleware->trimStrings(except: ['identifiant', 'mot_de_passe', 'creneau']);
    })
    ->withExceptions(function (Exceptions $exceptions): void {
        $exceptions->shouldRenderJsonWhen(fn () => true);

        $exceptions->render(function (Throwable $exception): JsonResponse {
            $status = match (true) {
                $exception instanceof AuthenticationException => 401,
                $exception instanceof ValidationException => 422,
                $exception instanceof HttpExceptionInterface => $exception->getStatusCode(),
                default => 500,
            };
            [$type, $title] = match ($status) {
                400, 422 => ['invalide', 'Demande invalide'],
                401 => ['identification', 'Identification requise'],
                403 => ['interdit', 'Action interdite'],
                404 => ['introuvable', 'Créneau introuvable'],
                409 => $exception->getMessage() === 'commence'
                    ? ['commence', 'Créneau commencé'] : ['occupe', 'Créneau occupé'],
                429 => ['trop-de-tentatives', 'Trop de tentatives'],
                default => ['erreur-interne', 'Erreur interne'],
            };
            $headers = $exception instanceof HttpExceptionInterface ? $exception->getHeaders() : [];

            return response()->json(
                ['type' => 'urn:studio:'.$type, 'title' => $title, 'status' => $status],
                $status,
                [...$headers, ...($status === 401 ? ['WWW-Authenticate' => 'Bearer'] : []),
                    'Content-Type' => 'application/problem+json'],
            );
        });
    })->create();
