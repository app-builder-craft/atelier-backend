<?php

use App\Http\Controllers\CreneauController;
use App\Http\Controllers\ReservationController;
use App\Http\Controllers\SessionController;
use Illuminate\Support\Facades\Route;

Route::post('/sessions', [SessionController::class, 'store'])->name('entrer');

Route::middleware('auth:sanctum')->group(function (): void {
    Route::get('/creneaux', [CreneauController::class, 'index'])->name('lister');
    Route::post('/reservations', [ReservationController::class, 'store'])->name('reserver');
    Route::delete('/sessions', [SessionController::class, 'destroy'])->name('sortir');
});
