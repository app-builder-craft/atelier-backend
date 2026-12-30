<?php

namespace App\Http\Resources;

use App\Models\Creneau;
use App\Models\User;
use Illuminate\Http\Request;
use Illuminate\Http\Resources\Json\JsonResource;

/** @mixin Creneau */
class CreneauResource extends JsonResource
{
    /** @return array{creneau: string, debut: string, etat: 'libre'|'réservé par moi'|'réservé'} */
    public function toArray(Request $request): array
    {
        /** @var User $user */
        $user = $request->user();

        return [
            'creneau' => $this->creneau,
            /**
             * @var string
             *
             * @format date-time
             */
            'debut' => $this->debut->toISOString(),
            'etat' => match (true) {
                $this->reservation === null => 'libre',
                $this->reservation->user_id === $user->id => 'réservé par moi',
                default => 'réservé',
            },
        ];
    }
}
