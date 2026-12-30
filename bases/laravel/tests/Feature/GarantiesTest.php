<?php

namespace Tests\Feature;

use App\Http\Probleme;
use App\Http\Requests\CorpsFerme;
use Illuminate\Contracts\Hashing\Hasher;
use Illuminate\Support\Facades\Cache;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Hash;
use Illuminate\Support\Facades\RateLimiter;
use Illuminate\Support\Facades\Route;
use Symfony\Component\Process\Process;
use Tests\TestCase;

class GarantiesTest extends TestCase
{
    protected function setUp(): void
    {
        parent::setUp();
        $this->viderBase();
    }

    public function test_les_commandes_destructrices_sont_refusees_avant_la_connexion(): void
    {
        foreach ([
            ['banc:preparer', 'no commands defined'],
            ['banc:profil', 'no commands defined', 'alice', 'membre'],
            ['migrate:fresh', 'prohibited', '--force'],
        ] as $cas) {
            [$commande, $message] = $cas;
            $processus = new Process([PHP_BINARY, 'artisan', $commande, '--no-interaction', ...array_slice($cas, 2)], base_path(), [
                'APP_ENV' => 'production',
                'DB_HOST' => '/sans-socket-b6',
                'DB_URL' => '',
            ], timeout: 6);
            self::assertSame(1, $processus->run());
            self::assertStringContainsString($message, $processus->getOutput().$processus->getErrorOutput());
        }
    }

    public function test_le_corps_ferme_descend_dans_les_objets_et_les_listes(): void
    {
        Route::middleware('api')->post('/sonde', fn (SondeB6 $request) => response()->noContent())
            ->withoutMiddleware('auth:sanctum');

        $this->postJson('/sonde', ['objets' => [['nom' => '\u0000']]])->assertNoContent();
        $this->postJson('/sonde', ['objets' => [['nom' => 'a', 'secret' => 1]]])->assertUnprocessable();
    }

    public function test_le_nul_dans_le_corps_est_refuse_avant_la_validation(): void
    {
        Route::middleware('api')->post('/sonde', fn (SondeB6 $request) => response()->noContent())
            ->withoutMiddleware('auth:sanctum');

        $this->postJson('/sonde', ['objets' => [['nom' => "a\0"]]])->assertUnprocessable()
            ->assertJsonPath('type', Probleme::type('invalide'));
        $this->postJson('/sonde', ['objets' => [["\0" => 'a', 'nom' => 'a']]])->assertUnprocessable();
        $this->postJson('/sessions', ['identifiant' => "a\0", 'mot_de_passe' => 'local'])->assertUnprocessable();
    }

    public function test_un_verrou_de_connexion_occupe_renvoie_429(): void
    {
        $verrou = Cache::lock('connexion:'.hash('sha256', 'attente').':verrou', 15);
        self::assertTrue($verrou->get());
        try {
            $this->postJson('/sessions', ['identifiant' => 'attente', 'mot_de_passe' => 'faux'])
                ->assertTooManyRequests()->assertHeader('Retry-After', '1');
        } finally {
            $verrou->release();
        }
    }

    public function test_retry_after_couvre_la_seconde_d_arrondi_du_cache(): void
    {
        $this->freezeSecond();
        $cle = 'connexion:'.hash('sha256', 'arrondi');
        RateLimiter::increment($cle, 60, 5);
        Cache::put($cle.':timer', now()->addSecond()->getTimestamp(), 2);
        $entree = ['identifiant' => 'arrondi', 'mot_de_passe' => 'faux'];

        $reponse = $this->postJson('/sessions', $entree)->assertTooManyRequests();
        $this->travel((int) $reponse->headers->get('Retry-After'))->seconds();
        $this->postJson('/sessions', $entree)->assertUnauthorized();
    }

    public function test_remplacer_le_mot_de_passe_pendant_sa_verification_empeche_la_session(): void
    {
        $ancien = Hash::make('ancien');
        $nouveau = Hash::make('nouveau');
        DB::table('users')->insert([
            'identifiant' => 'alice', 'password' => $ancien, 'client' => 'local', 'profil' => 'membre',
        ]);
        $hacheur = $this->createMock(Hasher::class);
        $hacheur->expects(self::once())->method('check')->with('ancien', $ancien)->willReturnCallback(function () use ($nouveau): bool {
            DB::table('users')->where('identifiant', 'alice')->update(['password' => $nouveau]);

            return true;
        });

        Hash::swap($hacheur);

        $this->postJson('/sessions', ['identifiant' => 'alice', 'mot_de_passe' => 'ancien'])->assertUnauthorized();
        $this->assertDatabaseCount('personal_access_tokens', 0);
    }
}

class SondeB6 extends CorpsFerme
{
    /** @return array<string, list<string>> */
    public function rules(): array
    {
        return ['objets' => ['required', 'list'], 'objets.*' => ['array'], 'objets.*.nom' => ['required', 'string']];
    }
}
