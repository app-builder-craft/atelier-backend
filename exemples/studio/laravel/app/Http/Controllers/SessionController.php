<?php

namespace App\Http\Controllers;

use App\Http\Requests\EntrerRequest;
use App\Models\Reservation;
use App\Models\User;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;
use Illuminate\Http\Response;
use Illuminate\Support\Facades\Cache;
use Illuminate\Support\Facades\Hash;
use Illuminate\Support\Facades\RateLimiter;
use Laravel\Sanctum\PersonalAccessToken;

class SessionController extends Controller
{
    // Coût bcrypt identique à celui des comptes du studio.
    private const MOT_DE_PASSE_INCONNU = '$2y$12$d9Fr1qIsakgFXMQ7kY2hXuvL/82lsIL3OR.wC3A38Ahcqe6vRJX32';

    /** Ouvre une session personnelle et renvoie les actions actuellement permises. */
    public function store(EntrerRequest $request): JsonResponse
    {
        $identifiant = (string) $request->validated('identifiant');
        $motDePasse = (string) $request->validated('mot_de_passe');
        $cle = 'connexion:'.hash('sha256', $identifiant);

        $user = Cache::lock($cle.':verrou', 15)->block(5, function () use ($cle, $identifiant, $motDePasse): User {
            if (RateLimiter::tooManyAttempts($cle, 5)) {
                abort(429, headers: ['Retry-After' => (string) RateLimiter::availableIn($cle)]);
            }

            $user = str_contains($identifiant, "\0") ? null : User::where('identifiant', $identifiant)->first();
            $valide = Hash::check($motDePasse, $user->password ?? self::MOT_DE_PASSE_INCONNU);

            if (! $user || ! $valide || strlen($motDePasse) > 72 || str_contains($motDePasse, "\0")) {
                RateLimiter::increment($cle, 60);
                abort(401);
            }

            return $user;
        });

        $jeton = $user->createToken('studio', ['*'], now()->addSeconds((int) config('studio.duree_session')));

        return response()->json([
            'jeton' => (string) $jeton->plainTextToken,
            'personne' => ['identifiant' => (string) $user->identifiant],
            /** @var list<array{titre: string, chemin: string, actions: list<string>}> */
            'menu' => [[
                'titre' => 'Studio',
                'chemin' => '/studio',
                'actions' => $user->can('create', Reservation::class) ? ['reserver'] : [],
            ]],
            /** @var list<string> */
            'chemins' => ['/studio'],
        ]);
    }

    /** Révoque le jeton présenté. */
    public function destroy(Request $request): Response
    {
        /** @var User $user */
        $user = $request->user();
        /** @var PersonalAccessToken $jeton */
        $jeton = $user->currentAccessToken();
        $jeton->delete();

        return response()->noContent();
    }
}
