<?php

use Illuminate\Support\Facades\Artisan;
use Illuminate\Support\Facades\DB;
use Symfony\Component\Console\Input\InputOption;

$preparation = Artisan::command('banc:preparer', function (): int {
    $statut = $this->callSilently('migrate:fresh', ['--force' => true]);
    if ($statut !== 0) {
        $this->error('La réinitialisation de la base a échoué.');

        return $statut;
    }
    $preparer = require database_path('preparer.php');
    $this->line(json_encode((object) $preparer($this->options()), JSON_THROW_ON_ERROR));

    return 0;
});
foreach (config('service.options_preparation', []) as $option) {
    $preparation->addOption($option, mode: InputOption::VALUE_NONE);
}

Artisan::command('banc:profil {identifiant} {profil}', function (): int {
    $modifies = DB::table('users')->where('identifiant', $this->argument('identifiant'))
        ->update(['profil' => $this->argument('profil')]);
    if ($modifies !== 1) {
        $this->error('Personne inconnue.');

        return 1;
    }

    return 0;
});

Artisan::command('banc:description {port_a} {port_b}', function (): void {
    $preuves = config('service.preuves', []);
    $this->line(json_encode([
        'adresses' => array_map(fn ($port) => 'http://127.0.0.1:'.$port, [$this->argument('port_a'), $this->argument('port_b')]),
        'tables' => (object) ($preuves['tables'] ?? []),
        'lectures' => (object) ($preuves['lectures'] ?? []),
    ], JSON_THROW_ON_ERROR | JSON_UNESCAPED_SLASHES));
});
