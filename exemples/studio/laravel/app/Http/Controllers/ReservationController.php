<?php

namespace App\Http\Controllers;

use App\Http\Probleme;
use App\Http\Requests\ReserverRequest;
use App\Models\Creneau;
use App\Models\User;
use Dedoc\Scramble\Attributes\Response;
use Illuminate\Http\JsonResponse;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Gate;

class ReservationController extends Controller
{
    /** Réserve et trace une réussite, ou confirme la réservation d’origine du titulaire. */
    #[Response(403, 'Droit actuel de réserver absent.', Probleme::MEDIA)]
    #[Response(404, 'Créneau absent ou hors client.', Probleme::MEDIA)]
    #[Response(409, 'Début atteint ou créneau futur réservé par autrui.', Probleme::MEDIA)]
    #[Response(500, 'Erreur interne. Les écritures de réservation et de trace sont annulées.', Probleme::MEDIA)]
    public function store(ReserverRequest $request): JsonResponse
    {
        /** @var User $user */
        $user = $request->user();
        $reference = (string) $request->validated('creneau');
        abort_if(str_contains($reference, "\0"), 404);

        DB::transaction(function () use ($user, $reference): void {
            $creneau = Creneau::query()
                ->where('client', $user->client)
                ->where('creneau', $reference)
                ->lockForUpdate()
                ->firstOrFail();

            // Le droit a pu être retiré pendant l’attente du verrou.
            Gate::forUser($user->refresh())->authorize('reserver');

            $reservation = $creneau->reservation()->first();
            if ($reservation?->user_id === $user->id) {
                return;
            }

            $instant = now();
            abort_if($creneau->aCommence($instant), 409, 'commence');
            abort_if($reservation !== null, 409, 'occupe');

            $faits = [
                'client' => $creneau->client,
                'creneau_id' => $creneau->id,
                'user_id' => $user->id,
                'date' => $instant->format('Y-m-d H:i:s.uP'),
            ];

            $id = DB::table('reservations')->insertGetId($faits);
            DB::table('traces')->insert($faits + ['reservation_id' => $id]);
        });

        return response()->json(['creneau' => $reference, 'etat' => 'réservé par moi']);
    }
}
