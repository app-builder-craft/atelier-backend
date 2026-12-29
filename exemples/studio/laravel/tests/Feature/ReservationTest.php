<?php

namespace Tests\Feature;

use App\Models\Creneau;
use App\Models\User;
use Illuminate\Support\Facades\DB;
use PHPUnit\Framework\Attributes\DataProvider;
use Symfony\Component\Process\Process;
use Tests\TestCase;

class ReservationTest extends TestCase
{
    protected function setUp(): void
    {
        parent::setUp();
        self::assertSame('pgsql', DB::connection()->getDriverName());
        self::assertSame('studio_tests', DB::scalar('SELECT current_database()'));
        $this->artisan('migrate:fresh', ['--force' => true])->assertSuccessful();
        $this->artisan('studio:preparer')->assertSuccessful();
    }

    public function test_t02_le_debut_exact_ferme_le_creneau(): void
    {
        $creneau = Creneau::where('creneau', 'nord-au-debut')->firstOrFail();
        $this->travelTo($creneau->debut, function () use ($creneau): void {
            self::assertTrue($creneau->aCommence(now()));
            $this->withToken($this->jeton('nora'))->postJson('/reservations', ['creneau' => $creneau->creneau])
                ->assertConflict()->assertExactJson([
                    'type' => 'urn:studio:commence',
                    'status' => 409,
                    'title' => 'Créneau commencé',
                ]);
        });
        $this->assertDatabaseCount('reservations', 0);
        $this->assertDatabaseCount('traces', 0);
    }

    public function test_une_trace_refusee_annule_la_reservation(): void
    {
        DB::statement('ALTER TABLE traces ADD CONSTRAINT essai_trace_refusee CHECK (false) NOT VALID');
        $instructions = [];
        DB::listen(static function ($requete) use (&$instructions): void {
            $instructions[] = $requete->sql;
        });

        try {
            $this->withToken($this->jeton('nora'))->postJson('/reservations', ['creneau' => 'nord-proche'])
                ->assertInternalServerError()
                ->assertHeader('Content-Type', 'application/problem+json')
                ->assertExactJson(['type' => 'urn:studio:erreur-interne', 'title' => 'Erreur interne', 'status' => 500]);
            self::assertNotEmpty(preg_grep('/^insert into "reservations"/', $instructions));
            $this->assertDatabaseCount('reservations', 0);
            $this->assertDatabaseCount('traces', 0);
        } finally {
            DB::statement('ALTER TABLE traces DROP CONSTRAINT essai_trace_refusee');
        }

        $this->withToken($this->jeton('noe'))->postJson('/reservations', ['creneau' => 'nord-proche'])->assertOk();
        $this->verifierReservationUnique();
    }

    public static function courses(): array
    {
        return [
            'deux membres' => ['noe', [200, 409]],
            'deux jetons du même membre' => ['nora', [200, 200]],
        ];
    }

    #[DataProvider('courses')]
    public function test_deux_reservations_attendent_le_meme_verrou(string $autre, array $attendus): void
    {
        $processus = [$this->requete($this->jeton('nora')), $this->requete($this->jeton($autre))];
        config(['database.connections.observateur' => config('database.connections.pgsql')]);
        $observateur = DB::connection('observateur');
        DB::beginTransaction();

        try {
            DB::statement('LOCK TABLE reservations IN SHARE MODE');
            $pid = DB::scalar('SELECT pg_backend_pid()');
            foreach ($processus as $enfant) {
                $enfant->start();
            }

            $limite = microtime(true) + 5;
            do {
                $attentes = $observateur->scalar(<<<'SQL'
                    WITH RECURSIVE bloqueurs(pid) AS (
                        SELECT CAST(? AS integer)
                        UNION
                        SELECT activite.pid FROM pg_stat_activity activite
                        JOIN bloqueurs b ON b.pid = ANY(pg_blocking_pids(activite.pid))
                        WHERE activite.datname = current_database()
                          AND activite.wait_event_type = 'Lock'
                    )
                    SELECT count(DISTINCT pid) - 1 FROM bloqueurs
                    SQL, [$pid]);
                if ($attentes === 2) {
                    break;
                }
                usleep(30_000);
            } while (microtime(true) < $limite);
        } finally {
            DB::rollBack();
            DB::purge('observateur');
        }

        try {
            $statuts = [];
            foreach ($processus as $enfant) {
                $enfant->wait();
                self::assertTrue($enfant->isSuccessful(), $enfant->getErrorOutput());
                $resultat = json_decode($enfant->getOutput(), true, flags: JSON_THROW_ON_ERROR);
                $statuts[] = $resultat['statut'];
                if ($resultat['statut'] === 200) {
                    self::assertSame(['creneau' => 'nord-proche', 'etat' => 'réservé par moi'], $resultat['corps']);
                } else {
                    self::assertSame('urn:studio:occupe', $resultat['corps']['type']);
                }
            }
            self::assertSame(2, $attentes, 'Les deux connexions doivent attendre le verrou témoin.');
            sort($statuts);
            self::assertSame($attendus, $statuts);
            $this->verifierReservationUnique();
        } finally {
            foreach ($processus as $enfant) {
                $enfant->stop(1);
            }
        }
    }

    private function jeton(string $identifiant): string
    {
        return User::where('identifiant', $identifiant)->firstOrFail()
            ->createToken('studio', ['*'], now()->addHour())->plainTextToken;
    }

    private function verifierReservationUnique(): void
    {
        $this->assertDatabaseCount('reservations', 1);
        $this->assertDatabaseCount('traces', 1);
        $reservation = DB::table('reservations')->first();
        $this->assertDatabaseHas('traces', [
            'reservation_id' => $reservation->id,
            'client' => $reservation->client,
            'creneau_id' => $reservation->creneau_id,
            'user_id' => $reservation->user_id,
            'date' => $reservation->date,
        ]);
    }

    private function requete(string $jeton): Process
    {
        $appel = <<<'PHP'
            require 'vendor/autoload.php';
            $app = require 'bootstrap/app.php';
            $requete = Illuminate\Http\Request::create('/reservations', 'POST', server: [
                'HTTP_AUTHORIZATION' => 'Bearer '.getenv('STUDIO_JETON_TEST'),
                'HTTP_ACCEPT' => 'application/json',
                'CONTENT_TYPE' => 'application/json',
            ], content: '{"creneau":"nord-proche"}');
            $reponse = $app->make(Illuminate\Contracts\Http\Kernel::class)->handle($requete);
            echo json_encode(['statut' => $reponse->getStatusCode(), 'corps' => json_decode($reponse->getContent(), true)]);
            PHP;

        return new Process([PHP_BINARY, '-r', $appel], base_path(), [
            'APP_ENV' => 'testing',
            'APP_DEBUG' => 'false',
            'DB_CONNECTION' => 'pgsql',
            'DB_DATABASE' => 'studio_tests',
            'STUDIO_JETON_TEST' => $jeton,
        ], timeout: 12);
    }
}
