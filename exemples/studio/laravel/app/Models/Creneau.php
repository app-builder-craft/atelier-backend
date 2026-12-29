<?php

namespace App\Models;

use Carbon\CarbonInterface;
use Illuminate\Database\Eloquent\Model;
use Illuminate\Database\Eloquent\Relations\HasOne;

/**
 * @property int $id
 * @property string $creneau
 * @property string $client
 * @property CarbonInterface $debut
 * @property-read Reservation|null $reservation
 */
class Creneau extends Model
{
    protected $table = 'creneaux';

    public function casts(): array
    {
        return ['debut' => 'immutable_datetime'];
    }

    /** @return HasOne<Reservation, $this> */
    public function reservation(): HasOne
    {
        return $this->hasOne(Reservation::class);
    }

    public function aCommence(CarbonInterface $instant): bool
    {
        return $this->debut->lessThanOrEqualTo($instant);
    }
}
