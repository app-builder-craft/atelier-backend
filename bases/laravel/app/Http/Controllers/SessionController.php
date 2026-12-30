<?php

namespace App\Http\Controllers;

use App\Http\Probleme;
use App\Http\Requests\EntrerRequest;
use App\Models\User;
use Dedoc\Scramble\Attributes\Response as Reponse;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;
use Illuminate\Http\Response;
use Illuminate\Support\Facades\Cache;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Hash;
use Illuminate\Support\Facades\RateLimiter;
use Laravel\Sanctum\PersonalAccessToken;

class SessionController extends Controller
{
    // Même coût Argon2id que pour les comptes neufs.
    private const MOT_DE_PASSE_INCONNU = '$argon2id$v=19$m=65536,t=4,p=1$yldwsUTzegSYQgcMj7vG5A$/jem5mFG7/sIfz0k63buMnjNvQtKeXgEL0hi52Shajw';

    /** Ouvre une session personnelle et renvoie les actions actuellement permises. */
    #[Reponse(401, 'Identification requise.', Probleme::MEDIA)]
    #[Reponse(429, 'Limite de connexion atteinte pour cet identifiant.', Probleme::MEDIA)]
    public function store(EntrerRequest $request): JsonResponse
    {
        $identifiant = (string) $request->validated('identifiant');
        $motDePasse = (string) $request->validated('mot_de_passe');
        $cle = 'connexion:'.hash('sha256', $identifiant);

        $user = Cache::lock($cle.':verrou', 15)->block(5, function () use ($cle, $identifiant, $motDePasse): User {
            if (RateLimiter::tooManyAttempts($cle, 5)) {
                // L’échéance du cache et celle du compteur sont arrondies séparément.
                abort(429, headers: ['Retry-After' => (string) (RateLimiter::availableIn($cle) + 1)]);
            }

            $user = User::where('identifiant', $identifiant)->first();
            DB::disconnect();
            $empreinte = $user->password ?? self::MOT_DE_PASSE_INCONNU;
            if (password_get_info($empreinte)['algoName'] === 'bcrypt') {
                // Bcrypt ignore au-delà de 72 octets. Refuser un suffixe ajouté sur un ancien compte.
                $compatible = strlen($motDePasse) <= 72;
                $valide = Hash::driver('bcrypt')->check($compatible ? $motDePasse : '', $empreinte) && $compatible;
            } else {
                $valide = Hash::check($motDePasse, $empreinte);
            }

            if (! $user || ! $valide) {
                RateLimiter::increment($cle, 60);
                abort(401);
            }

            return $user;
        });

        $duree = (int) config('sanctum.duree_session');
        [$user, $jeton] = DB::transaction(function () use ($user, $duree): array {
            $compte = User::whereKey($user->getKey())->sharedLock()->first();
            abort_if($compte === null || $compte->password !== $user->password, 401);

            return [$compte, $compte->createToken('session', ['*'], now()->addSeconds($duree))];
        });
        /** @var list<array{titre: string, chemin: string, actions: list<string>}> $menu */
        $menu = [];
        foreach (config('service.menu', []) as $entree) {
            if (isset($entree['droit']) && ! $user->can($entree['droit'])) {
                continue;
            }
            $menu[] = [
                'titre' => $entree['titre'],
                'chemin' => $entree['chemin'],
                'actions' => array_values(array_filter($entree['actions'], $user->can(...))),
            ];
        }

        return response()->json([
            'jeton' => (string) $jeton->plainTextToken,
            'personne' => ['identifiant' => (string) $user->identifiant],
            /** @var list<array{titre: string, chemin: string, actions: list<string>}> */
            'menu' => $menu,
            /** @var list<string> */
            'chemins' => array_column($menu, 'chemin'),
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
