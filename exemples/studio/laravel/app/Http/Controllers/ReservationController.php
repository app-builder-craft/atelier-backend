<?php

namespace App\Http\Controllers;

use App\Http\Requests\ReserverRequest;
use App\Models\Creneau;
use App\Models\User;
use Illuminate\Http\JsonResponse;
use Illuminate\Support\Facades\DB;

class ReservationController extends Controller
{
    /** Réserve et trace une réussite, ou confirme la réservation d’origine du titulaire. */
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
