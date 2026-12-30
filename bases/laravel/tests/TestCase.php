<?php

namespace Tests;

use Illuminate\Foundation\Testing\TestCase as BaseTestCase;
use Illuminate\Support\Facades\DB;

abstract class TestCase extends BaseTestCase
{
    /** Repart d’un schéma neuf. Refuse toute base dont le nom ne finit pas par _tests. */
    protected function viderBase(): void
    {
        self::assertMatchesRegularExpression('/_tests$/D', DB::scalar('SELECT current_database()'));
        $this->artisan('migrate:fresh', ['--force' => true])->assertSuccessful();
    }
}
