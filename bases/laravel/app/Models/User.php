<?php

namespace App\Models;

use Illuminate\Foundation\Auth\User as Authenticatable;
use Laravel\Sanctum\HasApiTokens;

/**
 * @property int $id
 * @property string $identifiant
 * @property string $password
 * @property string $client
 * @property bool $active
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
        $compte = $this->relireSession();
        abort_if($compte->cannot($droit), 403);

        return $compte;
    }

    public function relireSession(): self
    {
        $jeton = $this->currentAccessToken();
        abort_unless($jeton instanceof PersonalAccessToken, 401);

        $compte = self::whereKey($this->getKey())->sharedLock()->first();
        $session = $compte?->tokens()->whereKey($jeton->getKey())->sharedLock()->first();
        abort_if($compte === null || ! $compte->active || $session === null || $session->expires_at?->isPast(), 401);

        return $compte->withAccessToken($session);
    }
}
