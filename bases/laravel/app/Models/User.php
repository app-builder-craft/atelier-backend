<?php

namespace App\Models;

use Illuminate\Foundation\Auth\User as Authenticatable;
use Laravel\Sanctum\HasApiTokens;

/**
 * @property int $id
 * @property string $identifiant
 * @property string $password
 * @property string $client
 * @property string $profil
 */
class User extends Authenticatable
{
    use HasApiTokens;

    public $timestamps = false;

    protected $hidden = ['password'];

    /** À appeler dans la transaction, après le verrou de la cible. */
    public function relireAcces(string $droit): self
    {
        $jeton = $this->currentAccessToken();
        abort_unless($jeton instanceof PersonalAccessToken, 401);

        $compte = self::whereKey($this->getKey())->sharedLock()->first();
        $session = $compte?->tokens()->whereKey($jeton->getKey())->sharedLock()->first();
        abort_if($session === null || $session->expires_at?->isPast(), 401);
        abort_if($compte->withAccessToken($session)->cannot($droit), 403);

        return $compte;
    }
}
