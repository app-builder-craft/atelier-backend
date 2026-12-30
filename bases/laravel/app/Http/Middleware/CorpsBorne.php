<?php

namespace App\Http\Middleware;

use Closure;
use Illuminate\Http\Request;
use Symfony\Component\HttpFoundation\Response;

class CorpsBorne
{
    private const MAX_OCTETS = 8 * 1024 * 1024;

    public function handle(Request $request, Closure $next): Response
    {
        abort_if((int) $request->header('Content-Length') > self::MAX_OCTETS, 413);

        $flux = $request->getContent(true);
        abort_if(strlen(stream_get_contents($flux, self::MAX_OCTETS + 1)) > self::MAX_OCTETS, 413);

        return $next($request);
    }
}
