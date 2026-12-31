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
    // Coût bcrypt identique à celui des comptes réels.
    private const MOT_DE_PASSE_INCONNU = '$2y$12$d9Fr1qIsakgFXMQ7kY2hXuvL/82lsIL3OR.wC3A38Ahcqe6vRJX32';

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

            $user = User::where('identifiant', $identifiant)->where('active', true)->first();
            DB::disconnect();
            $motDePasseValide = strlen($motDePasse) <= 72;
            $valide = Hash::check($motDePasseValide ? $motDePasse : '', $user->password ?? self::MOT_DE_PASSE_INCONNU);

            if (! $user || ! $valide || ! $motDePasseValide) {
                RateLimiter::increment($cle, 60);
                abort(401);
            }

            return $user;
        });

        $duree = (int) config('sanctum.duree_session');
        [$user, $jeton] = DB::transaction(function () use ($user, $duree): array {
            $compte = User::whereKey($user->getKey())->sharedLock()->first();
            abort_if($compte === null || ! $compte->active || $compte->password !== $user->password, 401);

            return [$compte, $compte->createToken('session', ['*'], now()->addSeconds($duree))];
        });

        return response()->json(['jeton' => (string) $jeton->plainTextToken, ...$this->projection($user)]);
    }

    /** Relit la projection de la session présentée. */
    #[Reponse(304, 'Projection inchangée, corps vide.')]
    #[Reponse(500, 'Erreur interne.', Probleme::MEDIA)]
    public function show(Request $request): JsonResponse
    {
        /** @var User $user */
        $user = $request->user();
        $projection = DB::transaction(fn () => $this->projection($user->relireSession()));
        $reponse = response()->json($projection, 200, ['Cache-Control' => 'private, no-store']);
        $reponse->setEtag(hash('sha256', (string) $reponse->getContent()), weak: true);
        $reponse->isNotModified($request);

        return $reponse;
    }

    /** @return array{personne: array{identifiant: string}, menu: list<array{titre: string, chemin: string, actions: list<string>}>, chemins: list<string>} */
    private function projection(User $user): array
    {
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

        return [
            'personne' => ['identifiant' => (string) $user->identifiant],
            /** @var list<array{titre: string, chemin: string, actions: list<string>}> */
            'menu' => $menu,
            /** @var list<string> */
            'chemins' => array_column($menu, 'chemin'),
        ];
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
