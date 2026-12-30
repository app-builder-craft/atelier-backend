<?php

use App\Http\Controllers\CreneauController;
use App\Http\Controllers\ReservationController;
use Illuminate\Support\Facades\Route;

Route::get('/creneaux', [CreneauController::class, 'index'])->name('lister');
Route::post('/reservations', [ReservationController::class, 'store'])->name('reserver')->can('reserver');
