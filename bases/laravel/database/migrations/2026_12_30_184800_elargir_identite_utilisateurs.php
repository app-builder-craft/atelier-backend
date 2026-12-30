<?php

use Illuminate\Database\Migrations\Migration;
use Illuminate\Support\Facades\DB;

return new class extends Migration
{
    public function up(): void
    {
        DB::statement('ALTER TABLE users
            ALTER COLUMN identifiant TYPE text,
            ALTER COLUMN client TYPE text,
            ALTER COLUMN profil TYPE text');
    }

    public function down(): void
    {
        DB::statement('LOCK TABLE users IN ACCESS EXCLUSIVE MODE');

        if (DB::table('users')->whereRaw('greatest(length(identifiant), length(client), length(profil)) > 255')->exists()) {
            throw new RuntimeException('Des valeurs dépassent les 255 caractères de l’ancien schéma.');
        }

        DB::statement('ALTER TABLE users
            ALTER COLUMN identifiant TYPE varchar(255),
            ALTER COLUMN client TYPE varchar(255),
            ALTER COLUMN profil TYPE varchar(255)');
    }
};
