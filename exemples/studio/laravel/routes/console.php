<?php

use Illuminate\Support\Facades\Artisan;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\File;
use Illuminate\Support\Facades\Hash;

Artisan::command('studio:preparer {--proche}', function (): void {
    $donnees = json_decode(File::get(base_path('../donnees.json')), true, flags: JSON_THROW_ON_ERROR);
    $personnes = array_map(fn (array $personne): array => [
        'identifiant' => $personne['identifiant'],
        'password' => Hash::make($personne['mot_de_passe']),
        'client' => $personne['client'],
        'profil' => $personne['profil'],
    ], $donnees['personnes']);

    $horaires = DB::transaction(function () use ($personnes, $donnees): array {
        DB::statement('TRUNCATE traces, reservations, creneaux, personal_access_tokens, users, cache, cache_locks RESTART IDENTITY');
        DB::table('users')->insert($personnes);
        $instant = now('UTC')->toImmutable();
        $debuts = [];

        foreach ($donnees['creneaux'] as $creneau) {
            $reference = $creneau['creneau'];
            $minutes = $this->option('proche') && in_array($reference, ['nord-proche', 'sud-proche'], true)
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

    $this->line(json_encode($horaires, JSON_THROW_ON_ERROR));
})->purpose('Prépare les données fictives du banc');

Artisan::command('studio:profil {identifiant} {profil}', function (): int {
    $profil = $this->argument('profil');
    if (! in_array($profil, ['membre', 'lecteur'], true)) {
        $this->error('Profil inconnu.');

        return 1;
    }

    $modifies = DB::table('users')->where('identifiant', $this->argument('identifiant'))->update(['profil' => $profil]);
    if ($modifies !== 1) {
        $this->error('Personne inconnue.');

        return 1;
    }

    return 0;
})->purpose('Change le profil dans les données fictives du banc');
