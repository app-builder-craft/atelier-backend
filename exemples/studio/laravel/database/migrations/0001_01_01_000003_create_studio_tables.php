<?php

use Illuminate\Database\Migrations\Migration;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Support\Facades\Schema;

return new class extends Migration
{
    public function up(): void
    {
        Schema::create('creneaux', function (Blueprint $table): void {
            $table->id();
            $table->string('creneau');
            $table->string('client');
            $table->timestampTz('debut', precision: 6);
            $table->unique(['client', 'creneau']);
            $table->index(['client', 'debut']);
        });

        Schema::create('reservations', function (Blueprint $table): void {
            $table->id();
            $table->foreignId('creneau_id')->unique()->constrained('creneaux');
            $table->foreignId('user_id')->constrained();
            $table->string('client');
            $table->timestampTz('date', precision: 6);
        });

        Schema::create('traces', function (Blueprint $table): void {
            $table->id();
            $table->foreignId('reservation_id')->unique()->constrained();
            $table->foreignId('creneau_id')->constrained('creneaux');
            $table->foreignId('user_id')->constrained();
            $table->string('client');
            $table->timestampTz('date', precision: 6);
        });
    }

    public function down(): void
    {
        Schema::dropIfExists('traces');
        Schema::dropIfExists('reservations');
        Schema::dropIfExists('creneaux');
    }
};
