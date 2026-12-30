<?php

namespace Tests\Feature;

use Illuminate\Support\Facades\Auth;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Hash;
use Illuminate\Support\Facades\Route;
use Tests\TestCase;

class SessionTest extends TestCase
{
    private const ENTREE = ['identifiant' => 'alice', 'mot_de_passe' => 'essai-local'];

    protected function setUp(): void
    {
        parent::setUp();
        self::assertSame('pgsql', DB::connection()->getDriverName());
        self::assertMatchesRegularExpression('/_tests$/D', DB::scalar('SELECT current_database()'));
        $this->artisan('migrate:fresh', ['--force' => true])->assertSuccessful();
        DB::table('users')->insert([
            'identifiant' => self::ENTREE['identifiant'],
            'password' => Hash::make(self::ENTREE['mot_de_passe']),
            'client' => 'exemple',
            'profil' => 'lecteur',
        ]);
    }

    public function test_une_route_api_sans_declaration_exige_une_session(): void
    {
        Route::middleware('api')->get('/operation', fn () => response()->noContent());
        $this->get('/operation')->assertUnauthorized()->assertHeader('WWW-Authenticate', 'Bearer');
        $jeton = $this->postJson('/sessions', self::ENTREE)->assertOk()->json('jeton');
        $this->withToken($jeton)->get('/operation')->assertNoContent();
    }

    public function test_revoquer_une_session_et_refuser_une_session_expiree(): void
    {
        $jeton = $this->postJson('/sessions', self::ENTREE)->assertOk()->json('jeton');
        $autre = $this->postJson('/sessions', self::ENTREE)->assertOk()->json('jeton');
        $this->withToken($jeton)->delete('/sessions')->assertNoContent();
        Auth::forgetGuards();
        $this->delete('/sessions')->assertUnauthorized();

        config(['sanctum.duree_session' => 1]);
        $court = $this->postJson('/sessions', self::ENTREE)->assertOk()->json('jeton');
        $this->travel(2)->seconds();
        Auth::forgetGuards();
        $this->withToken($court)->delete('/sessions')->assertUnauthorized();
        Auth::forgetGuards();
        $this->withToken($autre)->delete('/sessions')->assertNoContent();
    }

    public function test_le_sixieme_echec_est_limite(): void
    {
        $entree = array_replace(self::ENTREE, ['mot_de_passe' => 'faux']);
        for ($i = 0; $i < 5; $i++) {
            $this->postJson('/sessions', $entree)->assertUnauthorized();
        }
        $this->postJson('/sessions', $entree)->assertTooManyRequests()->assertHeader('Retry-After');
        $this->assertDatabaseCount('personal_access_tokens', 0);
    }

    public function test_le_corps_est_ferme_et_borne(): void
    {
        $this->postJson('/sessions', self::ENTREE + ['_method' => 'DELETE'])->assertUnprocessable();
        $this->postJson('/sessions', ['identifiant' => str_repeat('x', 8 * 1024 * 1024)])
            ->assertStatus(413)->assertHeader('Content-Type', 'application/problem+json');
        $this->assertDatabaseCount('personal_access_tokens', 0);
    }
}
