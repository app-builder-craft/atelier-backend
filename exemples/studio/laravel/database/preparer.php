<?php

use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\File;
use Illuminate\Support\Facades\Hash;

return static function (array $options): array {
    $donnees = json_decode(File::get(base_path('attentes/donnees.json')), true, flags: JSON_THROW_ON_ERROR);
    $personnes = array_map(fn (array $personne): array => [
        'identifiant' => $personne['identifiant'],
        'password' => Hash::make($personne['mot_de_passe']),
        'client' => $personne['client'],
        'profil' => $personne['profil'],
    ], $donnees['personnes']);

    $proche = in_array('--proche', $options, true);

    return DB::transaction(function () use ($personnes, $donnees, $proche): array {
        DB::table('users')->insert($personnes);
        $instant = now('UTC')->toImmutable();
        $debuts = [];

        foreach ($donnees['creneaux'] as $creneau) {
            $reference = $creneau['creneau'];
            $minutes = $proche && in_array($reference, ['nord-proche', 'sud-proche'], true)
                ? $donnees['debutProcheMinutes'] : $creneau['debut'];
            $debut = $instant->addSeconds((int) ($minutes * 60));
            $debuts[$reference] = $debut->toISOString();
            DB::table('creneaux')->insert([
                'client' => $creneau['client'],
                'creneau' => $reference,
                'debut' => $debut->format('Y-m-d H:i:s.uP'),
            ]);
        }

        return ['instant' => $instant->toISOString(), 'debuts' => $debuts];
    });
};
