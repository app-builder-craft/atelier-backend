<?php

use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\File;
use Illuminate\Support\Facades\Hash;

return static function (array $options): array {
    $donnees = json_decode(File::get(base_path('attentes/donnees.json')), true, flags: JSON_THROW_ON_ERROR);
    DB::table('users')->insert(array_map(static fn (array $personne): array => [
        'identifiant' => $personne['identifiant'],
        'password' => Hash::make($personne['mot_de_passe']),
        'client' => $personne['client'],
        'profil' => $personne['profil'],
    ], $donnees['personnes']));

    return [];
};
