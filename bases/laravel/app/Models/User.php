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
}
