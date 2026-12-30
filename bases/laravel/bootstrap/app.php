<?php

use App\Http\Middleware\CorpsBorne;
use App\Http\Probleme;
use App\Providers\AppServiceProvider;
use Illuminate\Auth\Middleware\Authorize;
use Illuminate\Contracts\Cache\LockTimeoutException;
use Illuminate\Foundation\Application;
use Illuminate\Foundation\Configuration\Exceptions;
use Illuminate\Foundation\Configuration\Middleware;
use Illuminate\Foundation\Http\Middleware\ConvertEmptyStringsToNull;
use Illuminate\Foundation\Http\Middleware\TrimStrings;
use Illuminate\Http\Middleware\ValidatePostSize;
use Symfony\Component\HttpFoundation\Request;
use Symfony\Component\HttpKernel\Exception\TooManyRequestsHttpException;

Request::setAllowedHttpMethodOverride([]);

return Application::configure(basePath: dirname(__DIR__))
    ->withProviders([AppServiceProvider::class])
    ->withRouting(api: __DIR__.'/../routes/api.php', commands: __DIR__.'/../routes/console.php', apiPrefix: '')
    ->withMiddleware(function (Middleware $middleware): void {
        $middleware->redirectGuestsTo(fn () => null);
        $middleware->remove([ValidatePostSize::class, TrimStrings::class, ConvertEmptyStringsToNull::class]);
        $middleware->api(prepend: 'auth:sanctum', append: [CorpsBorne::class, ConvertEmptyStringsToNull::class]);
        $middleware->appendToPriorityList(Authorize::class, CorpsBorne::class);
        $middleware->appendToPriorityList(CorpsBorne::class, ConvertEmptyStringsToNull::class);
    })
    ->withExceptions(function (Exceptions $exceptions): void {
        $exceptions->shouldRenderJsonWhen(fn () => true);
        $exceptions->map(LockTimeoutException::class, fn (LockTimeoutException $e) => new TooManyRequestsHttpException(1, previous: $e));
        $exceptions->render(Probleme::rendre(...));
    })->create();
