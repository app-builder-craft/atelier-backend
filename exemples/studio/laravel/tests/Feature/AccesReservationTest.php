<?php

namespace Tests\Feature;

use Illuminate\Database\Events\QueryExecuted;
use Illuminate\Support\Facades\DB;
use PHPUnit\Framework\Attributes\DataProvider;
use Tests\TestCase;

class AccesReservationTest extends TestCase
{
    public static function refus(): array
    {
        return [
            'expiration' => ['UPDATE personal_access_tokens SET expires_at = CURRENT_TIMESTAMP - interval \'1 second\'', 401],
            'révocation' => ['DELETE FROM personal_access_tokens', 401],
            'droit retiré' => ["UPDATE users SET profil = 'lecteur' WHERE identifiant = 'nora'", 403],
        ];
    }

    #[DataProvider('refus')]
    public function test_le_studio_relit_la_session_et_le_droit_apres_le_verrou(string $sql, int $statut): void
    {
        self::assertMatchesRegularExpression('/_tests$/D', DB::scalar('SELECT current_database()'));
        $this->artisan('banc:preparer')->assertSuccessful();
        $personne = collect(json_decode(file_get_contents(base_path('attentes/donnees.json')), true)['personnes'])
            ->firstWhere('identifiant', 'nora');
        $jeton = $this->postJson('/sessions', [
            'identifiant' => 'nora', 'mot_de_passe' => $personne['mot_de_passe'],
        ])->assertOk()->json('jeton');
        $verrou = false;
        DB::listen(function (QueryExecuted $requete) use ($sql, &$verrou): void {
            if (str_contains($requete->sql, 'from "creneaux"') && str_ends_with($requete->sql, 'for update')) {
                $verrou = true;
                DB::statement($sql);
            }
        });

        $this->withToken($jeton)->postJson('/reservations', ['creneau' => 'nord-proche'])->assertStatus($statut);
        self::assertTrue($verrou);
        $this->assertDatabaseCount('reservations', 0);
        $this->assertDatabaseCount('traces', 0);
    }
}
